using System.Security;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Hearth.Core.Services.Office;

/// <summary>
/// Word (.docx) files from <see cref="DocBlock"/>s, made with Microsoft's Open XML SDK: real heading styles (they
/// show in Word's navigation pane), bulleted and numbered lists, tables with a repeating header row, pictures with
/// their alt text, links, U.S. Letter pages, page numbers, and the marking (such as CUI) in every header and footer.
/// </summary>
public static class WordWriter
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public static byte[] Create(IReadOnlyList<DocBlock> blocks, DocOptions options)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new W.Document(new W.Body());
            var styles = main.AddNewPart<StyleDefinitionsPart>();
            styles.Styles = new W.Styles(StylesXml);
            var settings = main.AddNewPart<DocumentSettingsPart>();
            settings.Settings = new W.Settings(SettingsXml);

            var body = main.Document.Body!;
            var writer = new WordBlocks(main);
            if (options.Title is { Length: > 0 } title && blocks.FirstOrDefault() is not DocHeading { Level: 1 })
                body.Append(WordBlocks.StyledParagraph("Title", [new DocRun(title)], writer));
            foreach (var block in blocks)
                foreach (var element in writer.Render(block)) body.Append(element);
            if (!body.Elements<W.Paragraph>().Any() && !body.Elements<W.Table>().Any()) body.Append(new W.Paragraph());
            body.Append(Section(main, options.Marking));

            doc.PackageProperties.Title = options.Title;
            doc.PackageProperties.Creator = "Hearth";
            doc.PackageProperties.Created = DateTime.UtcNow;
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return ms.ToArray();
    }

    /// <summary>Adds blocks at the end of a Word file, before its last section break, in the file's own styles.</summary>
    public static byte[] Append(byte[] file, IReadOnlyList<DocBlock> blocks)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("This Word file has no document in it.");
            EnsureStyles(main);
            var body = main.Document?.Body ?? throw new InvalidDataException("This Word file has no body.");
            var writer = new WordBlocks(main);
            var end = body.Elements<W.SectionProperties>().LastOrDefault();
            foreach (var block in blocks)
                foreach (var element in writer.Render(block))
                {
                    if (end is not null) body.InsertBefore(element, end);
                    else body.Append(element);
                }
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return ms.ToArray();
    }

    /// <summary>Word template kinds a company template may be (macro-enabled ones aren't used).</summary>
    public static readonly string[] TemplateExtensions = [".dotx", ".docx"];

    /// <summary>
    /// A new Word file in a company template's look: its styles, page setup, headers, footers and logo. The content goes
    /// where the template has a paragraph that says only {{content}}, or else in place of the template's body text.
    /// {{title}}, {{date}} and {{marking}} are filled in wherever they appear, headers and footers included. The marking is
    /// added to the top of each header and the bottom of each footer that doesn't show it already.
    /// </summary>
    public static byte[] FromTemplate(byte[] template, IReadOnlyList<DocBlock> blocks, DocOptions options, List<string> notes)
    {
        using var ms = new MemoryStream();
        ms.Write(template);
        ms.Position = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            if (doc.DocumentType == WordprocessingDocumentType.Template) doc.ChangeDocumentType(WordprocessingDocumentType.Document);
            else if (doc.DocumentType != WordprocessingDocumentType.Document)
                throw new ArgumentException("Templates with macros (.dotm, .docm) aren't used. Save the template as a .dotx or .docx.");
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("That template has no document in it.");
            var body = main.Document?.Body ?? throw new InvalidDataException("That template has no body.");
            DropAttachedTemplate(main);
            EnsureStyles(main);

            var writer = new WordBlocks(main);
            var content = new List<OpenXmlElement>();
            var titleSlot = body.InnerText.Contains("{{title}}", StringComparison.OrdinalIgnoreCase);
            if (options.Title is { Length: > 0 } title && !titleSlot && blocks.FirstOrDefault() is not DocHeading { Level: 1 })
                content.Add(WordBlocks.StyledParagraph("Title", [new DocRun(title)], writer));
            foreach (var block in blocks) content.AddRange(writer.Render(block));

            var slot = body.Descendants<W.Paragraph>().FirstOrDefault(p => p.InnerText.Trim().Equals("{{content}}", StringComparison.OrdinalIgnoreCase));
            if (slot is not null)
            {
                foreach (var element in content) slot.InsertBeforeSelf(element);
                slot.Remove();
            }
            else
            {
                if (body.ChildElements.Any(e => e is not W.SectionProperties && e.InnerText.Trim().Length > 0))
                    notes.Add("The template's own body text was replaced. To keep a cover page, put a paragraph that says {{content}} where the content goes.");
                var end = body.Elements<W.SectionProperties>().LastOrDefault();
                foreach (var e in body.ChildElements.Where(e => e is not W.SectionProperties).ToList()) e.Remove();
                foreach (var element in content)
                {
                    if (end is not null) body.InsertBefore(element, end);
                    else body.Append(element);
                }
            }
            if (!body.Elements<W.Paragraph>().Any() && !body.Elements<W.Table>().Any())
            {
                var empty = new W.Paragraph();
                if (body.Elements<W.SectionProperties>().LastOrDefault() is { } last) body.InsertBefore(empty, last);
                else body.Append(empty);
            }

            var marking = options.Marking ?? "";
            ReplaceIn(main, "{{title}}", options.Title ?? "");
            ReplaceIn(main, "{{date}}", DateTime.Now.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
            ReplaceIn(main, "{{marking}}", marking);
            if (marking.Length > 0) EnsureMarking(main, body, marking);

            var props = doc.PackageProperties;
            props.Title = options.Title;
            props.Subject = null;
            props.Description = null;
            props.Keywords = null;
            props.Creator = "Hearth";
            props.LastModifiedBy = "Hearth";
            props.Revision = "1";
            props.Created = DateTime.UtcNow;
            props.Modified = DateTime.UtcNow;
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Removes the link to the template the file was made from: Word may try to open that path (or web address) each time
    /// the file opens, which leaks where it came from and can pull in someone else's template.
    /// </summary>
    private static void DropAttachedTemplate(MainDocumentPart main)
    {
        if (main.DocumentSettingsPart is not { Settings: { } settings } part) return;
        foreach (var attached in settings.Elements<W.AttachedTemplate>().ToList())
        {
            if (attached.Id?.Value is { } id && part.ExternalRelationships.FirstOrDefault(r => r.Id == id) is { } rel)
                part.DeleteExternalRelationship(rel);
            attached.Remove();
        }
    }

    /// <summary>
    /// Puts the marking at the top of every header and the bottom of every footer that doesn't show it. A section without
    /// its own header shows the one before it, so a new one is made only when no earlier section has that kind.
    /// </summary>
    private static void EnsureMarking(MainDocumentPart main, W.Body body, string marking)
    {
        var evenOdd = main.DocumentSettingsPart?.Settings?.GetFirstChild<W.EvenAndOddHeaders>() is not null;
        var seenHeaders = new HashSet<W.HeaderFooterValues>();
        var seenFooters = new HashSet<W.HeaderFooterValues>();
        bool Shows(OpenXmlElement? root) => root?.InnerText.Contains(marking, StringComparison.OrdinalIgnoreCase) == true;
        foreach (var section in body.Descendants<W.SectionProperties>().ToList())
        {
            var kinds = new List<W.HeaderFooterValues> { W.HeaderFooterValues.Default };
            if (section.GetFirstChild<W.TitlePage>() is { } tp && (tp.Val is null || tp.Val.Value)) kinds.Add(W.HeaderFooterValues.First);
            if (evenOdd) kinds.Add(W.HeaderFooterValues.Even);
            foreach (var kind in kinds)
            {
                if (section.Elements<W.HeaderReference>().FirstOrDefault(r => r.Type?.Value == kind) is { Id.Value: { } hid }
                    && main.GetPartById(hid) is HeaderPart header)
                {
                    header.Header ??= new W.Header();
                    if (!Shows(header.Header)) header.Header.PrependChild(MarkingParagraph(marking));
                    seenHeaders.Add(kind);
                }
                else if (seenHeaders.Add(kind))
                {
                    var made = main.AddNewPart<HeaderPart>();
                    made.Header = new W.Header(MarkingParagraph(marking));
                    section.PrependChild(new W.HeaderReference { Type = kind, Id = main.GetIdOfPart(made) });
                }
                if (section.Elements<W.FooterReference>().FirstOrDefault(r => r.Type?.Value == kind) is { Id.Value: { } fid }
                    && main.GetPartById(fid) is FooterPart footer)
                {
                    footer.Footer ??= new W.Footer();
                    if (!Shows(footer.Footer)) footer.Footer.Append(MarkingParagraph(marking));
                    seenFooters.Add(kind);
                }
                else if (seenFooters.Add(kind))
                {
                    var made = main.AddNewPart<FooterPart>();
                    made.Footer = new W.Footer(MarkingParagraph(marking));
                    section.PrependChild(new W.FooterReference { Type = kind, Id = main.GetIdOfPart(made) });
                }
            }
        }
    }

    /// <summary>Replaces text everywhere in a Word file (body, tables, headers and footers). Returns how many.</summary>
    public static (byte[] file, int count) Replace(byte[] file, string find, string replaceWith)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        var count = 0;
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("This Word file has no document in it.");
            count = ReplaceIn(main, find, replaceWith);
            if (count > 0) doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return (ms.ToArray(), count);
    }

    private static int ReplaceIn(MainDocumentPart main, string find, string replaceWith)
    {
        var count = 0;
        var roots = new List<OpenXmlElement?> { main.Document };
        roots.AddRange(main.HeaderParts.Select(h => (OpenXmlElement?)h.Header));
        roots.AddRange(main.FooterParts.Select(f => (OpenXmlElement?)f.Footer));
        foreach (var root in roots.OfType<OpenXmlElement>())
            foreach (var p in root.Descendants<W.Paragraph>().ToList())
                count += TextReplace.InParagraph(p.Descendants<W.Text>().ToList(), t => t.Text, (t, s) =>
                {
                    t.Text = s;
                    t.Space = SpaceProcessingModeValues.Preserve;
                }, find, replaceWith);
        return count;
    }

    private static W.SectionProperties Section(MainDocumentPart main, string? marking)
    {
        var section = new W.SectionProperties();
        if (marking is { Length: > 0 })
        {
            var header = main.AddNewPart<HeaderPart>();
            header.Header = new W.Header(MarkingParagraph(marking));
            section.Append(new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(header) });
        }
        var footer = main.AddNewPart<FooterPart>();
        footer.Footer = new W.Footer();
        if (marking is { Length: > 0 }) footer.Footer.Append(MarkingParagraph(marking));
        footer.Footer.Append(new W.Paragraph(
            new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }, new W.Justification { Val = W.JustificationValues.Center }),
            FooterRun("Page "), Field(" PAGE "), FooterRun(" of "), Field(" NUMPAGES ")));
        section.Append(new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(footer) });
        section.Append(new W.PageSize { Width = 12240U, Height = 15840U });
        section.Append(new W.PageMargin { Top = 1440, Right = 1440U, Bottom = 1440, Left = 1440U, Header = 720U, Footer = 720U, Gutter = 0U });
        return section;
    }

    private static W.Paragraph MarkingParagraph(string marking) => new(
        new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }, new W.Justification { Val = W.JustificationValues.Center }),
        new W.Run(new W.RunProperties(new W.Bold(), new W.FontSize { Val = "20" }), new W.Text(marking) { Space = SpaceProcessingModeValues.Preserve }));

    private static W.Run FooterRun(string text) =>
        new(new W.RunProperties(new W.Color { Val = "595959" }, new W.FontSize { Val = "18" }), new W.Text(text) { Space = SpaceProcessingModeValues.Preserve });

    private static W.SimpleField Field(string instruction) => new(FooterRun("1")) { Instruction = instruction };

    /// <summary>Adds the styles Hearth's blocks use to a file that lacks them (its own styles are left alone).</summary>
    private static void EnsureStyles(MainDocumentPart main)
    {
        var part = main.StyleDefinitionsPart ?? main.AddNewPart<StyleDefinitionsPart>();
        if (part.Styles is null) { part.Styles = new W.Styles(StylesXml); return; }
        var have = part.Styles.Elements<W.Style>().Select(s => s.StyleId?.Value).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var style in new W.Styles(StylesXml).Elements<W.Style>())
            if (style.StyleId?.Value is { } id && !have.Contains(id)) part.Styles.Append((W.Style)style.CloneNode(true));
    }

    private const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private const string SettingsXml = $"""
        <w:settings {Ns}><w:zoom w:percent="100"/><w:defaultTabStop w:val="720"/><w:characterSpacingControl w:val="doNotCompress"/><w:compat><w:compatSetting w:name="compatibilityMode" w:uri="http://schemas.microsoft.com/office/word" w:val="15"/></w:compat></w:settings>
        """;

    private static string Heading(int level, int size, string color, int before, int after, bool italic = false) => $"""
        <w:style w:type="paragraph" w:styleId="Heading{level}"><w:name w:val="heading {level}"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:uiPriority w:val="9"/><w:qFormat/><w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before="{before}" w:after="{after}"/><w:outlineLvl w:val="{level - 1}"/></w:pPr><w:rPr><w:rFonts w:ascii="Calibri Light" w:hAnsi="Calibri Light" w:cs="Calibri Light"/><w:b/>{(italic ? "<w:i/>" : "")}<w:color w:val="{color}"/><w:sz w:val="{size}"/><w:szCs w:val="{size}"/></w:rPr></w:style>
        """;

    private static readonly string StylesXml = $"""
        <w:styles {Ns}>
        <w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Calibri" w:eastAsia="Calibri" w:hAnsi="Calibri" w:cs="Calibri"/><w:sz w:val="22"/><w:szCs w:val="22"/><w:lang w:val="en-US" w:eastAsia="en-US" w:bidi="ar-SA"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="160" w:line="264" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults>
        <w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/></w:style>
        <w:style w:type="character" w:default="1" w:styleId="DefaultParagraphFont"><w:name w:val="Default Paragraph Font"/><w:uiPriority w:val="1"/><w:semiHidden/><w:unhideWhenUsed/></w:style>
        <w:style w:type="table" w:default="1" w:styleId="TableNormal"><w:name w:val="Normal Table"/><w:uiPriority w:val="99"/><w:semiHidden/><w:unhideWhenUsed/><w:tblPr><w:tblInd w:w="0" w:type="dxa"/><w:tblCellMar><w:top w:w="0" w:type="dxa"/><w:left w:w="108" w:type="dxa"/><w:bottom w:w="0" w:type="dxa"/><w:right w:w="108" w:type="dxa"/></w:tblCellMar></w:tblPr></w:style>
        <w:style w:type="paragraph" w:styleId="Title"><w:name w:val="Title"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:uiPriority w:val="10"/><w:qFormat/><w:pPr><w:spacing w:after="240" w:line="240" w:lineRule="auto"/><w:contextualSpacing/></w:pPr><w:rPr><w:rFonts w:ascii="Calibri Light" w:hAnsi="Calibri Light" w:cs="Calibri Light"/><w:color w:val="1F3864"/><w:kern w:val="28"/><w:sz w:val="52"/><w:szCs w:val="52"/></w:rPr></w:style>
        {Heading(1, 32, "1F3864", 360, 120)}
        {Heading(2, 26, "2F5496", 280, 80)}
        {Heading(3, 24, "1F3864", 220, 60)}
        {Heading(4, 22, "2F5496", 200, 40, italic: true)}
        {Heading(5, 22, "1F3864", 160, 40)}
        {Heading(6, 22, "1F3864", 160, 40, italic: true)}
        <w:style w:type="paragraph" w:styleId="ListParagraph"><w:name w:val="List Paragraph"/><w:basedOn w:val="Normal"/><w:uiPriority w:val="34"/><w:qFormat/><w:pPr><w:spacing w:after="60"/><w:ind w:left="720"/><w:contextualSpacing/></w:pPr></w:style>
        <w:style w:type="paragraph" w:styleId="Quote"><w:name w:val="Quote"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:uiPriority w:val="29"/><w:qFormat/><w:pPr><w:pBdr><w:left w:val="single" w:sz="18" w:space="8" w:color="BFBFBF"/></w:pBdr><w:ind w:left="360" w:right="360"/></w:pPr><w:rPr><w:i/><w:color w:val="404040"/></w:rPr></w:style>
        <w:style w:type="paragraph" w:styleId="Code"><w:name w:val="Code"/><w:basedOn w:val="Normal"/><w:uiPriority w:val="39"/><w:pPr><w:shd w:val="clear" w:color="auto" w:fill="F2F2F2"/><w:spacing w:after="0" w:line="240" w:lineRule="auto"/></w:pPr><w:rPr><w:rFonts w:ascii="Consolas" w:hAnsi="Consolas" w:cs="Consolas"/><w:sz w:val="19"/><w:szCs w:val="19"/></w:rPr></w:style>
        <w:style w:type="character" w:styleId="CodeChar"><w:name w:val="Code Char"/><w:basedOn w:val="DefaultParagraphFont"/><w:uiPriority w:val="39"/><w:rPr><w:rFonts w:ascii="Consolas" w:hAnsi="Consolas" w:cs="Consolas"/><w:shd w:val="clear" w:color="auto" w:fill="F2F2F2"/></w:rPr></w:style>
        <w:style w:type="character" w:styleId="Hyperlink"><w:name w:val="Hyperlink"/><w:basedOn w:val="DefaultParagraphFont"/><w:uiPriority w:val="99"/><w:unhideWhenUsed/><w:rPr><w:color w:val="0563C1"/><w:u w:val="single"/></w:rPr></w:style>
        <w:style w:type="table" w:styleId="TableGrid"><w:name w:val="Table Grid"/><w:basedOn w:val="TableNormal"/><w:uiPriority w:val="39"/><w:pPr><w:spacing w:after="0" w:line="240" w:lineRule="auto"/></w:pPr><w:tblPr><w:tblBorders><w:top w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:left w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:bottom w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:right w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:insideH w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/><w:insideV w:val="single" w:sz="4" w:space="0" w:color="BFBFBF"/></w:tblBorders><w:tblCellMar><w:top w:w="43" w:type="dxa"/><w:left w:w="108" w:type="dxa"/><w:bottom w:w="43" w:type="dxa"/><w:right w:w="108" w:type="dxa"/></w:tblCellMar></w:tblPr></w:style>
        </w:styles>
        """;

    internal static string Escape(string text) => SecurityElement.Escape(text) ?? "";
}

