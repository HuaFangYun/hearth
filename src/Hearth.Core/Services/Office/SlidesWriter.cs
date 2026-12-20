using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;
using P14 = DocumentFormat.OpenXml.Office2010.PowerPoint;

namespace Hearth.Core.Services.Office;

/// <summary>A rectangle on a slide, in EMUs (914,400 to the inch).</summary>
internal readonly record struct Rect(long X, long Y, long W, long H);

/// <summary>
/// PowerPoint (.pptx) decks with Microsoft's Open XML SDK. Slides come from Markdown: a new slide at each "---" and
/// at each top heading; the heading is the slide's title, lists become bullets, and lines after "Notes:" become
/// speaker notes. Text that won't fit shrinks, then moves to a "(continued)" slide; long tables do the same and
/// repeat their header row. Adding slides to someone's own deck uses that deck's own layouts.
/// </summary>
public static partial class SlidesWriter
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.presentationml.presentation";
    private const long Width = 12192000, Height = 6858000;
    private const double EmuPerPt = 12700;

    public static byte[] Create(IReadOnlyList<DocBlock> blocks, DocOptions options)
    {
        using var ms = new MemoryStream();
        using (var doc = PresentationDocument.Create(ms, PresentationDocumentType.Presentation))
        {
            var pres = doc.AddPresentationPart();
            var deck = Template(pres);
            var specs = Plan(blocks, options.Title, firstMayBeTitle: true, deck.Area);
            if (specs.Count == 0) specs.Add(new SlideSpec { Kind = SlideKind.Title, Title = string.IsNullOrWhiteSpace(options.Title) ? "Untitled" : options.Title.Trim() });
            var ids = new StringBuilder();
            uint id = 256;
            foreach (var spec in specs)
            {
                var (_, rel) = AddSlide(pres, deck, spec, options.Marking);
                ids.Append($"<p:sldId id=\"{id++}\" r:id=\"{rel}\"/>");
            }
            Feed(pres, $"<p:presentation {Ns} saveSubsetFonts=\"1\"><p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst>"
                + $"<p:notesMasterIdLst><p:notesMasterId r:id=\"rId3\"/></p:notesMasterIdLst><p:sldIdLst>{ids}</p:sldIdLst>"
                + $"<p:sldSz cx=\"{Width}\" cy=\"{Height}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            doc.PackageProperties.Title = options.Title;
            doc.PackageProperties.Creator = "Hearth";
            doc.PackageProperties.Created = DateTime.UtcNow;
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return ms.ToArray();
    }

    /// <summary>Adds slides at the end of a deck, in the deck's own layouts. Returns the file and how many slides were added.</summary>
    public static (byte[] file, int added) Append(byte[] file, IReadOnlyList<DocBlock> blocks, string? marking)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        var added = 0;
        using (var doc = PresentationDocument.Open(ms, true))
        {
            var pres = doc.PresentationPart ?? throw new InvalidDataException("This PowerPoint file has no presentation in it.");
            var deck = ReadDeck(pres);
            var specs = Plan(blocks, null, firstMayBeTitle: false, deck.Area);
            if (specs.Any(s => s.Notes.Count > 0) && deck.NotesMaster is null) deck.NotesMaster = AddNotesMaster(pres);
            var presentation = pres.Presentation!;
            var list = presentation.SlideIdList ??= new P.SlideIdList();
            var next = Math.Max(256U, list.Elements<P.SlideId>().Select(x => x.Id?.Value ?? 0U).DefaultIfEmpty(255U).Max() + 1);
            var section = presentation.Descendants<P14.Section>().LastOrDefault();
            foreach (var spec in specs)
            {
                var (_, rel) = AddSlide(pres, deck, spec, marking);
                list.Append(new P.SlideId { Id = next, RelationshipId = rel });
                // Decks with sections list every slide in one.
                if (section is not null) (section.SectionSlideIdList ??= new P14.SectionSlideIdList()).Append(new P14.SectionSlideIdListEntry { Id = next });
                next++;
                added++;
            }
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return (ms.ToArray(), added);
    }

    /// <summary>PowerPoint template kinds a company template may be (macro-enabled ones aren't used).</summary>
    public static readonly string[] TemplateExtensions = [".potx", ".pptx"];

    /// <summary>
    /// A new deck in a company template's look: its slide master, layouts, theme, fonts and logo. The template's own slides
    /// (samples and instructions) are left out; the content's slides use its title, content and section layouts.
    /// </summary>
    public static byte[] FromTemplate(byte[] template, IReadOnlyList<DocBlock> blocks, DocOptions options, List<string> notes)
    {
        using var ms = new MemoryStream();
        ms.Write(template);
        ms.Position = 0;
        using (var doc = PresentationDocument.Open(ms, true))
        {
            if (doc.DocumentType == PresentationDocumentType.Template) doc.ChangeDocumentType(PresentationDocumentType.Presentation);
            else if (doc.DocumentType != PresentationDocumentType.Presentation)
                throw new ArgumentException("Templates with macros (.potm, .pptm) and slide shows (.ppsx) aren't used. Save the template as a .potx or .pptx.");
            var pres = doc.PresentationPart ?? throw new InvalidDataException("That template has no presentation in it.");
            var presentation = pres.Presentation ?? throw new InvalidDataException("That template has no presentation in it.");

            // The template's own slides go; its masters, layouts and theme stay.
            var sample = 0;
            foreach (var sid in presentation.SlideIdList?.Elements<P.SlideId>().ToList() ?? [])
            {
                if (sid.RelationshipId?.Value is { } rel && pres.GetPartById(rel) is SlidePart part) pres.DeletePart(part);
                sid.Remove();
                sample++;
            }
            presentation.CustomShowList?.Remove();
            foreach (var ext in presentation.Descendants<P.PresentationExtension>().Where(e => e.Descendants<P14.SectionList>().Any()).ToList()) ext.Remove();
            if (sample > 0) notes.Add($"The template's {sample} sample slide{(sample == 1 ? " was" : "s were")} left out; its layouts, theme and master were used.");

            var deck = ReadDeck(pres);
            var specs = Plan(blocks, options.Title, firstMayBeTitle: true, deck.Area);
            if (specs.Count == 0) specs.Add(new SlideSpec { Kind = SlideKind.Title, Title = string.IsNullOrWhiteSpace(options.Title) ? "Untitled" : options.Title.Trim() });
            if (specs.Any(s => s.Notes.Count > 0) && deck.NotesMaster is null) deck.NotesMaster = AddNotesMaster(pres);
            var list = presentation.SlideIdList ??= new P.SlideIdList();
            var next = 256U;
            foreach (var spec in specs)
            {
                var (_, rel) = AddSlide(pres, deck, spec, options.Marking);
                list.Append(new P.SlideId { Id = next++, RelationshipId = rel });
            }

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

    /// <summary>Replaces text on every slide and in the speaker notes. Returns how many.</summary>
    public static (byte[] file, int count) Replace(byte[] file, string find, string replaceWith)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        var count = 0;
        using (var doc = PresentationDocument.Open(ms, true))
        {
            foreach (var slide in Slides(doc))
            {
                var roots = new List<DocumentFormat.OpenXml.OpenXmlElement?> { slide.Slide, slide.NotesSlidePart?.NotesSlide };
                foreach (var root in roots.OfType<DocumentFormat.OpenXml.OpenXmlElement>())
                    foreach (var p in root.Descendants<A.Paragraph>().ToList())
                        count += TextReplace.InParagraph(p.Descendants<A.Text>().ToList(), t => t.Text, (t, s) => t.Text = s, find, replaceWith);
            }
            if (count > 0) doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return (ms.ToArray(), count);
    }

    /// <summary>Removes slide <paramref name="number"/> (counting from 1). Returns the file and the slide's title.</summary>
    public static (byte[] file, string title) DeleteSlide(byte[] file, int number)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        string title;
        using (var doc = PresentationDocument.Open(ms, true))
        {
            var pres = doc.PresentationPart ?? throw new InvalidDataException("This PowerPoint file has no presentation in it.");
            var ids = pres.Presentation?.SlideIdList?.Elements<P.SlideId>().ToList() ?? [];
            if (number < 1 || number > ids.Count) throw new ArgumentException($"There's no slide {number}: the deck has {ids.Count} slide{(ids.Count == 1 ? "" : "s")}.");
            var sid = ids[number - 1];
            var part = (SlidePart)pres.GetPartById(sid.RelationshipId!.Value!);
            title = TitleOf(part) ?? $"slide {number}";
            foreach (var entry in pres.Presentation!.Descendants<P14.SectionSlideIdListEntry>().Where(e => e.Id?.Value == sid.Id?.Value).ToList()) entry.Remove();
            sid.Remove();
            pres.DeletePart(part);
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return (ms.ToArray(), title);
    }

    public static int Count(byte[] file)
    {
        using var ms = new MemoryStream(file);
        using var doc = PresentationDocument.Open(ms, false);
        return doc.PresentationPart?.Presentation?.SlideIdList?.Elements<P.SlideId>().Count() ?? 0;
    }

    private static IEnumerable<SlidePart> Slides(PresentationDocument doc)
    {
        var pres = doc.PresentationPart;
        foreach (var id in pres?.Presentation?.SlideIdList?.Elements<P.SlideId>() ?? [])
            if (id.RelationshipId?.Value is { } rel && pres!.GetPartById(rel) is SlidePart slide) yield return slide;
    }

    private static string? TitleOf(SlidePart slide) =>
        slide.Slide?.Descendants<P.Shape>().FirstOrDefault(s => s.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape?.Type?.Value is { } t
            && (t == P.PlaceholderValues.Title || t == P.PlaceholderValues.CenteredTitle))?.TextBody?.InnerText is { Length: > 0 } text ? text : null;

    // ------------------------------------------------------------------ planning: which slides, with what on them

    internal enum SlideKind { Title, Content, Section }

    internal sealed class SlideSpec
    {
        public SlideKind Kind = SlideKind.Content;
        public string? Title;
        public List<DocBlock> Text = [];
        public DocTable? Table;
        public List<DocPicture> Pictures = [];
        public List<DocBlock> Notes = [];
    }

    internal static List<SlideSpec> Plan(IReadOnlyList<DocBlock> blocks, string? deckTitle, bool firstMayBeTitle, Rect area)
    {
        // A new slide at each rule or page break, and at each top heading (H1 when there are several, else H1 and H2).
        var splitAt = blocks.Count(b => b is DocHeading { Level: 1 }) >= 2 ? 1 : 2;
        var groups = new List<List<DocBlock>> { new() };
        foreach (var b in blocks)
        {
            if (b is DocRule or DocPageBreak) { groups.Add([]); continue; }
            if (b is DocHeading h && h.Level <= splitAt && groups[^1].Count > 0) groups.Add([]);
            groups[^1].Add(b);
        }

        var specs = new List<SlideSpec>();
        foreach (var group in groups.Where(g => g.Count > 0))
        {
            string? title = null;
            var body = group;
            if (group[0] is DocHeading th)
            {
                title = SlideTitle(DocMarkdown.Text(th.Runs));
                body = group.Skip(1).ToList();
            }
            // Speaker notes: everything from a "Notes:" line on.
            var notes = new List<DocBlock>();
            var at = body.FindIndex(b => b is DocParagraph p && NotesLine().IsMatch(DocMarkdown.Text(p.Runs).TrimStart()));
            if (at >= 0)
            {
                var rest = NotesLine().Replace(DocMarkdown.Text(((DocParagraph)body[at]).Runs).TrimStart(), "", 1).Trim();
                if (rest.Length > 0) notes.Add(new DocParagraph([new DocRun(rest)]));
                notes.AddRange(body.Skip(at + 1));
                body = body.Take(at).ToList();
            }
            // One table to a slide.
            var chunks = new List<List<DocBlock>> { new() };
            foreach (var b in body)
            {
                if (b is DocTable && chunks[^1].Any(x => x is DocTable)) chunks.Add([]);
                chunks[^1].Add(b);
            }
            for (var i = 0; i < chunks.Count; i++)
            {
                var spec = new SlideSpec { Title = i == 0 ? title : Continued(title), Notes = i == 0 ? notes : [] };
                foreach (var b in chunks[i])
                    switch (b)
                    {
                        case DocTable t: spec.Table = t; break;
                        case DocPicture pic: spec.Pictures.Add(pic); break;
                        default: spec.Text.Add(b); break;
                    }
                specs.Add(spec);
            }
        }

        if (firstMayBeTitle)
        {
            var first = specs.FirstOrDefault();
            var titleLike = first is { Title: not null, Table: null, Pictures.Count: 0 } && first.Text.Count <= 3 && first.Text.All(b => b is DocParagraph)
                && first.Text.Sum(b => DocMarkdown.Text(((DocParagraph)b).Runs).Length) <= 300;
            if (titleLike) first!.Kind = SlideKind.Title;
            else if (!string.IsNullOrWhiteSpace(deckTitle)) specs.Insert(0, new SlideSpec { Kind = SlideKind.Title, Title = deckTitle.Trim() });
        }
        foreach (var s in specs.Where(s => s.Kind == SlideKind.Content && s.Title is not null && s.Text.Count == 0 && s.Table is null && s.Pictures.Count == 0))
            s.Kind = SlideKind.Section;

        return specs.SelectMany(s => s.Kind == SlideKind.Content ? Fit(s, area) : [s]).ToList();
    }

    private static string SlideTitle(string text) => SlidePrefix().Replace(text.Trim(), "").Trim() is { Length: > 0 } t ? t : text.Trim();

    private static string? Continued(string? title) => title is null ? null : title.EndsWith("(continued)") ? title : title + " (continued)";

    /// <summary>Splits a slide whose text or table won't fit, onto "(continued)" slides.</summary>
    private static IEnumerable<SlideSpec> Fit(SlideSpec s, Rect area)
    {
        var r = Arrange(s, area);
        if (r.Text is { } tr && Scale(s.Text, tr) is null && s.Text.Count > 1)
        {
            var cut = SplitPoint(s.Text);
            var first = new SlideSpec { Title = s.Title, Text = s.Text.Take(cut).ToList(), Notes = s.Notes, Pictures = s.Pictures };
            var rest = new SlideSpec { Title = Continued(s.Title), Text = s.Text.Skip(cut).ToList(), Table = s.Table };
            return Fit(first, area).Concat(Fit(rest, area));
        }
        if (s.Table is { } t && r.Table is { } tb && TableFit(t, tb) is null && t.Rows.Count - t.HeaderRows > 1)
        {
            var take = Math.Max(1, RowsThatFit(t, tb));
            var head = t.Rows.Take(t.HeaderRows).ToList();
            var first = new SlideSpec { Title = s.Title, Text = s.Text, Notes = s.Notes, Pictures = s.Pictures, Table = t with { Rows = [.. head, .. t.Rows.Skip(t.HeaderRows).Take(take)] } };
            var rest = new SlideSpec { Title = Continued(s.Title), Table = t with { Rows = [.. head, .. t.Rows.Skip(t.HeaderRows + take)] } };
            return new[] { first }.Concat(Fit(rest, area));
        }
        return [s];
    }

    private static int SplitPoint(List<DocBlock> text)
    {
        static bool Starts(DocBlock b) => b is not DocListItem li || (li.Level == 0 && !li.Continued);
        var mid = text.Count / 2;
        for (var d = 0; d < text.Count; d++)
        {
            if (mid + d < text.Count && mid + d > 0 && Starts(text[mid + d])) return mid + d;
            if (mid - d > 0 && Starts(text[mid - d])) return mid - d;
        }
        return Math.Max(1, mid);
    }

    private sealed record Regions(Rect? Text, Rect? Table, Rect? Pictures);

    /// <summary>Where text, a table and pictures go: pictures on the right, text above the table.</summary>
    private static Regions Arrange(SlideSpec s, Rect area)
    {
        bool text = s.Text.Count > 0, table = s.Table is not null, pics = s.Pictures.Count > 0;
        const long gap = 182880;
        var main = area;
        Rect? pictures = null;
        if (pics && (text || table))
        {
            var w = (long)(area.W * 0.56);
            main = area with { W = w };
            pictures = new Rect(area.X + w + gap, area.Y, area.W - w - gap, area.H);
        }
        else if (pics) pictures = area;
        if (text && table)
        {
            var want = (long)(TextHeight(s.Text, main.W, 0.85, 0.1) * EmuPerPt);
            var th = Math.Clamp(want, (long)(main.H * 0.18), (long)(main.H * 0.45));
            return new(main with { H = th }, new Rect(main.X, main.Y + th + gap / 2, main.W, main.H - th - gap / 2), pictures);
        }
        return new(text ? main : null, table ? main : null, pictures);
    }

    // ------------------------------------------------------------------ fitting text and tables

    private static readonly int[] Scales = [100000, 92500, 85000, 77500, 70000, 62500, 55000];

    /// <summary>The font scale (and line spacing cut) that fits the text, or null when even the smallest won't.</summary>
    private static (int scale, int reduction)? Scale(List<DocBlock> text, Rect r)
    {
        foreach (var s in Scales)
        {
            var reduction = s >= 92500 ? 0 : s >= 77500 ? 10000 : 20000;
            if (TextHeight(text, r.W, s / 100000.0, reduction / 100000.0) <= r.H / EmuPerPt) return (s, reduction);
        }
        return null;
    }

    private static int LevelSize(int level) => level switch { <= 0 => 24, 1 => 20, 2 => 18, _ => 16 };

    /// <summary>About how tall the text is, in points, in a box this wide (EMUs).</summary>
    private static double TextHeight(List<DocBlock> blocks, long widthEmu, double scale, double reduction)
    {
        var width = widthEmu / EmuPerPt - 14.4;
        double height = 7.2;
        foreach (var b in blocks)
        {
            var (text, level, size, mono) = b switch
            {
                DocListItem li => (DocMarkdown.Text(li.Runs) + (li.Checked is null ? "" : "xx"), li.Level, LevelSize(li.Level), false),
                DocParagraph p => (DocMarkdown.Text(p.Runs), -1, LevelSize(0), false),
                DocHeading h => (DocMarkdown.Text(h.Runs), -1, LevelSize(0), false),
                DocCode c => (c.Text, -1, 14, true),
                _ => ("", -1, LevelSize(0), false),
            };
            var indent = level < 0 ? 0 : 18 + 36 * level;
            var px = size * scale;
            var perLine = Math.Max(4, (width - indent) / (px * (mono ? 0.6 : 0.52)));
            var lines = text.Split('\n').Sum(line => Math.Max(1, (int)Math.Ceiling(line.Length / perLine)));
            height += lines * px * 1.2 * (1 - reduction) + (level <= 0 ? 10 : 5) * scale;
        }
        return height;
    }

    private sealed record TableLayout(int Size, long[] Columns, long[] Rows);

    private static readonly int[] TableSizes = [14, 12, 11, 10];

    /// <summary>Column widths, row heights and font size that fit the table in the box, or null.</summary>
    private static TableLayout? TableFit(DocTable t, Rect r)
    {
        foreach (var size in TableSizes)
            if (TableLayoutAt(t, r.W, size) is var layout && layout.Rows.Sum() <= r.H) return layout;
        return null;
    }

    private static int RowsThatFit(DocTable t, Rect r)
    {
        var layout = TableLayoutAt(t, r.W, 11);
        long used = layout.Rows.Take(t.HeaderRows).Sum();
        var n = 0;
        foreach (var h in layout.Rows.Skip(t.HeaderRows))
        {
            if (used + h > r.H) break;
            used += h;
            n++;
        }
        return n;
    }

    private static TableLayout TableLayoutAt(DocTable t, long width, int size)
    {
        var columns = Math.Max(1, t.Rows.Max(r => r.Count));
        var natural = Enumerable.Range(0, columns).Select(c => Math.Clamp(t.Rows.Max(r => c < r.Count ? DocMarkdown.Text(r[c]).Length : 0), 3, 40)).ToArray();
        var total = natural.Sum();
        var widths = natural.Select(n => width * n / total).ToArray();
        widths[^1] = width - widths[..^1].Sum();
        var rows = t.Rows.Select(row => Enumerable.Range(0, columns).Max(c =>
        {
            var text = c < row.Count ? DocMarkdown.Text(row[c]) : "";
            var perLine = Math.Max(3, (widths[c] / EmuPerPt - 14.4) / (size * 0.52));
            var lines = text.Split('\n').Sum(l => Math.Max(1, (int)Math.Ceiling(l.Length / perLine)));
            return (long)((lines * size * 1.2 + 7.2) * EmuPerPt);
        })).ToArray();
        return new(size, widths, rows);
    }

    // ------------------------------------------------------------------ writing slides

    internal sealed class Deck
    {
        public required SlideLayoutPart Title, Content, Section, TitleOnly;
        public required Rect Area;
        public uint BodyIdx = 1, SubtitleIdx = 1;
        public uint? SlideNumberIdx;
        public long Width = SlidesWriter.Width, Height = SlidesWriter.Height;
        public NotesMasterPart? NotesMaster;
    }

    private static (SlidePart part, string rel) AddSlide(PresentationPart pres, Deck deck, SlideSpec s, string? marking)
    {
        var slide = pres.AddNewPart<SlidePart>();
        var empty = s.Text.Count == 0 && s.Table is null && s.Pictures.Count == 0;
        slide.AddPart(s.Kind switch { SlideKind.Title => deck.Title, SlideKind.Section => deck.Section, _ => empty ? deck.TitleOnly : deck.Content });
        var links = new Dictionary<string, string>();
        string Link(string url) => links.TryGetValue(url, out var rid) ? rid : links[url] = slide.AddHyperlinkRelationship(new Uri(url), true).Id;

        var shapes = new StringBuilder();
        var id = 2;
        switch (s.Kind)
        {
            case SlideKind.Title:
                shapes.Append(Placeholder(id++, "Title", "<p:ph type=\"ctrTitle\"/>", null, $"<a:bodyPr>{TitleFit(s.Title ?? "", deck.Area.W, 50)}</a:bodyPr>",
                    $"<a:p>{Runs([new DocRun(s.Title ?? "")], Link)}</a:p>"));
                if (s.Text.Count > 0)
                    shapes.Append(Placeholder(id++, "Subtitle", $"<p:ph type=\"subTitle\" idx=\"{deck.SubtitleIdx}\"/>", null, "<a:bodyPr><a:normAutofit/></a:bodyPr>",
                        string.Concat(s.Text.OfType<DocParagraph>().Select(p => $"<a:p>{Runs(p.Runs, Link)}</a:p>"))));
                break;
            case SlideKind.Section:
                shapes.Append(Placeholder(id++, "Title", "<p:ph type=\"title\"/>", null, $"<a:bodyPr>{TitleFit(s.Title ?? "", deck.Area.W, 44)}</a:bodyPr>",
                    $"<a:p>{Runs([new DocRun(s.Title ?? "")], Link)}</a:p>"));
                break;
            default:
                var r = Arrange(s, deck.Area);
                if (s.Title is { } title)
                    shapes.Append(Placeholder(id++, "Title", "<p:ph type=\"title\"/>", null, $"<a:bodyPr>{TitleFit(title, deck.Area.W, 36)}</a:bodyPr>",
                        $"<a:p>{Runs([new DocRun(title)], Link)}</a:p>"));
                if (r.Text is { } tr)
                {
                    var (scale, reduction) = Scale(s.Text, tr) ?? (Scales[^1], 20000);
                    var autofit = scale == 100000 ? "<a:normAutofit/>" : $"<a:normAutofit fontScale=\"{scale}\"{(reduction > 0 ? $" lnSpcReduction=\"{reduction}\"" : "")}/>";
                    shapes.Append(Placeholder(id++, "Content", $"<p:ph idx=\"{deck.BodyIdx}\"/>", tr == deck.Area ? null : tr, $"<a:bodyPr>{autofit}</a:bodyPr>",
                        TextParagraphs(s.Text, Link)));
                }
                if (s.Table is { } table && r.Table is { } tb) shapes.Append(TableXml(id++, table, tb, Link));
                if (r.Pictures is { } pr)
                    foreach (var (pic, at) in PlacePictures(s.Pictures, pr))
                    {
                        var image = slide.AddImagePart(pic.Png ? ImagePartType.Png : ImagePartType.Jpeg);
                        using (var data = new MemoryStream(pic.Data)) image.FeedData(data);
                        shapes.Append(PictureXml(id++, pic, slide.GetIdOfPart(image), at));
                    }
                if (deck.SlideNumberIdx is { } numberIdx)
                    shapes.Append($"<p:sp><p:nvSpPr><p:cNvPr id=\"{id++}\" name=\"Slide Number\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldNum\" sz=\"quarter\" idx=\"{numberIdx}\"/></p:nvPr></p:nvSpPr><p:spPr/>"
                        + $"<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:fld id=\"{FieldId}\" type=\"slidenum\"><a:rPr lang=\"en-US\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-US\"/></a:p></p:txBody></p:sp>");
                break;
        }
        if (marking is { Length: > 0 })
        {
            shapes.Append(Marking(id++, marking, deck, top: true));
            shapes.Append(Marking(id++, marking, deck, top: false));
        }
        Feed(slide, $"<p:sld {Ns}><p:cSld><p:spTree>{Group}{shapes}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");

        if (s.Notes.Count > 0 && deck.NotesMaster is { } master)
        {
            var notes = slide.AddNewPart<NotesSlidePart>();
            notes.AddPart(master);
            notes.AddPart(slide);
            Feed(notes, NotesXml(s.Notes));
        }
        return (slide, pres.GetIdOfPart(slide));
    }

    private static string Placeholder(int id, string name, string ph, Rect? at, string bodyPr, string paragraphs) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name} {id - 1}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr>{ph}</p:nvPr></p:nvSpPr>"
        + $"<p:spPr>{Xfrm(at)}</p:spPr><p:txBody>{bodyPr}<a:lstStyle/>{(paragraphs.Length > 0 ? paragraphs : "<a:p><a:endParaRPr lang=\"en-US\" dirty=\"0\"/></a:p>")}</p:txBody></p:sp>";

    private static string Xfrm(Rect? at) => at is { } r ? $"<a:xfrm><a:off x=\"{r.X}\" y=\"{r.Y}\"/><a:ext cx=\"{r.W}\" cy=\"{r.H}\"/></a:xfrm>" : "";

    private static string TitleFit(string title, long widthEmu, double size)
    {
        var perLine = (widthEmu / EmuPerPt - 14.4) / (size * 0.5);
        var lines = Math.Ceiling(title.Length / perLine);
        return lines <= 2 ? "<a:normAutofit/>" : lines <= 3 ? "<a:normAutofit fontScale=\"85000\"/>" : "<a:normAutofit fontScale=\"70000\" lnSpcReduction=\"10000\"/>";
    }

    private static string TextParagraphs(List<DocBlock> blocks, Func<string, string> link)
    {
        var sb = new StringBuilder();
        var starts = new Dictionary<int, int>();
        foreach (var b in blocks)
        {
            switch (b)
            {
                case DocParagraph p:
                    sb.Append($"<a:p><a:pPr marL=\"0\" indent=\"0\"><a:buNone/></a:pPr>{Runs(p.Runs, link, italic: p.Quote)}</a:p>");
                    break;
                case DocHeading h:
                    sb.Append($"<a:p><a:pPr marL=\"0\" indent=\"0\"><a:buNone/></a:pPr>{Runs(h.Runs, link, bold: true)}</a:p>");
                    break;
                case DocListItem li:
                    var lvl = Math.Min(li.Level, 8);
                    if (!starts.ContainsKey(li.ListId)) starts[li.ListId] = li.Number;
                    string ppr;
                    if (li.Continued) ppr = $"<a:pPr marL=\"{228600 + 457200 * lvl}\" lvl=\"{lvl}\" indent=\"0\"><a:buNone/></a:pPr>";
                    else if (li.Checked is not null) ppr = $"<a:pPr lvl=\"{lvl}\"><a:buNone/></a:pPr>";
                    else if (li.Ordered)
                    {
                        var scheme = (lvl % 3) switch { 0 => "arabicPeriod", 1 => "alphaLcPeriod", _ => "romanLcPeriod" };
                        var start = starts[li.ListId] != 1 ? $" startAt=\"{starts[li.ListId]}\"" : "";
                        ppr = $"<a:pPr lvl=\"{lvl}\"><a:buFont typeface=\"+mj-lt\"/><a:buAutoNum type=\"{scheme}\"{start}/></a:pPr>";
                    }
                    else ppr = lvl == 0 ? "" : $"<a:pPr lvl=\"{lvl}\"/>";
                    IReadOnlyList<DocRun> runs = li.Checked is { } done ? [new DocRun(done ? "☑ " : "☐ "), .. li.Runs] : li.Runs;
                    sb.Append($"<a:p>{ppr}{Runs(runs, link)}</a:p>");
                    break;
                case DocCode code:
                    foreach (var line in code.Text.Replace("\r", "").Split('\n'))
                        sb.Append("<a:p><a:pPr marL=\"0\" indent=\"0\"><a:buNone/></a:pPr>"
                            + (line.Length == 0 ? "<a:endParaRPr lang=\"en-US\" sz=\"1400\" dirty=\"0\"/>"
                                : $"<a:r><a:rPr lang=\"en-US\" sz=\"1400\" dirty=\"0\"><a:latin typeface=\"Consolas\"/></a:rPr><a:t>{Esc(line.Replace("\t", "    "))}</a:t></a:r>")
                            + "</a:p>");
                    break;
            }
        }
        return sb.ToString();
    }

    private static string Runs(IReadOnlyList<DocRun> runs, Func<string, string> link, bool bold = false, bool italic = false, int? size = null, string? color = null)
    {
        var sb = new StringBuilder();
        foreach (var r in runs)
        {
            var lines = DocMarkdown.Clean(r.Text).Replace("\r", "").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append($"<a:br><a:rPr lang=\"en-US\"{(size is { } s ? $" sz=\"{s}\"" : "")} dirty=\"0\"/></a:br>");
                if (lines[i].Length > 0) sb.Append($"<a:r>{RunProps(r, link, bold, italic, size, color)}<a:t>{Esc(lines[i])}</a:t></a:r>");
            }
        }
        return sb.ToString();
    }

    private static string RunProps(DocRun r, Func<string, string> link, bool bold, bool italic, int? size, string? color)
    {
        var b = bold || r.Style.HasFlag(RunStyle.Bold);
        var i = italic || r.Style.HasFlag(RunStyle.Italic);
        var attrs = " lang=\"en-US\"" + (size is { } s ? $" sz=\"{s}\"" : "") + (b ? " b=\"1\"" : "") + (i ? " i=\"1\"" : "")
            + (r.Style.HasFlag(RunStyle.Strike) ? " strike=\"sngStrike\"" : "") + " dirty=\"0\"";
        var inner = (color is null ? "" : $"<a:solidFill>{color}</a:solidFill>")
            + (r.Style.HasFlag(RunStyle.Code) ? "<a:latin typeface=\"Consolas\"/>" : "")
            + (r.Link is { } url ? $"<a:hlinkClick r:id=\"{link(url)}\"/>" : "");
        return inner.Length == 0 ? $"<a:rPr{attrs}/>" : $"<a:rPr{attrs}>{inner}</a:rPr>";
    }

    private static string TableXml(int id, DocTable t, Rect r, Func<string, string> link)
    {
        var layout = TableFit(t, r) ?? TableLayoutAt(t, r.W, TableSizes[^1]);
        var columns = layout.Columns.Length;
        var sb = new StringBuilder();
        sb.Append($"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"{id}\" name=\"Table {id - 1}\"/><p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr>");
        sb.Append($"<p:xfrm><a:off x=\"{r.X}\" y=\"{r.Y}\"/><a:ext cx=\"{r.W}\" cy=\"{layout.Rows.Sum()}\"/></p:xfrm>");
        sb.Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl><a:tblPr firstRow=\"1\" bandRow=\"1\"/><a:tblGrid>");
        foreach (var w in layout.Columns) sb.Append($"<a:gridCol w=\"{w}\"/>");
        sb.Append("</a:tblGrid>");
        const string line = "<a:solidFill><a:srgbClr val=\"BFBFBF\"/></a:solidFill>";
        for (var i = 0; i < t.Rows.Count; i++)
        {
            var header = i < t.HeaderRows;
            var fill = header ? "<a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill>"
                : (i - t.HeaderRows) % 2 == 1 ? "<a:solidFill><a:srgbClr val=\"F2F2F2\"/></a:solidFill>" : "<a:noFill/>";
            sb.Append($"<a:tr h=\"{layout.Rows[i]}\">");
            for (var c = 0; c < columns; c++)
            {
                var runs = c < t.Rows[i].Count ? t.Rows[i][c] : [];
                var align = (c < t.Columns.Count ? t.Columns[c] : DocAlign.Left) switch { DocAlign.Center => "ctr", DocAlign.Right => "r", _ => "l" };
                var text = Runs(runs, link, bold: header, size: layout.Size * 100, color: header ? "<a:schemeClr val=\"bg1\"/>" : null);
                sb.Append($"<a:tc><a:txBody><a:bodyPr/><a:lstStyle/><a:p><a:pPr algn=\"{align}\"/>{text}<a:endParaRPr lang=\"en-US\" sz=\"{layout.Size * 100}\" dirty=\"0\"/></a:p></a:txBody>");
                sb.Append($"<a:tcPr marL=\"91440\" marR=\"91440\" marT=\"45720\" marB=\"45720\" anchor=\"ctr\"><a:lnL w=\"6350\">{line}</a:lnL><a:lnR w=\"6350\">{line}</a:lnR><a:lnT w=\"6350\">{line}</a:lnT><a:lnB w=\"6350\">{line}</a:lnB>{fill}</a:tcPr></a:tc>");
            }
            sb.Append("</a:tr>");
        }
        sb.Append("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>");
        return sb.ToString();
    }

    /// <summary>Lays pictures out in the grid that shows them biggest, never more than twice their own size.</summary>
    private static IEnumerable<(DocPicture pic, Rect at)> PlacePictures(List<DocPicture> pics, Rect r)
    {
        const long gap = 137160;
        var n = pics.Count;
        var best = (cols: 1, area: -1.0);
        for (var cols = 1; cols <= n; cols++)
        {
            var rows = (n + cols - 1) / cols;
            double cw = (r.W - gap * (cols - 1)) / (double)cols, ch = (r.H - gap * (rows - 1)) / (double)rows;
            var area = pics.Sum(p => { var s = Fit(p, cw, ch); return p.Width * s * p.Height * s; });
            if (area > best.area) best = (cols, area);
        }
        var columns = best.cols;
        var rowCount = (n + columns - 1) / columns;
        double cellW = (r.W - gap * (columns - 1)) / (double)columns, cellH = (r.H - gap * (rowCount - 1)) / (double)rowCount;
        for (var i = 0; i < n; i++)
        {
            var p = pics[i];
            var s = Fit(p, cellW, cellH);
            long w = (long)(p.Width * s), h = (long)(p.Height * s);
            var x = r.X + (long)((i % columns) * (cellW + gap) + (cellW - w) / 2);
            var y = r.Y + (long)((i / columns) * (cellH + gap) + (cellH - h) / 2);
            yield return (p, new Rect(x, y, w, h));
        }

        static double Fit(DocPicture p, double w, double h) => Math.Min(Math.Min(w / p.Width, h / p.Height), 9525.0 * 2);
    }

    private static string PictureXml(int id, DocPicture pic, string rel, Rect at) =>
        $"<p:pic><p:nvPicPr><p:cNvPr id=\"{id}\" name=\"Picture {id - 1}\" descr=\"{Esc(DocMarkdown.Clean(pic.Alt))}\"/><p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>"
        + $"<p:blipFill><a:blip r:embed=\"{rel}\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr>{Xfrm(at)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>";

    private static string Marking(int id, string marking, Deck deck, bool top)
    {
        var h = (long)(deck.Height * 0.04);
        var w = (long)(deck.Width * 0.4);
        var at = new Rect((deck.Width - w) / 2, top ? (long)(deck.Height * 0.007) : deck.Height - h - (long)(deck.Height * 0.007), w, h);
        return $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Marking {(top ? "Top" : "Bottom")}\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr>"
            + $"<p:spPr>{Xfrm(at)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/></p:spPr>"
            + "<p:txBody><a:bodyPr wrap=\"square\" lIns=\"0\" tIns=\"0\" rIns=\"0\" bIns=\"0\" anchor=\"ctr\"><a:noAutofit/></a:bodyPr><a:lstStyle/>"
            + $"<a:p><a:pPr algn=\"ctr\"/><a:r><a:rPr lang=\"en-US\" sz=\"1200\" b=\"1\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"000000\"/></a:solidFill></a:rPr><a:t>{Esc(DocMarkdown.Clean(marking))}</a:t></a:r></a:p></p:txBody></p:sp>";
    }

    private static string NotesXml(List<DocBlock> notes)
    {
        var paragraphs = new StringBuilder();
        foreach (var b in notes)
        {
            var (prefix, runs) = b switch
            {
                DocListItem li => (new string(' ', li.Level * 4) + (li.Continued ? "   " : li.Ordered ? $"{li.Number}. " : "• "), li.Runs),
                DocParagraph p => ("", p.Runs),
                DocHeading h => ("", h.Runs),
                DocCode c => ("", [new DocRun(c.Text)]),
                DocTable t => ("", [new DocRun(string.Join("\n", t.Rows.Select(r => string.Join(" | ", r.Select(DocMarkdown.Text)))))]),
                _ => ("", (IReadOnlyList<DocRun>)[]),
            };
            paragraphs.Append($"<a:p>{Runs([new DocRun(prefix), .. runs.Select(r => r with { Link = null })], _ => "")}</a:p>");
        }
        return $"<p:notes {Ns}><p:cSld><p:spTree>{Group}"
            + "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image Placeholder 1\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr><p:spPr/></p:sp>"
            + "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Notes Placeholder 2\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr><p:spPr/>"
            + $"<p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody></p:sp></p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>";
    }

    // ------------------------------------------------------------------ someone's own deck

    /// <summary>The layouts and content area of an existing deck.</summary>
    private static Deck ReadDeck(PresentationPart pres)
    {
        var size = pres.Presentation?.SlideSize;
        long w = size?.Cx?.Value ?? Width, h = size?.Cy?.Value ?? Height;
        var master = pres.SlideMasterParts.FirstOrDefault() ?? throw new InvalidDataException("This PowerPoint file has no slide master.");
        var layouts = master.SlideLayoutParts.ToList();
        if (layouts.Count == 0) throw new InvalidDataException("This PowerPoint file has no slide layouts.");
        SlideLayoutPart? Of(P.SlideLayoutValues type) => layouts.FirstOrDefault(l => l.SlideLayout?.Type?.Value == type);
        var content = Of(P.SlideLayoutValues.Object) ?? Of(P.SlideLayoutValues.Text) ?? Of(P.SlideLayoutValues.TwoObjects) ?? layouts[0];
        var titleOnly = Of(P.SlideLayoutValues.TitleOnly) ?? content;
        var title = Of(P.SlideLayoutValues.Title) ?? content;

        var body = Placeholders(content.SlideLayout).FirstOrDefault(p => p.Type is null || p.Type == P.PlaceholderValues.Body || p.Type == P.PlaceholderValues.Object);
        var masterBody = Placeholders(master.SlideMaster).FirstOrDefault(p => p.Type == P.PlaceholderValues.Body);
        var area = body.At ?? masterBody.At ?? new Rect((long)(w * 0.069), (long)(h * 0.266), (long)(w * 0.8625), (long)(h * 0.6345));
        var number = Placeholders(content.SlideLayout).FirstOrDefault(p => p.Type == P.PlaceholderValues.SlideNumber);
        var subtitle = Placeholders(title.SlideLayout).FirstOrDefault(p => p.Type == P.PlaceholderValues.SubTitle);
        return new Deck
        {
            Title = title, Content = content, Section = Of(P.SlideLayoutValues.SectionHeader) ?? titleOnly, TitleOnly = titleOnly,
            Area = area, BodyIdx = body.Index ?? 1, SubtitleIdx = subtitle.Index ?? 1, SlideNumberIdx = number.Index,
            Width = w, Height = h, NotesMaster = pres.NotesMasterPart,
        };
    }

    private record struct Ph(P.PlaceholderValues? Type, uint? Index, Rect? At);

    private static IEnumerable<Ph> Placeholders(DocumentFormat.OpenXml.OpenXmlElement? root)
    {
        foreach (var sp in root?.Descendants<P.Shape>() ?? [])
        {
            if (sp.NonVisualShapeProperties?.ApplicationNonVisualDrawingProperties?.PlaceholderShape is not { } ph) continue;
            Rect? at = sp.ShapeProperties?.Transform2D is { Offset: { } off, Extents: { } ext }
                ? new Rect(off.X?.Value ?? 0, off.Y?.Value ?? 0, ext.Cx?.Value ?? 0, ext.Cy?.Value ?? 0) : null;
            yield return new Ph(ph.Type?.Value, ph.Index?.Value, at is { W: > 0, H: > 0 } ? at : null);
        }
    }

    private static NotesMasterPart AddNotesMaster(PresentationPart pres)
    {
        var notes = pres.AddNewPart<NotesMasterPart>();
        Feed(notes.AddNewPart<ThemePart>(), ThemeXml);
        Feed(notes, NotesMasterXml);
        pres.Presentation!.NotesMasterIdList = new P.NotesMasterIdList(new P.NotesMasterId { Id = pres.GetIdOfPart(notes) });
        return notes;
    }

    // ------------------------------------------------------------------ Hearth's own template

    private static Deck Template(PresentationPart pres)
    {
        var master = pres.AddNewPart<SlideMasterPart>("rId1");
        var theme = master.AddNewPart<ThemePart>("rId5");
        Feed(theme, ThemeXml);
        pres.AddPart(theme, "rId2");
        string[] xml = [TitleLayoutXml, ContentLayoutXml, SectionLayoutXml, TitleOnlyLayoutXml];
        var layouts = new SlideLayoutPart[xml.Length];
        for (var i = 0; i < xml.Length; i++)
        {
            layouts[i] = master.AddNewPart<SlideLayoutPart>($"rId{i + 1}");
            Feed(layouts[i], xml[i]);
            layouts[i].AddPart(master, "rId1");
        }
        Feed(master, MasterXml);
        var notes = pres.AddNewPart<NotesMasterPart>("rId3");
        Feed(notes.AddNewPart<ThemePart>("rId1"), ThemeXml);
        Feed(notes, NotesMasterXml);
        Feed(pres.AddNewPart<PresentationPropertiesPart>("rId4"), $"<p:presentationPr {Ns}/>");
        Feed(pres.AddNewPart<TableStylesPart>("rId5"), "<a:tblStyleLst xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" def=\"{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}\"/>");
        return new Deck
        {
            Title = layouts[0], Content = layouts[1], Section = layouts[2], TitleOnly = layouts[3],
            Area = new Rect(838200, 1825625, 10515600, 4351338), SlideNumberIdx = 12, NotesMaster = notes,
        };
    }

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var s = new MemoryStream(Encoding.UTF8.GetBytes(Compact().Replace(xml, "><")));
        part.FeedData(s);
    }

    private static string Esc(string text) => SecurityElement.Escape(text) ?? "";

    private const string Ns = "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";
    private const string Group = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";
    private const string FieldId = "{5D1C4E9A-3B7F-4A62-9E1D-8C2F6B0A7D34}";
    private const string Prompt = "<a:p><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master title style</a:t></a:r><a:endParaRPr lang=\"en-US\"/></a:p>";
    private const string Gray = "<a:solidFill><a:srgbClr val=\"595959\"/></a:solidFill>";

    private static string Bar(int id, long y) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"Accent Bar\"/><p:cNvSpPr/><p:nvPr userDrawn=\"1\"/></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"838200\" y=\"{y}\"/><a:ext cx=\"1828800\" cy=\"54864\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill><a:ln><a:noFill/></a:ln></p:spPr></p:sp>";

    private static string LayoutSp(int id, string name, string ph, string spPr, string bodyPr, string lstStyle, string text) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr>{ph}</p:nvPr></p:nvSpPr><p:spPr>{spPr}</p:spPr><p:txBody>{bodyPr}<a:lstStyle>{lstStyle}</a:lstStyle>{text}</p:txBody></p:sp>";

    private static string At(long x, long y, long w, long h) => $"<a:xfrm><a:off x=\"{x}\" y=\"{y}\"/><a:ext cx=\"{w}\" cy=\"{h}\"/></a:xfrm>";

    private static readonly string NumberSp =
        LayoutSp(4, "Slide Number Placeholder 3", "<p:ph type=\"sldNum\" sz=\"quarter\" idx=\"12\"/>", "", "<a:bodyPr/>", "",
            $"<a:p><a:fld id=\"{FieldId}\" type=\"slidenum\"><a:rPr lang=\"en-US\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-US\"/></a:p>");

    private static string Layout(string type, string name, bool masterShapes, string shapes) =>
        $"<p:sldLayout {Ns} type=\"{type}\"{(masterShapes ? "" : " showMasterSp=\"0\"")} preserve=\"1\"><p:cSld name=\"{name}\"><p:spTree>{Group}{shapes}</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>";

    private static readonly string TitleLayoutXml = Layout("title", "Title Slide", false,
        LayoutSp(2, "Title 1", "<p:ph type=\"ctrTitle\"/>", At(838200, 1371600, 10515600, 2286000), "<a:bodyPr anchor=\"b\"><a:normAutofit/></a:bodyPr>",
            "<a:lvl1pPr algn=\"l\"><a:defRPr sz=\"5000\"/></a:lvl1pPr>", Prompt)
        + Bar(3, 3749040)
        + LayoutSp(4, "Subtitle 2", "<p:ph type=\"subTitle\" idx=\"1\"/>", At(838200, 3886200, 10515600, 1600200), "<a:bodyPr><a:normAutofit/></a:bodyPr>",
            $"<a:lvl1pPr marL=\"0\" indent=\"0\" algn=\"l\"><a:buNone/><a:defRPr sz=\"2400\">{Gray}</a:defRPr></a:lvl1pPr>",
            "<a:p><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master subtitle style</a:t></a:r><a:endParaRPr lang=\"en-US\"/></a:p>"));

    private static readonly string ContentLayoutXml = Layout("obj", "Title and Content", true,
        LayoutSp(2, "Title 1", "<p:ph type=\"title\"/>", "", "<a:bodyPr/>", "", Prompt)
        + LayoutSp(3, "Content Placeholder 2", "<p:ph idx=\"1\"/>", "", "<a:bodyPr/>", "",
            "<a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master text styles</a:t></a:r></a:p><a:p><a:pPr lvl=\"1\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Second level</a:t></a:r><a:endParaRPr lang=\"en-US\"/></a:p>")
        + NumberSp);

    private static readonly string SectionLayoutXml = Layout("secHead", "Section Header", false,
        LayoutSp(2, "Title 1", "<p:ph type=\"title\"/>", At(838200, 1709738, 10515600, 2852737), "<a:bodyPr anchor=\"b\"><a:normAutofit/></a:bodyPr>",
            "<a:lvl1pPr><a:defRPr sz=\"4400\"/></a:lvl1pPr>", Prompt)
        + Bar(3, 4636008)
        + LayoutSp(4, "Text Placeholder 2", "<p:ph type=\"body\" idx=\"1\"/>", At(838200, 4754880, 10515600, 1335024), "<a:bodyPr><a:normAutofit/></a:bodyPr>",
            $"<a:lvl1pPr marL=\"0\" indent=\"0\"><a:buNone/><a:defRPr sz=\"2000\">{Gray}</a:defRPr></a:lvl1pPr>",
            "<a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master text styles</a:t></a:r></a:p>"));

    private static readonly string TitleOnlyLayoutXml = Layout("titleOnly", "Title Only", true,
        LayoutSp(2, "Title 1", "<p:ph type=\"title\"/>", "", "<a:bodyPr/>", "", Prompt) + NumberSp);

    private static string Level(int n, int marL, int size, int before) =>
        $"<a:lvl{n}pPr marL=\"{marL}\" indent=\"-228600\" algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:lnSpc><a:spcPct val=\"90000\"/></a:lnSpc><a:spcBef><a:spcPts val=\"{before}\"/></a:spcBef><a:buFont typeface=\"Arial\" panose=\"020B0604020202020204\" pitchFamily=\"34\" charset=\"0\"/><a:buChar char=\"{(n % 2 == 1 ? "•" : "–")}\"/><a:defRPr sz=\"{size}\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl{n}pPr>";

    private static readonly string MasterXml =
        $"<p:sldMaster {Ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{Group}"
        + LayoutSp(2, "Title Placeholder 1", "<p:ph type=\"title\"/>", At(838200, 365125, 10515600, 1325563) + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>",
            "<a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\" anchor=\"b\"><a:normAutofit/></a:bodyPr>", "", Prompt)
        + LayoutSp(3, "Text Placeholder 2", "<p:ph type=\"body\" idx=\"1\"/>", At(838200, 1825625, 10515600, 4351338) + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>",
            "<a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\"><a:normAutofit/></a:bodyPr>", "",
            "<a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master text styles</a:t></a:r></a:p><a:p><a:pPr lvl=\"1\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Second level</a:t></a:r><a:endParaRPr lang=\"en-US\"/></a:p>")
        + LayoutSp(4, "Slide Number Placeholder 3", "<p:ph type=\"sldNum\" sz=\"quarter\" idx=\"4\"/>", At(8610600, 6356350, 2743200, 365125) + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>",
            "<a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\" anchor=\"ctr\"/>",
            "<a:lvl1pPr algn=\"r\"><a:defRPr sz=\"1200\"><a:solidFill><a:srgbClr val=\"7F7F7F\"/></a:solidFill></a:defRPr></a:lvl1pPr>",
            $"<a:p><a:fld id=\"{FieldId}\" type=\"slidenum\"><a:rPr lang=\"en-US\"/><a:t>‹#›</a:t></a:fld><a:endParaRPr lang=\"en-US\"/></a:p>")
        + "<p:sp><p:nvSpPr><p:cNvPr id=\"5\" name=\"Title Rule\"/><p:cNvSpPr/><p:nvPr userDrawn=\"1\"/></p:nvSpPr><p:spPr>" + At(838200, 1709738, 10515600, 19050)
        + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:solidFill><a:schemeClr val=\"accent1\"/></a:solidFill><a:ln><a:noFill/></a:ln></p:spPr></p:sp>"
        + "</p:spTree></p:cSld>"
        + "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>"
        + "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/><p:sldLayoutId id=\"2147483650\" r:id=\"rId2\"/><p:sldLayoutId id=\"2147483651\" r:id=\"rId3\"/><p:sldLayoutId id=\"2147483652\" r:id=\"rId4\"/></p:sldLayoutIdLst>"
        + "<p:txStyles><p:titleStyle><a:lvl1pPr algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:lnSpc><a:spcPct val=\"90000\"/></a:lnSpc><a:spcBef><a:spcPct val=\"0\"/></a:spcBef><a:buNone/>"
        + "<a:defRPr sz=\"3600\" b=\"1\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx2\"/></a:solidFill><a:latin typeface=\"+mj-lt\"/><a:ea typeface=\"+mj-ea\"/><a:cs typeface=\"+mj-cs\"/></a:defRPr></a:lvl1pPr></p:titleStyle>"
        + "<p:bodyStyle>" + Level(1, 228600, 2400, 1000) + Level(2, 685800, 2000, 500) + Level(3, 1143000, 1800, 500) + Level(4, 1600200, 1600, 500)
        + Level(5, 2057400, 1600, 500) + Level(6, 2514600, 1600, 500) + Level(7, 2971800, 1600, 500) + Level(8, 3429000, 1600, 500) + Level(9, 3886200, 1600, 500) + "</p:bodyStyle>"
        + "<p:otherStyle><a:defPPr><a:defRPr lang=\"en-US\"/></a:defPPr><a:lvl1pPr marL=\"0\" algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:defRPr sz=\"1800\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl1pPr></p:otherStyle>"
        + "</p:txStyles></p:sldMaster>";

    private static readonly string NotesMasterXml =
        $"<p:notesMaster {Ns}><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>{Group}"
        + "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image Placeholder 1\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"sldImg\" idx=\"2\"/></p:nvPr></p:nvSpPr>"
        + "<p:spPr>" + At(685800, 1143000, 5486400, 3086100) + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/><a:ln w=\"12700\"><a:solidFill><a:prstClr val=\"black\"/></a:solidFill></a:ln></p:spPr></p:sp>"
        + LayoutSp(3, "Notes Placeholder 2", "<p:ph type=\"body\" sz=\"quarter\" idx=\"3\"/>", At(685800, 4400550, 5486400, 3600450) + "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>",
            "<a:bodyPr vert=\"horz\" lIns=\"91440\" tIns=\"45720\" rIns=\"91440\" bIns=\"45720\" rtlCol=\"0\"/>", "",
            "<a:p><a:pPr lvl=\"0\"/><a:r><a:rPr lang=\"en-US\"/><a:t>Click to edit Master text styles</a:t></a:r></a:p>")
        + "</p:spTree></p:cSld>"
        + "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>"
        + "<p:notesStyle><a:lvl1pPr marL=\"0\" algn=\"l\" defTabSz=\"914400\" rtl=\"0\" eaLnBrk=\"1\" latinLnBrk=\"0\" hangingPunct=\"1\"><a:defRPr sz=\"1200\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/></a:defRPr></a:lvl1pPr></p:notesStyle>"
        + "</p:notesMaster>";

    private static string Line(int w) => $"<a:ln w=\"{w}\" cap=\"flat\" cmpd=\"sng\" algn=\"ctr\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:prstDash val=\"solid\"/><a:miter lim=\"800000\"/></a:ln>";

    private static readonly string ThemeXml =
        "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" name=\"Hearth\"><a:themeElements>"
        + "<a:clrScheme name=\"Hearth\"><a:dk1><a:srgbClr val=\"000000\"/></a:dk1><a:lt1><a:srgbClr val=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"1F3864\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2>"
        + "<a:accent1><a:srgbClr val=\"2F5496\"/></a:accent1><a:accent2><a:srgbClr val=\"C55A11\"/></a:accent2><a:accent3><a:srgbClr val=\"7F7F7F\"/></a:accent3><a:accent4><a:srgbClr val=\"BF9000\"/></a:accent4>"
        + "<a:accent5><a:srgbClr val=\"4472C4\"/></a:accent5><a:accent6><a:srgbClr val=\"548235\"/></a:accent6><a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>"
        + "<a:fontScheme name=\"Hearth\"><a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>"
        + "<a:fmtScheme name=\"Hearth\"><a:fillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"50000\"/></a:schemeClr></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"80000\"/></a:schemeClr></a:solidFill></a:fillStyleLst>"
        + "<a:lnStyleLst>" + Line(6350) + Line(12700) + Line(19050) + "</a:lnStyleLst>"
        + "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>"
        + "<a:bgFillStyleLst><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"><a:tint val=\"95000\"/></a:schemeClr></a:solidFill><a:solidFill><a:schemeClr val=\"phClr\"><a:shade val=\"90000\"/></a:schemeClr></a:solidFill></a:bgFillStyleLst></a:fmtScheme>"
        + "</a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";

    [GeneratedRegex(@">[ \t]*\r?\n\s*<")] private static partial Regex Compact();
    [GeneratedRegex(@"^slide\s*\d+\s*[:.\-–—]\s*", RegexOptions.IgnoreCase)] private static partial Regex SlidePrefix();
    [GeneratedRegex(@"^((speaker|presenter)\s+notes?|notes)\s*:", RegexOptions.IgnoreCase)] private static partial Regex NotesLine();
}
