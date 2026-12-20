using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Outline;
using UglyToad.PdfPig.Outline.Destinations;
using UglyToad.PdfPig.Writer;

namespace Hearth.Core.Services.Office;

/// <summary>
/// PDF files from <see cref="DocBlock"/>s, laid out with PdfPig (already part of Hearth): U.S. Letter pages with 1"
/// margins, wrapped text, headings in the PDF's bookmarks, lists, quotes, code, tables whose header row repeats on
/// each page, pictures, working links, and the marking (such as CUI) and "Page X of Y" on every page.
/// </summary>
public static class PdfWriter
{
    public const string Mime = "application/pdf";

    public static byte[] Create(IReadOnlyList<DocBlock> blocks, DocOptions options, List<string>? notes = null) =>
        new PdfLayout(options, notes ?? [], 0, landscape: Wide(blocks)).Render(blocks);

    /// <summary>Adds pages at the end of a PDF. Their page numbers carry on from the file's own.</summary>
    public static (byte[] file, int added) Append(byte[] file, IReadOnlyList<DocBlock> blocks, DocOptions options, List<string>? notes = null)
    {
        int existing;
        var info = new PdfDocumentBuilder.DocumentInformationBuilder { Producer = "Hearth" };
        using (var original = PdfDocument.Open(file))
        {
            existing = original.NumberOfPages;
            // Keep the file's title; its bookmarks (if any) don't survive joining the pages.
            info.Title = original.Information.Title;
            info.Author = original.Information.Author;
            info.Subject = original.Information.Subject;
            info.Creator = original.Information.Creator;
            if (original.TryGetBookmarks(out var marks) && marks.GetNodes().Any())
                notes?.Add("The PDF's bookmarks (its outline) weren't kept. To keep them, make the whole PDF again with make_document.");
        }
        var more = new PdfLayout(options with { Title = null }, notes ?? [], existing, landscape: Wide(blocks)).Render(blocks);
        var merged = PdfMerger.Merge(new[] { file, more }, null, PdfAStandard.None, info);
        return (merged, Count(more));
    }

    public static int Count(byte[] file)
    {
        using var doc = PdfDocument.Open(file);
        return doc.NumberOfPages;
    }

    /// <summary>Wide tables get landscape pages.</summary>
    private static bool Wide(IReadOnlyList<DocBlock> blocks) => blocks.OfType<DocTable>().Any(t => t.Rows.Count > 0 && t.Rows.Max(r => r.Count) > 6);
}

internal sealed class PdfLayout
{
    private const double Margin = 72;
    private static readonly (byte, byte, byte) Navy = (31, 56, 100), Blue = (47, 84, 150), LinkBlue = (5, 99, 193), Gray = (89, 89, 89),
        Rule = (191, 191, 191), HeaderFill = (217, 225, 242), CodeFill = (242, 242, 242), BarGray = (166, 166, 166);

    private sealed record Face(Standard14Font Kind, PdfDocumentBuilder.AddedFont Real, PdfDocumentBuilder.AddedFont Probe);
    private readonly record struct Piece(string Text, Face Font, double Size, double Width, string? Link, bool Strike, (byte, byte, byte)? Color);
    private sealed record Line(List<Piece> Pieces, double Width);

    private readonly PdfDocumentBuilder _doc = new();
    /// <summary>A builder that's never saved, for trying which characters a font can draw.</summary>
    private readonly PdfDocumentBuilder _probeDoc = new();
    private readonly PdfPageBuilder _probe;
    private readonly Face _regular, _bold, _italic, _boldItalic, _mono, _monoBold;
    private readonly Dictionary<(Standard14Font, char), double?> _widths = [];
    private readonly DocOptions _options;
    private readonly List<string> _notes;
    private readonly int _firstNumber;
    private readonly double _w, _h;
    private readonly List<PdfPageBuilder> _pages = [];
    private readonly List<(string Title, int Level, int Page, double Y)> _outline = [];
    private PdfPageBuilder _page = null!;
    private double _y;
    private bool _pageEmpty = true;
    private DocBlock? _previous;