/// <summary>Turns blocks into Word paragraphs and tables for one document (lists, pictures and links need its parts).</summary>
internal sealed class WordBlocks(MainDocumentPart main)
{
    private int? _bulletNum;
    private readonly Dictionary<int, int> _orderedNums = [];
    private int? _bulletAbstract, _orderedAbstract;
    private uint _pictureId = (uint)Random.Shared.Next(1000, 100000);

    /// <summary>The text width of a Letter page with 1" margins, in twentieths of a point.</summary>
    private const int TextWidth = 9360;

    public IEnumerable<OpenXmlElement> Render(DocBlock block)
    {
        switch (block)
        {
            case DocHeading h:
                yield return StyledParagraph("Heading" + Math.Clamp(h.Level, 1, 6), h.Runs, this);
                break;
            case DocParagraph p:
                yield return StyledParagraph(p.Quote ? "Quote" : null, p.Runs, this);
                break;
            case DocListItem item:
                yield return ListParagraph(item);
                break;
            case DocTable t:
                yield return Table(t);
                yield return new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }));
                break;
            case DocPicture pic:
                yield return new W.Paragraph(new W.ParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }), Picture(pic));
                break;
            case DocCode code:
                var lines = code.Text.Replace("\r", "").Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    var p = StyledParagraph("Code", [new DocRun(lines[i].Length == 0 ? " " : lines[i])], this);
                    if (i == lines.Length - 1) p.ParagraphProperties!.Append(new W.SpacingBetweenLines { After = "160" });
                    yield return p;
                }
                break;
            case DocRule:
                yield return new W.Paragraph(new W.ParagraphProperties(
                    new W.ParagraphBorders(new W.BottomBorder { Val = W.BorderValues.Single, Size = 6, Space = 1, Color = "BFBFBF" })));
                break;
            case DocPageBreak:
                yield return new W.Paragraph(new W.Run(new W.Break { Type = W.BreakValues.Page }));
                break;
        }
    }

    public static W.Paragraph StyledParagraph(string? style, IReadOnlyList<DocRun> runs, WordBlocks writer)
    {
        var p = new W.Paragraph(new W.ParagraphProperties());
        if (style is not null) p.ParagraphProperties!.Append(new W.ParagraphStyleId { Val = style });
        writer.AddRuns(p, runs);
        return p;
    }

    private W.Paragraph ListParagraph(DocListItem item)
    {
        var props = new W.ParagraphProperties(new W.ParagraphStyleId { Val = "ListParagraph" });
        if (item.Continued) props.Append(new W.Indentation { Left = (720 * (item.Level + 1)).ToString() });
        else props.Append(new W.NumberingProperties(new W.NumberingLevelReference { Val = item.Level },
            new W.NumberingId { Val = item.Ordered ? OrderedNum(item.ListId, item.Number, item.Level) : BulletNum() }));
        var p = new W.Paragraph(props);
        var runs = item.Checked is { } done ? [new DocRun(done ? "☒ " : "☐ "), .. item.Runs] : item.Runs;
        AddRuns(p, runs);
        return p;
    }

    private void AddRuns(W.Paragraph p, IReadOnlyList<DocRun> runs)
    {
        foreach (var r in runs)
        {
            var made = Runs(r, link: r.Link is not null).ToList();
            if (r.Link is not null && Uri.TryCreate(r.Link, UriKind.Absolute, out var uri))
            {
                var rel = main.AddHyperlinkRelationship(uri, true);
                p.Append(new W.Hyperlink(made) { Id = rel.Id, History = true });
            }
            else p.Append(made);
        }
    }

    /// <summary>A run per line (line breaks become Word line breaks), with tabs kept.</summary>
    private static IEnumerable<W.Run> Runs(DocRun r, bool link)
    {
        var lines = DocMarkdown.Clean(r.Text).Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var run = new W.Run(Props(r.Style, link));
            if (i > 0) run.Append(new W.Break());
            var parts = lines[i].Split('\t');
            for (var j = 0; j < parts.Length; j++)
            {
                if (j > 0) run.Append(new W.TabChar());
                if (parts[j].Length > 0) run.Append(new W.Text(parts[j]) { Space = SpaceProcessingModeValues.Preserve });
            }
            yield return run;
        }
    }

    private static W.RunProperties Props(RunStyle style, bool link, bool bold = false)
    {
        var rp = new W.RunProperties();
        if (link) rp.Append(new W.RunStyle { Val = "Hyperlink" });
        else if (style.HasFlag(RunStyle.Code)) rp.Append(new W.RunStyle { Val = "CodeChar" });
        if (style.HasFlag(RunStyle.Bold) || bold) rp.Append(new W.Bold());
        if (style.HasFlag(RunStyle.Italic)) rp.Append(new W.Italic());
        if (style.HasFlag(RunStyle.Strike)) rp.Append(new W.Strike());
        return rp;
    }

    private W.Table Table(DocTable t)
    {
        var columns = Math.Max(1, t.Rows.Max(r => r.Count));
        var table = new W.Table(new W.TableProperties(
            new W.TableStyle { Val = "TableGrid" },
            new W.TableWidth { Width = "5000", Type = W.TableWidthUnitValues.Pct },
            new W.TableLook { Val = "04A0", FirstRow = true, LastRow = false, FirstColumn = false, LastColumn = false, NoHorizontalBand = true, NoVerticalBand = true }));
        var grid = new W.TableGrid();
        for (var i = 0; i < columns; i++) grid.Append(new W.GridColumn { Width = (TextWidth / columns).ToString() });
        table.Append(grid);
        for (var r = 0; r < t.Rows.Count; r++)
        {
            var header = r < t.HeaderRows;
            var row = new W.TableRow();
            var rowProps = new W.TableRowProperties(new W.CantSplit());
            if (header) rowProps.Append(new W.TableHeader());
            row.Append(rowProps);
            for (var c = 0; c < columns; c++)
            {
                var runs = c < t.Rows[r].Count ? t.Rows[r][c] : [];
                var cellProps = new W.TableCellProperties(new W.TableCellWidth { Width = (TextWidth / columns).ToString(), Type = W.TableWidthUnitValues.Dxa });
                if (header) cellProps.Append(new W.Shading { Val = W.ShadingPatternValues.Clear, Color = "auto", Fill = "D9E1F2" });
                var align = c < t.Columns.Count ? t.Columns[c] : DocAlign.Left;
                var p = new W.Paragraph(new W.ParagraphProperties(new W.SpacingBetweenLines { After = "0" }));
                if (align != DocAlign.Left)
                    p.ParagraphProperties!.Append(new W.Justification { Val = align == DocAlign.Center ? W.JustificationValues.Center : W.JustificationValues.Right });
                AddRuns(p, header ? runs.Select(x => x with { Style = x.Style | RunStyle.Bold }).ToList() : runs);
                row.Append(new W.TableCell(cellProps, p));
            }
            table.Append(row);
        }
        return table;
    }

    private W.Run Picture(DocPicture pic)
    {
        var part = main.AddImagePart(pic.Png ? ImagePartType.Png : ImagePartType.Jpeg);
        using (var s = new MemoryStream(pic.Data)) part.FeedData(s);
        var rel = main.GetIdOfPart(part);
        // 96 dpi, fit within the text width and 8" of height.
        double cx = pic.Width * 9525.0, cy = pic.Height * 9525.0;
        var scale = Math.Min(1, Math.Min(5943600 / cx, 7315200 / cy));
        var (w, h) = ((long)(cx * scale), (long)(cy * scale));
        var id = ++_pictureId;
        var alt = WordWriter.Escape(DocMarkdown.Clean(pic.Alt));
        var xml = $"""
            <w:drawing xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><wp:inline distT="0" distB="0" distL="0" distR="0"><wp:extent cx="{w}" cy="{h}"/><wp:effectExtent l="0" t="0" r="0" b="0"/><wp:docPr id="{id}" name="Picture {id}" descr="{alt}"/><wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect="1"/></wp:cNvGraphicFramePr><a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture"><pic:pic><pic:nvPicPr><pic:cNvPr id="{id}" name="Picture {id}" descr="{alt}"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed="{rel}"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{w}" cy="{h}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing>
            """;
        return new W.Run(new W.Drawing(xml));
    }

    // ------------------------------------------------------------------ numbering

    private int BulletNum()
    {
        if (_bulletNum is { } n) return n;
        var numbering = Numbering();
        _bulletAbstract ??= AddAbstract(numbering, ordered: false);
        return (_bulletNum = AddNum(numbering, _bulletAbstract.Value, null, 0)).Value;
    }

    /// <summary>Each numbered list counts on its own, from its own first number.</summary>
    private int OrderedNum(int listId, int number, int level)
    {
        if (_orderedNums.TryGetValue(listId, out var n)) return n;
        var numbering = Numbering();
        _orderedAbstract ??= AddAbstract(numbering, ordered: true);
        return _orderedNums[listId] = AddNum(numbering, _orderedAbstract.Value, number, level);
    }

    private W.Numbering Numbering()
    {
        var part = main.NumberingDefinitionsPart ?? main.AddNewPart<NumberingDefinitionsPart>();
        return part.Numbering ??= new W.Numbering();
    }

    private static int AddAbstract(W.Numbering numbering, bool ordered)
    {
        var id = numbering.Elements<W.AbstractNum>().Select(a => a.AbstractNumberId?.Value ?? 0).DefaultIfEmpty(-1).Max() + 1;
        var levels = string.Concat(Enumerable.Range(0, 9).Select(i =>
        {
            var (format, text) = ordered
                ? (i % 3) switch { 0 => ("decimal", $"%{i + 1}."), 1 => ("lowerLetter", $"%{i + 1}."), _ => ("lowerRoman", $"%{i + 1}.") }
                : (i % 3) switch { 0 => ("bullet", "•"), 1 => ("bullet", "◦"), _ => ("bullet", "▪") };
            return $"""<w:lvl w:ilvl="{i}"><w:start w:val="1"/><w:numFmt w:val="{format}"/><w:lvlText w:val="{text}"/><w:lvlJc w:val="left"/><w:pPr><w:ind w:left="{720 * (i + 1)}" w:hanging="360"/></w:pPr></w:lvl>""";
        }));
        var abstractNum = new W.AbstractNum($"""<w:abstractNum xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main" w:abstractNumId="{id}"><w:multiLevelType w:val="hybridMultilevel"/>{levels}</w:abstractNum>""");
        // Abstract definitions come before the numbers that use them.
        if (numbering.Elements<W.AbstractNum>().LastOrDefault() is { } last) numbering.InsertAfter(abstractNum, last);
        else numbering.PrependChild(abstractNum);
        return id;
    }

    private static int AddNum(W.Numbering numbering, int abstractId, int? start, int level)
    {
        var id = numbering.Elements<W.NumberingInstance>().Select(n => n.NumberID?.Value ?? 0).DefaultIfEmpty(0).Max() + 1;
        var num = new W.NumberingInstance(new W.AbstractNumId { Val = abstractId }) { NumberID = id };
        // A new number restarts the count; it starts at the list's own first number.
        if (start is { } s)
            num.Append(new W.LevelOverride(new W.StartOverrideNumberingValue { Val = s }) { LevelIndex = level });
        numbering.Append(num);
        return id;
    }
}

