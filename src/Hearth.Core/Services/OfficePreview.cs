using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Hearth.Core.Services;

/// <summary>
/// Read-only previews of Word (.docx), Excel (.xlsx) and PowerPoint (.pptx) files as Markdown, for the Files page and
/// for bots reading files: headings, paragraphs with bold and italic, lists and tables; each sheet's first rows; each
/// slide's title, text, tables and speaker notes. Text is escaped, so nothing in a file can add links, pictures or
/// markup of its own. Big or odd files are cut short rather than read whole.
/// </summary>
public static partial class OfficePreview
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>The most a part of the file may unpack to (guards against "zip bombs").</summary>
    private const long MaxPart = 60_000_000;
    private const int MaxBlocks = 3000, MaxRows = 200, MaxColumns = 30, MaxSheets = 12, MaxCell = 200, MaxSlides = 200;

    public static bool Handles(string extension) => extension.ToLowerInvariant() is ".docx" or ".dotx" or ".xlsx" or ".pptx" or ".potx";

    /// <summary>A preview of the file, or null when it isn't one this can read.</summary>
    public static string? ToMarkdown(string extension, byte[] file)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            return extension.ToLowerInvariant() switch
            {
                ".docx" or ".dotx" => Word(zip),
                ".xlsx" => Excel(zip),
                ".pptx" or ".potx" => Slides(zip),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException or FormatException) { return null; }
    }

    // ------------------------------------------------------------------ Word

    private static string? Word(ZipArchive zip)
    {
        if (Load(zip, MainPart(zip, "word/document.xml"))?.Root?.Element(W + "body") is not { } body) return null;
        var sb = new StringBuilder();
        var blocks = 0;
        foreach (var block in body.Elements())
        {
            if (++blocks > MaxBlocks) { sb.AppendLine("\n*…the rest of the document isn't shown.*"); break; }
            if (block.Name == W + "p") Paragraph(sb, block);
            else if (block.Name == W + "tbl") Table(sb, block);
        }
        var text = MultiBlank().Replace(sb.ToString(), "\n\n").Trim();
        return text.Length == 0 ? "*This document has no text.*" : text;
    }

    private static void Paragraph(StringBuilder sb, XElement p)
    {
        var text = Runs(p).Trim();
        if (text.Length == 0) { sb.AppendLine(); return; }
        var style = p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")?.Value ?? "";
        var level = p.Element(W + "pPr")?.Element(W + "numPr")?.Element(W + "ilvl")?.Attribute(W + "val")?.Value;
        if (style.Equals("Title", StringComparison.OrdinalIgnoreCase)) sb.Append("# ");
        else if (HeadingLevel().Match(style) is { Success: true } h) sb.Append(new string('#', Math.Clamp(int.Parse(h.Groups[1].Value) + 1, 2, 6))).Append(' ');
        else if (level is not null) sb.Append(new string(' ', 2 * Math.Clamp(int.TryParse(level, out var l) ? l : 0, 0, 6))).Append("- ");
        sb.AppendLine(text);
        if (level is null) sb.AppendLine(); // list items stay together; other paragraphs are blocks of their own
    }

    /// <summary>A paragraph's text, with bold and italic runs marked (neighboring runs alike are joined first).</summary>
    private static string Runs(XElement p)
    {
        var parts = new List<(string text, bool bold, bool italic)>();
        foreach (var r in p.Descendants(W + "r"))
        {
            if (r.Ancestors(W + "p").FirstOrDefault() != p) continue; // a paragraph inside a text box: skipped
            var text = string.Concat(r.Elements().Select(e =>
                e.Name == W + "t" ? e.Value : e.Name == W + "tab" || e.Name == W + "br" ? " " : ""));
            if (text.Length == 0) continue;
            var props = r.Element(W + "rPr");
            bool On(string name) => props?.Element(W + name) is { } e && e.Attribute(W + "val")?.Value is null or "1" or "true" or "on";
            var (bold, italic) = (On("b"), On("i"));
            if (parts.Count > 0 && parts[^1].bold == bold && parts[^1].italic == italic) parts[^1] = (parts[^1].text + text, bold, italic);
            else parts.Add((text, bold, italic));
        }
        var sb = new StringBuilder();
        foreach (var (text, bold, italic) in parts)
        {
            var core = text.Trim();
            if (core.Length == 0 || !(bold || italic)) { sb.Append(Escape(text)); continue; }
            var start = text.IndexOf(core, StringComparison.Ordinal);
            var mark = (bold ? "**" : "") + (italic ? "*" : "");
            sb.Append(text[..start]).Append(mark).Append(Escape(core)).Append(italic ? "*" : "").Append(bold ? "**" : "").Append(text[(start + core.Length)..]);
        }
        return sb.ToString();
    }

    private static void Table(StringBuilder sb, XElement tbl)
    {
        var rows = tbl.Elements(W + "tr").Take(MaxRows)
            .Select(tr => tr.Elements(W + "tc").Take(MaxColumns)
                .Select(tc => Cell(string.Join(" ", tc.Elements(W + "p").Select(Runs).Where(t => t.Trim().Length > 0)))).ToList())
            .Where(r => r.Count > 0).ToList();
        if (rows.Count == 0) return;
        sb.AppendLine();
        Grid(sb, rows);
        sb.AppendLine();
    }

    // ------------------------------------------------------------------ Excel

    private static string? Excel(ZipArchive zip)
    {
        var main = MainPart(zip, "xl/workbook.xml");
        if (Load(zip, main)?.Root is not { } workbook) return null;
        var targets = Targets(zip, main);
        string Of(string type, string fallback) => targets.Values.FirstOrDefault(t => t.Type.EndsWith("/" + type, StringComparison.Ordinal)).Path ?? fallback;
        var strings = (Load(zip, Of("sharedStrings", "xl/sharedStrings.xml"))?.Root?.Elements(S + "si") ?? [])
            .Select(si => string.Concat(si.Descendants(S + "t").Select(t => t.Value))).ToList();
        var dates = DateStyles(Load(zip, Of("styles", "xl/styles.xml")));

        var sheets = workbook.Element(S + "sheets")?.Elements(S + "sheet").ToList() ?? [];
        if (sheets.Count == 0) return "*This workbook has no sheets.*";
        var sb = new StringBuilder();
        foreach (var sheet in sheets.Take(MaxSheets))
        {
            var name = (string?)sheet.Attribute("name") ?? "Sheet";
            if (sheets.Count > 1) sb.AppendLine($"## {Escape(name)}").AppendLine();
            var path = targets.TryGetValue((string?)sheet.Attribute(R + "id") ?? "", out var target) ? target.Path : null;
            if (path is null || Load(zip, path)?.Root?.Element(S + "sheetData") is not { } data) { sb.AppendLine("*Couldn't read this sheet.*").AppendLine(); continue; }

            var rows = new List<List<string>>();
            var more = false;
            foreach (var row in data.Elements(S + "row"))
            {
                if (rows.Count == MaxRows) { more = true; break; }
                var cells = new List<string>();
                foreach (var c in row.Elements(S + "c"))
                {
                    var col = Column((string?)c.Attribute("r")) ?? cells.Count;
                    if (col >= MaxColumns) continue;
                    while (cells.Count < col) cells.Add("");
                    cells.Add(Cell(Escape(Value(c, strings, dates))));
                }
                // Keep row numbers lined up when rows are skipped.
                var at = int.TryParse((string?)row.Attribute("r"), out var n) ? n - 1 : rows.Count;
                while (rows.Count < at && rows.Count < MaxRows) rows.Add([]);
                if (rows.Count < MaxRows) rows.Add(cells);
            }
            while (rows.Count > 0 && rows[^1].All(c => c.Length == 0)) rows.RemoveAt(rows.Count - 1);
            if (rows.Count == 0) sb.AppendLine("*Empty sheet.*");
            else Grid(sb, rows);
            if (more) sb.AppendLine().AppendLine($"*Only the first {MaxRows} rows are shown.*");
            sb.AppendLine();
        }
        if (sheets.Count > MaxSheets) sb.AppendLine($"*…and {sheets.Count - MaxSheets} more sheets.*");
        return sb.ToString().Trim();
    }

    private static string Value(XElement c, List<string> strings, HashSet<int> dates)
    {
        var type = (string?)c.Attribute("t");
        var v = c.Element(S + "v")?.Value;
        // A formula Excel hasn't worked out yet (as in files bots make) shows as itself.
        var formula = c.Element(S + "f")?.Value is { Length: > 0 } f ? "=" + f : "";
        switch (type)
        {
            case "s": return int.TryParse(v, out var i) && i >= 0 && i < strings.Count ? strings[i] : "";
            case "inlineStr": return string.Concat(c.Descendants(S + "t").Select(t => t.Value));
            case "b": return v is null ? formula : v == "1" ? "TRUE" : "FALSE";
            case "str" or "e": return v ?? formula;
        }
        if (v is null) return formula;
        if (int.TryParse((string?)c.Attribute("s"), out var style) && dates.Contains(style)
            && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 0 and < 2958466)
        {
            var when = DateTime.FromOADate(serial);
            return when.TimeOfDay == TimeSpan.Zero ? when.ToString("d", CultureInfo.CurrentCulture) : when.ToString("g", CultureInfo.CurrentCulture);
        }
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("0.##########", CultureInfo.CurrentCulture) : v;
    }

    /// <summary>The cell styles that show dates, so their serial numbers read as dates.</summary>
    private static HashSet<int> DateStyles(XDocument? styles)
    {
        var result = new HashSet<int>();
        if (styles?.Root is not { } root) return result;
        var custom = (root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? [])
            .Where(f => IsDateFormat((string?)f.Attribute("formatCode") ?? ""))
            .Select(f => (int?)f.Attribute("numFmtId") ?? -1).ToHashSet();
        var i = 0;
        foreach (var xf in root.Element(S + "cellXfs")?.Elements(S + "xf") ?? [])
        {
            var id = (int?)xf.Attribute("numFmtId") ?? 0;
            if (id is >= 14 and <= 22 or >= 45 and <= 47 || custom.Contains(id)) result.Add(i);
            i++;
        }
        return result;
    }

    private static bool IsDateFormat(string code)
    {
        var plain = Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", ""); // quoted text, colors and escapes aren't the format
        return plain.IndexOfAny(['d', 'y', 'h', 's']) >= 0 || (plain.Contains('m') && !plain.Contains('0') && !plain.Contains('#'));
    }

    /// <summary>"C7" → 2.</summary>
    private static int? Column(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference)
        {
            if (ch is < 'A' or > 'Z') break;
            n = n * 26 + (ch - 'A' + 1);
        }
        return n == 0 ? null : n - 1;
    }

    // ------------------------------------------------------------------ PowerPoint

    private static string? Slides(ZipArchive zip)
    {
        var main = MainPart(zip, "ppt/presentation.xml");
        if (Load(zip, main)?.Root is not { } pres) return null;
        var targets = Targets(zip, main);
        var ids = pres.Element(P + "sldIdLst")?.Elements(P + "sldId").ToList() ?? [];
        if (ids.Count == 0) return "*This presentation has no slides.*";
        var sb = new StringBuilder();
        var n = 0;
        foreach (var id in ids)
        {
            if (++n > MaxSlides) { sb.AppendLine($"*…and {ids.Count - MaxSlides} more slides.*"); break; }
            if (!targets.TryGetValue((string?)id.Attribute(R + "id") ?? "", out var target) || Load(zip, target.Path)?.Root is not { } slide) continue;
            string? title = null;
            var body = new StringBuilder();
            foreach (var shape in slide.Descendants().Where(e => e.Name == P + "sp" || e.Name == P + "graphicFrame" || e.Name == P + "pic"))
            {
                var nv = shape.Elements().FirstOrDefault();
                var name = (string?)nv?.Element(P + "cNvPr")?.Attribute("name") ?? "";
                var ph = nv?.Element(P + "nvPr")?.Element(P + "ph");
                var type = (string?)ph?.Attribute("type");
                // Slide numbers, footers and the marking boxes Hearth adds aren't content.
                if (type is "sldNum" or "dt" or "ftr" or "hdr" || name.StartsWith("Marking ", StringComparison.Ordinal)) continue;
                if (shape.Name == P + "pic")
                {
                    var alt = (string?)nv?.Element(P + "cNvPr")?.Attribute("descr");
                    body.AppendLine($"*\\[Picture{(string.IsNullOrWhiteSpace(alt) ? "" : ": " + Escape(alt))}\\]*").AppendLine();
                    continue;
                }
                if (shape.Name == P + "graphicFrame")
                {
                    var rows = shape.Descendants(A + "tr").Take(MaxRows)
                        .Select(tr => tr.Elements(A + "tc").Take(MaxColumns).Select(tc => Cell(string.Join(" ", tc.Descendants(A + "p").Select(SlideText)))).ToList())
                        .Where(r => r.Count > 0).ToList();
                    if (rows.Count > 0) { Grid(body, rows); body.AppendLine(); }
                    continue;
                }
                var paragraphs = shape.Element(P + "txBody")?.Elements(A + "p").ToList() ?? [];
                if (type is "title" or "ctrTitle")
                {
                    title = string.Join(" ", paragraphs.Select(SlideText)).Trim();
                    continue;
                }
                var bullets = ph is not null && type is null or "body" or "obj";
                foreach (var p in paragraphs)
                {
                    var text = SlideText(p).Trim();
                    if (text.Length == 0) continue;
                    var props = p.Element(A + "pPr");
                    if (bullets && props?.Element(A + "buNone") is null)
                        body.Append(new string(' ', 2 * Math.Clamp((int?)props?.Attribute("lvl") ?? 0, 0, 6))).Append("- ").AppendLine(text);
                    else body.AppendLine(text).AppendLine();
                }
                body.AppendLine();
            }
            if (n > 1) sb.AppendLine("---").AppendLine();
            sb.AppendLine($"## {n}. {(title is { Length: > 0 } ? title : "(no title)")}").AppendLine();
            sb.Append(body);
            var notes = Targets(zip, target.Path).Values.FirstOrDefault(t => t.Type.EndsWith("/notesSlide", StringComparison.Ordinal));
            if (notes.Path is not null && Load(zip, notes.Path)?.Root is { } page)
            {
                var text = string.Join(" ", page.Descendants(P + "sp")
                    .Where(sp => (string?)sp.Elements().FirstOrDefault()?.Element(P + "nvPr")?.Element(P + "ph")?.Attribute("type") == "body")
                    .SelectMany(sp => sp.Descendants(A + "p")).Select(SlideText).Where(t => t.Trim().Length > 0));
                if (text.Length > 0) sb.AppendLine($"> **Speaker notes:** {text}").AppendLine();
            }
        }
        var result = MultiBlank().Replace(sb.ToString(), "\n\n").Trim();
        return result.Length == 0 ? "*This presentation has no text.*" : result;
    }

    private static string SlideText(XElement p) => Escape(string.Concat(p.Elements().Select(e =>
        e.Name == A + "r" || e.Name == A + "fld" ? (string?)e.Element(A + "t") ?? "" : e.Name == A + "br" ? " " : "")));

    /// <summary>
    /// The file's main part, as the package's own relationships name it. Usually word/document.xml (or the like), but
    /// Office and other tools may use another name, for example word/document2.xml after a template becomes a document.
    /// </summary>
    private static string MainPart(ZipArchive zip, string usual) =>
        Targets(zip, "").Values.FirstOrDefault(t => t.Type.EndsWith("/officeDocument", StringComparison.Ordinal)).Path is { Length: > 0 } main ? main : usual;

    /// <summary>A part's relationships: id → (type, path inside the zip). "" gives the package's own.</summary>
    private static Dictionary<string, (string Type, string Path)> Targets(ZipArchive zip, string part)
    {
        var cut = part.LastIndexOf('/');
        var (dir, name) = cut < 0 ? ("", part) : (part[..cut], part[(cut + 1)..]);
        var result = new Dictionary<string, (string, string)>();
        foreach (var r in Load(zip, (dir.Length > 0 ? dir + "/" : "") + "_rels/" + name + ".rels")?.Root?.Elements(Rel + "Relationship") ?? [])
        {
            if ((string?)r.Attribute("TargetMode") == "External") continue;
            var target = (string?)r.Attribute("Target") ?? "";
            var segments = new List<string>();
            foreach (var seg in (target.StartsWith('/') ? target : dir + "/" + target).Split('/'))
            {
                if (seg == "..") { if (segments.Count > 0) segments.RemoveAt(segments.Count - 1); }
                else if (seg is not ("." or "")) segments.Add(seg);
            }
            result[(string?)r.Attribute("Id") ?? ""] = ((string?)r.Attribute("Type") ?? "", string.Join('/', segments));
        }
        return result;
    }

    // ------------------------------------------------------------------ shared

    private static void Grid(StringBuilder sb, List<List<string>> rows)
    {
        var width = Math.Max(1, rows.Max(r => r.Count));
        string Line(List<string> r) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < r.Count && r[i].Length > 0 ? r[i] : " ")) + " |";
        sb.AppendLine(Line(rows[0]));
        sb.AppendLine("|" + string.Concat(Enumerable.Repeat(" --- |", width)));
        foreach (var r in rows.Skip(1)) sb.AppendLine(Line(r));
    }

    private static string Cell(string text)
    {
        text = text.ReplaceLineEndings(" ").Trim();
        return text.Length > MaxCell ? text[..MaxCell] + "…" : text;
    }

    /// <summary>Text shown as itself: Markdown's special characters are escaped.</summary>
    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (ch is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '#' or '|' or '~' or '$' or '!' or '{' or '}') sb.Append('\\');
            sb.Append(ch);
        }
        // A paragraph starting "1." or "-" would turn into a list.
        return LeadingMarker().Replace(sb.ToString(), m => m.Value.Replace(".", "\\.").Replace("-", "\\-").Replace("+", "\\+"));
    }

    private static XDocument? Load(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(path);
        if (entry is null) return null;
        if (entry.Length > MaxPart) throw new InvalidDataException("Part of the file is too big to preview.");
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    [GeneratedRegex(@"\n{3,}")] private static partial Regex MultiBlank();
    [GeneratedRegex(@"^heading\s*(\d)$", RegexOptions.IgnoreCase)] private static partial Regex HeadingLevel();
    [GeneratedRegex(@"^(\s*)(\d+\.|[-+])(?=\s|$)")] private static partial Regex LeadingMarker();
}