    public PdfLayout(DocOptions options, List<string> notes, int pagesBefore, bool landscape)
    {
        _options = options;
        _notes = notes;
        _firstNumber = pagesBefore + 1;
        (_w, _h) = landscape ? (792.0, 612.0) : (612.0, 792.0);
        _probe = _probeDoc.AddPage(612, 792);
        Face Add(Standard14Font f) => new(f, _doc.AddStandard14Font(f), _probeDoc.AddStandard14Font(f));
        _regular = Add(Standard14Font.Helvetica);
        _bold = Add(Standard14Font.HelveticaBold);
        _italic = Add(Standard14Font.HelveticaOblique);
        _boldItalic = Add(Standard14Font.HelveticaBoldOblique);
        _mono = Add(Standard14Font.Courier);
        _monoBold = Add(Standard14Font.CourierBold);
    }

    private double Left => Margin;
    private double ContentWidth => _w - 2 * Margin;

    public byte[] Render(IReadOnlyList<DocBlock> blocks)
    {
        NewPage();
        if (_options.Title is { Length: > 0 } title && blocks.FirstOrDefault() is not DocHeading { Level: 1 })
            Heading([new DocRun(title)], 0, blocks.FirstOrDefault());
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (_previous is DocListItem && block is not DocListItem) _y -= 6;
            switch (block)
            {
                case DocHeading h: Heading(h.Runs, h.Level, i + 1 < blocks.Count ? blocks[i + 1] : null); break;
                case DocParagraph p:
                    if (p.Quote) Paragraph(p.Runs, 11, indent: 14, extra: RunStyle.Italic, color: Gray, after: 8, bar: true);
                    else Paragraph(p.Runs, 11, after: 8);
                    break;
                case DocListItem li: ListItem(li); break;
                case DocTable t: Table(t); break;
                case DocPicture pic: Picture(pic); break;
                case DocCode code: Code(code.Text); break;
                case DocRule: HorizontalRule(); break;
                case DocPageBreak: if (!_pageEmpty) NewPage(); break;
            }
            _previous = block;
        }
        Decorate();
        _doc.DocumentInformation.Title = _options.Title;
        _doc.DocumentInformation.Creator = "Hearth";
        _doc.DocumentInformation.Producer = "Hearth";
        if (_outline.Count > 0) _doc.Bookmarks = new Bookmarks(OutlineNodes());
        return _doc.Build();
    }

    // ------------------------------------------------------------------ blocks

    private void Heading(IReadOnlyList<DocRun> runs, int level, DocBlock? next)
    {
        var (size, before, after, color) = level switch
        {
            0 => (24.0, 0.0, 10.0, Navy),
            1 => (18.0, 18.0, 6.0, Navy),
            2 => (14.0, 14.0, 4.0, Blue),
            3 => (12.0, 12.0, 3.0, Navy),
            _ => (11.0, 10.0, 2.0, Blue),
        };
        var extra = level >= 5 ? RunStyle.Bold | RunStyle.Italic : RunStyle.Bold;
        var lines = Wrap(runs, size, ContentWidth, extra, color);
        var lineHeight = size * 1.25;
        if (!_pageEmpty) _y -= before;
        // Keep the heading with the start of what follows (all of it, for a picture).
        var own = lines.Count * lineHeight + 8;
        Need(own + Math.Min(KeepHeight(next), _h - 2 * Margin - own - 10));
        if (level is >= 1 and <= 3)
            _outline.Add((DocMarkdown.Text(runs).Trim(), level, _pages.Count, _y));
        foreach (var line in lines)
        {
            DrawLine(line, Left, _y - size, ContentWidth, DocAlign.Left);
            _y -= lineHeight;
            _pageEmpty = false;
        }
        if (level <= 1)
        {
            _y -= 2;
            Stroke(Rule, () => _page.DrawLine(new PdfPoint(Left, _y), new PdfPoint(Left + ContentWidth, _y), 0.75));
            _y -= 4;
        }
        _y -= after;
    }

    private double KeepHeight(DocBlock? next) => next switch
    {
        DocPicture p => PictureSize(p).h * 0.6 + 8,
        DocTable => 2 * (10 * 1.3 + 7) + 4,
        DocCode => 3 * 12.5 + 10,
        _ => 3 * 11 * 1.35,
    };

    /// <summary>A picture's size on the page: 96 dots to the inch, no wider than the text or taller than a page.</summary>
    private (double w, double h) PictureSize(DocPicture pic)
    {
        double w = pic.Width * 0.75, h = pic.Height * 0.75;
        var scale = Math.Min(1, Math.Min(ContentWidth / w, (_h - 2 * Margin - 24) / h));
        return (w * scale, h * scale);
    }

    private void Paragraph(IReadOnlyList<DocRun> runs, double size, double indent = 0, RunStyle extra = RunStyle.None, (byte, byte, byte)? color = null,
        double after = 8, bool bar = false, string? marker = null, double markerGap = 0)
    {
        var lines = Wrap(runs, size, ContentWidth - indent, extra, color);
        var lineHeight = size * 1.35;
        // No line left alone at the bottom of a page.
        Need(Math.Min(lines.Count, 2) * lineHeight);
        for (var i = 0; i < lines.Count; i++)
        {
            Need(lineHeight);
            var baseline = _y - size;
            if (bar) Fill(BarGray, () => _page.DrawRectangle(new PdfPoint(Left + 2, _y - lineHeight), 2.5, lineHeight, 0.1, true));
            if (i == 0 && marker is not null)
            {
                var face = FaceFor(RunStyle.None, false);
                var text = Sanitize(marker, face);
                _page.AddText(text, size, new PdfPoint(Left + indent - markerGap - Width(text, face, size), baseline), face.Real);
            }
            DrawLine(lines[i], Left + indent, baseline, ContentWidth - indent, DocAlign.Left);
            _y -= lineHeight;
            _pageEmpty = false;
        }
        _y -= after;
    }

    private void ListItem(DocListItem li)
    {
        var indent = 20.0 + 18 * li.Level;
        string? marker = null;
        if (!li.Continued)
            marker = li.Checked is { } done ? (done ? "[x]" : "[ ]")
                : li.Ordered ? (li.Level % 3) switch { 0 => li.Number + ".", 1 => Letters(li.Number) + ".", _ => Roman(li.Number) + "." }
                : (li.Level % 2 == 0 ? "•" : "–");
        Paragraph(li.Runs, 11, indent: indent, after: 3, marker: marker, markerGap: 6);
    }

    private void Code(string text)
    {
        const double size = 9, lineHeight = 12.5, pad = 4;
        var lines = new List<Line>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
            lines.AddRange(Wrap([new DocRun(raw.Length == 0 ? " " : raw, RunStyle.Code)], size, ContentWidth - 2 * pad, keepSpaces: true));
        _y -= 2;
        Need(Math.Min(lines.Count, 3) * lineHeight + 2 * pad);
        for (var i = 0; i < lines.Count; i++)
        {
            var top = i == 0 ? pad : 0;
            var bottom = i == lines.Count - 1 ? pad : 0;
            if (_y - (lineHeight + top + bottom) < Margin && !_pageEmpty) NewPage();
            var height = lineHeight + top + bottom;
            Fill(CodeFill, () => _page.DrawRectangle(new PdfPoint(Left, _y - height), ContentWidth, height, 0.1, true));
            DrawLine(lines[i], Left + pad, _y - top - size - 1, ContentWidth - 2 * pad, DocAlign.Left);
            _y -= height;
            _pageEmpty = false;
        }
        _y -= 10;
    }

    private void HorizontalRule()
    {
        Need(16);
        _y -= 6;
        Stroke(Rule, () => _page.DrawLine(new PdfPoint(Left, _y), new PdfPoint(Left + ContentWidth, _y), 0.75));
        _y -= 10;
    }

    private void Picture(DocPicture pic)
    {
        var (w, h) = PictureSize(pic);
        _y -= 4;
        // Shrink a little to stay on this page (with its heading) rather than leave a gap.
        var room = _y - Margin;
        if (h > room && room >= h * 0.6) (w, h) = (w * room / h, room);
        Need(h);
        var x = Left + (ContentWidth - w) / 2;
        var at = new PdfRectangle(x, _y - h, x + w, _y);
        try
        {
            if (pic.Png) _page.AddPng(pic.Data, at);
            else _page.AddJpeg(pic.Data, at);
            _y -= h + 10;
            _pageEmpty = false;
        }
        catch (Exception ex)
        {
            _notes.Add($"The picture \"{pic.Alt}\" couldn't go in the PDF ({ex.Message}).");
            Paragraph([new DocRun($"[Picture: {pic.Alt}]", RunStyle.Italic)], 11, color: Gray);
        }
    }

    // ------------------------------------------------------------------ tables

    private void Table(DocTable t)
    {
        var columns = Math.Max(1, t.Rows.Max(r => r.Count));
        var size = columns > 8 ? 8.0 : columns > 5 ? 9.0 : 10.0;
        const double padX = 5, padY = 3.5;
        var lineHeight = size * 1.3;
        var widths = ColumnWidths(t, columns, size, padX);

        List<Line>[] Cells(int r) => Enumerable.Range(0, columns).Select(c =>
            Wrap(c < t.Rows[r].Count ? t.Rows[r][c] : [], size, widths[c] - 2 * padX, r < t.HeaderRows ? RunStyle.Bold : RunStyle.None)).ToArray();
        var cells = Enumerable.Range(0, t.Rows.Count).Select(Cells).ToList();
        var heights = cells.Select(row => row.Max(c => c.Count) * lineHeight + 2 * padY).ToList();
        var headerHeight = heights.Take(t.HeaderRows).Sum();

        void DrawRow(int r)
        {
            var header = r < t.HeaderRows;
            var x = Left;
            for (var c = 0; c < columns; c++)
            {
                var (cx, cw, h) = (x, widths[c], heights[r]);
                if (header) Fill(HeaderFill, () => _page.DrawRectangle(new PdfPoint(cx, _y - h), cw, h, 0.1, true));
                Stroke(Rule, () => _page.DrawRectangle(new PdfPoint(cx, _y - h), cw, h, 0.5, false));
                var align = c < t.Columns.Count ? t.Columns[c] : DocAlign.Left;
                var baseline = _y - padY - size;
                foreach (var line in cells[r][c])
                {
                    DrawLine(line, cx + padX, baseline, cw - 2 * padX, align);
                    baseline -= lineHeight;
                }
                x += cw;
            }
            _y -= heights[r];
            _pageEmpty = false;
        }

        _y -= 4;
        Need(headerHeight + (t.Rows.Count > t.HeaderRows ? heights[t.HeaderRows] : 0));
        for (var r = 0; r < t.HeaderRows; r++) DrawRow(r);
        for (var r = t.HeaderRows; r < t.Rows.Count; r++)
        {
            if (_y - heights[r] < Margin && !_pageEmpty)
            {
                NewPage();
                // The header row again on each page.
                for (var h = 0; h < t.HeaderRows; h++) DrawRow(h);
            }
            DrawRow(r);
        }
        _y -= 10;
    }

    /// <summary>Full-width columns, as wide as their text needs where there's room.</summary>
    private double[] ColumnWidths(DocTable t, int columns, double size, double pad)
    {
        var natural = new double[columns];
        var least = new double[columns];
        for (var c = 0; c < columns; c++)
            foreach (var (row, r) in t.Rows.Select((row, r) => (row, r)))
            {
                if (c >= row.Count) continue;
                var face = r < t.HeaderRows ? _bold : _regular;
                var text = Sanitize(DocMarkdown.Text(row[c]), face);
                natural[c] = Math.Max(natural[c], Width(text, face, size) + 2 * pad);
                var longest = text.Split(' ', '\n').Select(w => Width(w, face, size)).DefaultIfEmpty(0).Max();
                least[c] = Math.Max(least[c], Math.Min(longest + 2 * pad, ContentWidth * 0.4));
            }
        for (var c = 0; c < columns; c++) { natural[c] = Math.Max(natural[c], 24); least[c] = Math.Max(least[c], 24); }
        var total = ContentWidth;
        if (natural.Sum() <= total) return natural.Select(n => n * total / natural.Sum()).ToArray();
        if (least.Sum() >= total) return least.Select(n => n * total / least.Sum()).ToArray();
        var spare = total - least.Sum();
        var want = natural.Zip(least, (n, l) => n - l).ToArray();
        return least.Select((l, c) => l + spare * want[c] / want.Sum()).ToArray();
    }

    // ------------------------------------------------------------------ pages

    private void NewPage()
    {
        _page = _doc.AddPage(_w, _h);
        _pages.Add(_page);
        _y = _h - Margin;
        _pageEmpty = true;
    }

    private void Need(double height)
    {
        if (_y - height < Margin && !_pageEmpty) NewPage();
    }

    /// <summary>The marking at the top and bottom of every page, and its page number.</summary>
    private void Decorate()
    {
        var total = _firstNumber - 1 + _pages.Count;
        for (var i = 0; i < _pages.Count; i++)
        {
            var page = _pages[i];
            if (_options.Marking is { Length: > 0 } marking)
            {
                var text = Sanitize(marking, _bold);
                var w = Width(text, _bold, 10);
                page.AddText(text, 10, new PdfPoint((_w - w) / 2, _h - 40), _bold.Real);
                page.AddText(text, 10, new PdfPoint((_w - w) / 2, 32), _bold.Real);
            }
            var number = _firstNumber == 1 ? $"Page {i + 1} of {total}" : $"Page {_firstNumber + i}";
            var nw = Width(number, _regular, 9);
            page.SetTextAndFillColor(Gray.Item1, Gray.Item2, Gray.Item3);
            page.AddText(number, 9, new PdfPoint(_w - Margin - nw, 32), _regular.Real);
            page.ResetColor();
        }
    }

    private List<BookmarkNode> OutlineNodes()
    {
        var i = 0;
        var top = _outline.Min(o => o.Level);
        List<BookmarkNode> Children(int level, int depth)
        {
            var nodes = new List<BookmarkNode>();
            while (i < _outline.Count && _outline[i].Level >= level)
            {
                var (title, entryLevel, page, y) = _outline[i++];
                var kids = Children(entryLevel + 1, depth + 1);
                nodes.Add(new DocumentBookmarkNode(title.Length > 0 ? title : "Section", depth,
                    new ExplicitDestination(page, ExplicitDestinationType.XyzCoordinates, new ExplicitDestinationCoordinates(Margin, y + 4)), kids));
            }
            return nodes;
        }
        return Children(top, 0);
    }

    // ------------------------------------------------------------------ text

    private Face FaceFor(RunStyle style, bool mono)
    {
        var bold = style.HasFlag(RunStyle.Bold);
        if (mono || style.HasFlag(RunStyle.Code)) return bold ? _monoBold : _mono;
        var italic = style.HasFlag(RunStyle.Italic);
        return bold && italic ? _boldItalic : bold ? _bold : italic ? _italic : _regular;
    }

    /// <summary>Breaks runs into lines no wider than <paramref name="width"/> points.</summary>
    private List<Line> Wrap(IReadOnlyList<DocRun> runs, double size, double width, RunStyle extra = RunStyle.None, (byte, byte, byte)? color = null, bool keepSpaces = false)
    {
        var lines = new List<Line>();
        var current = new List<Piece>();
        double x = 0;

        void Break()
        {
            // Spaces at the end of a line take no room.
            while (!keepSpaces && current.Count > 0 && current[^1].Text.TrimEnd() is var trimmed && trimmed.Length < current[^1].Text.Length)
            {
                var last = current[^1];
                x -= last.Width;
                current.RemoveAt(current.Count - 1);
                if (trimmed.Length > 0)
                {
                    var piece = last with { Text = trimmed, Width = Width(trimmed, last.Font, last.Size) };
                    current.Add(piece);
                    x += piece.Width;
                    break;
                }
            }
            lines.Add(new Line(current, x));
            current = [];
            x = 0;
        }

        void Add(string text, Face face, string? link, bool strike, (byte, byte, byte)? tint)
        {
            var w = Width(text, face, size);
            if (current.Count > 0 && current[^1] is var last && last.Font == face && last.Link == link && last.Strike == strike && last.Color == tint)
                current[^1] = last with { Text = last.Text + text, Width = last.Width + w };
            else current.Add(new Piece(text, face, size, w, link, strike, tint));
            x += w;
        }

        foreach (var run in runs)
        {
            var style = run.Style | extra;
            var face = FaceFor(style, false);
            var tint = run.Link is not null ? LinkBlue : color;
            var text = Sanitize(run.Text.Replace("\t", "    "), face);
            foreach (var token in Tokens(text))
            {
                if (token == "\n") { Break(); continue; }
                if (token[0] == ' ')
                {
                    if (x > 0 || keepSpaces) Add(token, face, run.Link, style.HasFlag(RunStyle.Strike), tint);
                    continue;
                }
                var w = Width(token, face, size);
                if (x + w > width && x > 0) Break();
                if (w > width)
                {
                    // A word longer than the line: split it where it must.
                    var chunk = new StringBuilder();
                    foreach (var ch in token)
                    {
                        if (chunk.Length > 0 && x + Width(chunk.ToString() + ch, face, size) > width)
                        {
                            Add(chunk.ToString(), face, run.Link, style.HasFlag(RunStyle.Strike), tint);
                            Break();
                            chunk.Clear();
                        }
                        chunk.Append(ch);
                    }
                    if (chunk.Length > 0) Add(chunk.ToString(), face, run.Link, style.HasFlag(RunStyle.Strike), tint);
                    continue;
                }
                Add(token, face, run.Link, style.HasFlag(RunStyle.Strike), tint);
            }
        }
        if (current.Count > 0 || lines.Count == 0) Break();
        return lines;
    }

    private static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        var spaces = false;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                if (sb.Length > 0) yield return sb.ToString();
                sb.Clear();
                yield return "\n";
                continue;
            }
            var space = ch == ' ';
            if (sb.Length > 0 && space != spaces)
            {
                yield return sb.ToString();
                sb.Clear();
            }
            spaces = space;
            sb.Append(ch);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    private void DrawLine(Line line, double x, double baseline, double width, DocAlign align)
    {
        x += align switch { DocAlign.Right => width - line.Width, DocAlign.Center => (width - line.Width) / 2, _ => 0 };
        foreach (var p in line.Pieces)
        {
            if (p.Color is { } c) _page.SetTextAndFillColor(c.Item1, c.Item2, c.Item3);
            _page.AddText(p.Text, p.Size, new PdfPoint(x, baseline), p.Font.Real);
            if (p.Color is not null) _page.ResetColor();
            var (px, pw) = (x, p.Width);
            if (p.Link is { } url && pw > 0)
            {
                Stroke(LinkBlue, () => _page.DrawLine(new PdfPoint(px, baseline - 1.5), new PdfPoint(px + pw, baseline - 1.5), 0.5));
                _page.AddLink(url, new PdfRectangle(px, baseline - 3, px + pw, baseline + p.Size * 0.85));
            }
            if (p.Strike && pw > 0)
                Stroke(p.Color ?? ((byte)0, (byte)0, (byte)0), () => _page.DrawLine(new PdfPoint(px, baseline + p.Size * 0.3), new PdfPoint(px + pw, baseline + p.Size * 0.3), 0.6));
            x += p.Width;
        }
    }

    private void Fill((byte, byte, byte) color, Action draw)
    {
        _page.SetTextAndFillColor(color.Item1, color.Item2, color.Item3);
        _page.SetStrokeColor(color.Item1, color.Item2, color.Item3);
        draw();
        _page.ResetColor();
    }

    private void Stroke((byte, byte, byte) color, Action draw)
    {
        _page.SetStrokeColor(color.Item1, color.Item2, color.Item3);
        draw();
        _page.ResetColor();
    }

    private double Width(string text, Face face, double size)
    {
        double w = 0;
        foreach (var ch in text) w += CharWidth(face, ch) ?? 0.5;
        return w * size;
    }

    /// <summary>How wide a character is at size 1, or null when the font can't draw it.</summary>
    private double? CharWidth(Face face, char ch)
    {
        if (_widths.TryGetValue((face.Kind, ch), out var known)) return known;
        double? width;
        try
        {
            var letters = _probe.AddText(ch.ToString(), 1, new PdfPoint(0, 0), face.Probe);
            width = letters.Count > 0 ? Math.Max(0, letters[0].EndBaseLine.X - letters[0].StartBaseLine.X) : null;
        }
        catch
        {
            width = null;
        }
        return _widths[(face.Kind, ch)] = width;
    }

    /// <summary>
    /// The built-in PDF fonts know Western European letters and common punctuation; other characters become their
    /// nearest plain-text stand-in (→ is "->", ≥ is ">="), lose their accents, or become "?". Emoji are left out.
    /// </summary>
    private string Sanitize(string text, Face face)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '\n') { sb.Append(ch); continue; }
            if (char.IsHighSurrogate(ch)) { i++; continue; }
            if (char.IsLowSurrogate(ch) || ch is '\u200B' or '\u200C' or '\u200D' or '\uFE0F' or '\uFE0E' or '\u00AD' || char.IsControl(ch)) continue;
            if (CharWidth(face, ch) is not null) { sb.Append(ch); continue; }
            if (Fallbacks.TryGetValue(ch, out var stand))
            {
                foreach (var s in stand) sb.Append(CharWidth(face, s) is not null ? s : '?');
                continue;
            }
            var plain = ch.ToString().Normalize(NormalizationForm.FormD).FirstOrDefault(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
            sb.Append(plain != default && plain != ch && CharWidth(face, plain) is not null ? plain : '?');
        }
        return sb.ToString();
    }

    private static readonly Dictionary<char, string> Fallbacks = new()
    {
        ['\u2192'] = "->", ['\u2190'] = "<-", ['\u2194'] = "<->", ['\u21D2'] = "=>", ['\u2265'] = ">=", ['\u2264'] = "<=", ['\u2260'] = "!=",
        ['\u2212'] = "-", ['\u2013'] = "-", ['\u2014'] = "--", ['\u2018'] = "'", ['\u2019'] = "'", ['\u201C'] = "\"", ['\u201D'] = "\"",
        ['\u2026'] = "...", ['\u2022'] = "*", ['\u25E6'] = "o", ['\u25AA'] = "-", ['\u2610'] = "[ ]", ['\u2611'] = "[x]", ['\u2612'] = "[x]",
        ['\u2713'] = "v", ['\u2714'] = "v", ['\u2717'] = "x", ['\u2718'] = "x", ['\u00A0'] = " ", ['\u2009'] = " ", ['\u202F'] = " ",
        ['\u2007'] = " ", ['\u2002'] = " ", ['\u2003'] = " ", ['\u2010'] = "-", ['\u2011'] = "-", ['\u00D7'] = "x", ['\u2248'] = "~",
        ['\u00B1'] = "+/-", ['\u2122'] = "(TM)", ['\u00AE'] = "(R)", ['\u00A9'] = "(C)", ['\u2032'] = "'", ['\u2033'] = "\"",
    };

    private static string Letters(int n)
    {
        var s = "";
        for (n = Math.Max(1, n); n > 0; n = (n - 1) / 26) s = (char)('a' + (n - 1) % 26) + s;
        return s;
    }

    private static string Roman(int n)
    {
        if (n is < 1 or > 3999) return n.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        foreach (var (value, numeral) in new[] { (1000, "m"), (900, "cm"), (500, "d"), (400, "cd"), (100, "c"), (90, "xc"), (50, "l"), (40, "xl"), (10, "x"), (9, "ix"), (5, "v"), (4, "iv"), (1, "i") })
            while (n >= value) { sb.Append(numeral); n -= value; }
        return sb.ToString();
    }
}