/// <summary>Replaces text inside one paragraph, whose text may be split over several runs.</summary>
internal static class TextReplace
{
    public static int InParagraph<T>(List<T> texts, Func<T, string> get, Action<T, string> set, string find, string replaceWith)
    {
        if (find.Length == 0 || texts.Count == 0) return 0;
        var joined = string.Concat(texts.Select(get));
        var count = Count(joined, find);
        if (count == 0) return 0;
        // Where each match sits inside one run, that run keeps its look.
        foreach (var t in texts)
            if (get(t).Contains(find, StringComparison.Ordinal)) set(t, get(t).Replace(find, replaceWith, StringComparison.Ordinal));
        // Matches that cross runs: the paragraph's text goes into its first run.
        if (Count(string.Concat(texts.Select(get)), find) > 0 && Count(string.Concat(texts.Select(get)), find) > Count(replaceWith, find) * count)
        {
            set(texts[0], joined.Replace(find, replaceWith, StringComparison.Ordinal));
            foreach (var t in texts.Skip(1)) set(t, "");
        }
        return count;
    }

    private static int Count(string text, string find)
    {
        if (find.Length == 0) return 0;
        var n = 0;
        for (var i = text.IndexOf(find, StringComparison.Ordinal); i >= 0; i = text.IndexOf(find, i + find.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
