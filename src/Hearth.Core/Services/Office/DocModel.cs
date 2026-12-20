using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Hearth.Core.Services.Office;

[Flags]
public enum RunStyle { None = 0, Bold = 1, Italic = 2, Code = 4, Strike = 8 }

/// <summary>A stretch of text with one look (and maybe a web link).</summary>
public sealed record DocRun(string Text, RunStyle Style = RunStyle.None, string? Link = null);

public enum DocAlign { Left, Center, Right }

/// <summary>One block of a document: what Word, PowerPoint and PDF files are made from.</summary>
public abstract record DocBlock;
public sealed record DocHeading(int Level, IReadOnlyList<DocRun> Runs) : DocBlock;
public sealed record DocParagraph(IReadOnlyList<DocRun> Runs, bool Quote = false) : DocBlock;
/// <summary>A list item. <paramref name="ListId"/> tells lists apart (each numbered list counts from its own start);
/// <paramref name="Continued"/> is a later paragraph of the same item (no bullet of its own).</summary>
public sealed record DocListItem(IReadOnlyList<DocRun> Runs, int Level, bool Ordered, int Number, int ListId, bool? Checked = null,
    bool Continued = false) : DocBlock;
public sealed record DocTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<DocRun>>> Rows, int HeaderRows, IReadOnlyList<DocAlign> Columns) : DocBlock;
public sealed record DocPicture(string Alt, byte[] Data, bool Png, int Width, int Height) : DocBlock;
public sealed record DocCode(string Text) : DocBlock;
public sealed record DocRule : DocBlock;
public sealed record DocPageBreak : DocBlock;

/// <summary>What every file kind needs besides its content.</summary>
public sealed record DocOptions(string? Title = null, string? Marking = null);

/// <summary>
/// Reads Markdown (what models write best) into <see cref="DocBlock"/>s: headings, paragraphs with bold, italic, code
/// and links, nested and numbered lists, task lists, tables, block quotes, code, pictures from the workspace, rules
/// and page breaks ("\pagebreak" on a line of its own).
/// </summary>
public static partial class DocMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseGridTables().UseTaskLists().UseEmphasisExtras().Build();

    /// <param name="loadImage">Gets a picture's bytes by the path written in the Markdown (null: not found).</param>
    /// <param name="notes">Gets things worth telling the bot, such as pictures that couldn't be added.</param>
    public static List<DocBlock> Parse(string? markdown, Func<string, byte[]?>? loadImage = null, List<string>? notes = null)
    {
        var doc = Markdig.Markdown.Parse(Clean(markdown ?? ""), Pipeline);
        var state = new State(loadImage, notes ?? []);
        var blocks = new List<DocBlock>();
        foreach (var b in doc) Block(b, blocks, state, quote: false, listLevel: -1);
        return blocks;
    }

    /// <summary>Plain text of some runs.</summary>
    public static string Text(IEnumerable<DocRun> runs) => string.Concat(runs.Select(r => r.Text));

    /// <summary>Removes characters XML (and so Office files) can't hold.</summary>
    public static string Clean(string text)
    {
        if (text.All(XmlOk)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text) if (XmlOk(ch)) sb.Append(ch);
        return sb.ToString();
    }

    private static bool XmlOk(char ch) => ch is '\t' or '\n' or '\r' || (ch >= 0x20 && ch != 0xFFFE && ch != 0xFFFF);

    private sealed class State(Func<string, byte[]?>? loadImage, List<string> notes)
    {
        public Func<string, byte[]?>? LoadImage { get; } = loadImage;
        public List<string> Notes { get; } = notes;
        public int Lists;
    }

    private static void Block(Block block, List<DocBlock> blocks, State state, bool quote, int listLevel)
    {
        switch (block)
        {
            case HeadingBlock h:
                blocks.Add(new DocHeading(Math.Clamp(h.Level, 1, 6), Runs(h.Inline)));
                break;
            case ParagraphBlock p:
                Paragraph(p, blocks, state, quote);
                break;
            case ListBlock list:
                List(list, blocks, state, listLevel + 1, quote);
                break;
            case QuoteBlock q:
                foreach (var child in q) Block(child, blocks, state, quote: true, listLevel);
                break;
            case FencedCodeBlock or CodeBlock:
                var code = (LeafBlock)block;
                blocks.Add(new DocCode(string.Join("\n", code.Lines.Lines.Take(code.Lines.Count).Select(l => l.Slice.ToString())).TrimEnd()));
                break;
            case ThematicBreakBlock:
                blocks.Add(new DocRule());
                break;
            case Table t:
                Table(t, blocks);
                break;
            case HtmlBlock html:
                var raw = string.Join("\n", html.Lines.Lines.Take(html.Lines.Count).Select(l => l.Slice.ToString()));
                if (PageBreakHtml().IsMatch(raw)) blocks.Add(new DocPageBreak());
                else if (Tags().Replace(raw, "").Trim() is { Length: > 0 } text) blocks.Add(new DocParagraph([new DocRun(System.Net.WebUtility.HtmlDecode(text))], quote));
                break;
            case ContainerBlock container:
                foreach (var child in container) Block(child, blocks, state, quote, listLevel);
                break;
        }
    }

    private static void Paragraph(ParagraphBlock p, List<DocBlock> blocks, State state, bool quote)
    {
        var runs = Runs(p.Inline);
        var text = Text(runs).Trim();
        if (PageBreakText().IsMatch(text)) { blocks.Add(new DocPageBreak()); return; }
        if (text.Length > 0) blocks.Add(new DocParagraph(runs, quote));
        // Pictures in the paragraph follow its text.
        foreach (var image in p.Inline?.Descendants<LinkInline>().Where(l => l.IsImage) ?? [])
            if (Picture(image, state) is { } picture) blocks.Add(picture);
    }

    private static DocPicture? Picture(LinkInline image, State state)
    {
        var alt = Text(Runs(image)).Trim();
        var url = image.Url ?? "";
        if (url.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
        {
            state.Notes.Add($"The picture {url} wasn't added: save it to the workspace first (pictures from the web aren't fetched).");
            return null;
        }
        byte[]? data = null;
        try { data = state.LoadImage?.Invoke(Uri.UnescapeDataString(url)); } catch { /* reported below */ }
        if (data is null) { state.Notes.Add($"The picture {url} wasn't found in the workspace."); return null; }
        if (ImageSize(data) is not { } size) { state.Notes.Add($"{url} isn't a PNG or JPEG picture, so it wasn't added."); return null; }
        return new DocPicture(alt.Length > 0 ? alt : Path.GetFileNameWithoutExtension(url), data, size.png, size.width, size.height);
    }

    private static void List(ListBlock list, List<DocBlock> blocks, State state, int level, bool quote)
    {
        var id = ++state.Lists;
        var number = list.IsOrdered && int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var first = true;
            foreach (var child in item)
            {
                if (child is ParagraphBlock p)
                {
                    var check = p.Inline?.FirstChild is TaskList task ? task.Checked : (bool?)null;
                    var runs = Runs(p.Inline);
                    if (first || runs.Count > 0) blocks.Add(new DocListItem(runs, Math.Min(level, 8), list.IsOrdered, number, id, check, Continued: !first));
                    foreach (var image in p.Inline?.Descendants<LinkInline>().Where(l => l.IsImage) ?? [])
                        if (Picture(image, state) is { } picture) blocks.Add(picture);
                    first = false;
                }
                else if (child is ListBlock nested) List(nested, blocks, state, level + 1, quote);
                else Block(child, blocks, state, quote, level);
            }
            if (first) blocks.Add(new DocListItem([], Math.Min(level, 8), list.IsOrdered, number, id));
            number++;
        }
    }

    private static void Table(Table t, List<DocBlock> blocks)
    {
        var rows = new List<IReadOnlyList<IReadOnlyList<DocRun>>>();
        var header = 0;
        foreach (var row in t.OfType<TableRow>())
        {
            var cells = row.OfType<TableCell>().Select(cell =>
            {
                var runs = new List<DocRun>();
                foreach (var para in cell.OfType<ParagraphBlock>())
                {
                    if (runs.Count > 0) runs.Add(new DocRun(" "));
                    runs.AddRange(Runs(para.Inline));
                }
                return (IReadOnlyList<DocRun>)Merge(runs);
            }).ToList();
            if (row.IsHeader && rows.Count == header) header++;
            rows.Add(cells);
        }
        if (rows.Count == 0) return;
        var width = rows.Max(r => r.Count);
        var align = Enumerable.Range(0, width).Select(i => i < t.ColumnDefinitions.Count
            ? t.ColumnDefinitions[i].Alignment switch { TableColumnAlign.Center => DocAlign.Center, TableColumnAlign.Right => DocAlign.Right, _ => DocAlign.Left }
            : DocAlign.Left).ToList();
        blocks.Add(new DocTable(rows, header, align));
    }

    private static IReadOnlyList<DocRun> Runs(ContainerInline? container)
    {
        var runs = new List<DocRun>();
        if (container is not null) Inlines(container, runs, RunStyle.None, null);
        // Soft line breaks at the ends are just layout.
        return Merge(runs);
    }

    private static void Inlines(ContainerInline container, List<DocRun> runs, RunStyle style, string? link)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline lit:
                    runs.Add(new DocRun(lit.Content.ToString(), style, link));
                    break;
                case EmphasisInline e:
                    var add = e.DelimiterChar == '~' ? RunStyle.Strike
                        : e.DelimiterCount >= 3 ? RunStyle.Bold | RunStyle.Italic
                        : e.DelimiterCount == 2 ? RunStyle.Bold : RunStyle.Italic;
                    Inlines(e, runs, style | add, link);
                    break;
                case CodeInline c:
                    runs.Add(new DocRun(c.Content, style | RunStyle.Code, link));
                    break;
                case LinkInline { IsImage: true }:
                    break; // pictures are blocks of their own
                case LinkInline l:
                    Inlines(l, runs, style, SafeLink(l.Url) ?? link);
                    break;
                case AutolinkInline a:
                    runs.Add(new DocRun(a.Url, style, SafeLink(a.IsEmail ? "mailto:" + a.Url : a.Url)));
                    break;
                case LineBreakInline br:
                    runs.Add(new DocRun(br.IsHard ? "\n" : " ", style, link));
                    break;
                case HtmlEntityInline entity:
                    runs.Add(new DocRun(entity.Transcoded.ToString(), style, link));
                    break;
                case HtmlInline html:
                    if (BreakTag().IsMatch(html.Tag)) runs.Add(new DocRun("\n", style, link));
                    break;
                case TaskList:
                    break;
                case ContainerInline other:
                    Inlines(other, runs, style, link);
                    break;
            }
        }
    }

    private static string? SafeLink(string? url) =>
        url is not null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) && Uri.TryCreate(url, UriKind.Absolute, out _) ? url : null;

    /// <summary>Joins neighboring runs that look alike.</summary>
    private static List<DocRun> Merge(List<DocRun> runs)
    {
        var merged = new List<DocRun>();
        foreach (var r in runs)
        {
            if (r.Text.Length == 0) continue;
            if (merged.Count > 0 && merged[^1].Style == r.Style && merged[^1].Link == r.Link) merged[^1] = merged[^1] with { Text = merged[^1].Text + r.Text };
            else merged.Add(r);
        }
        return merged;
    }

    /// <summary>A PNG or JPEG picture's size in pixels, or null for anything else.</summary>
    public static (int width, int height, bool png)? ImageSize(byte[] data)
    {
        if (data.Length > 24 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G')
        {
            int Be(int at) => (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
            var (w, h) = (Be(16), Be(20));
            return w > 0 && h > 0 ? (w, h, true) : null;
        }
        if (data.Length > 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            var i = 2;
            while (i + 9 < data.Length)
            {
                if (data[i] != 0xFF) { i++; continue; }
                var marker = data[i + 1];
                if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) { i += 2; continue; }
                var length = (data[i + 2] << 8) | data[i + 3];
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    var h = (data[i + 5] << 8) | data[i + 6];
                    var w = (data[i + 7] << 8) | data[i + 8];
                    return w > 0 && h > 0 ? (w, h, false) : null;
                }
                i += 2 + length;
            }
        }
        return null;
    }

    [GeneratedRegex(@"^(\\pagebreak|\\newpage|\[page ?break\])$", RegexOptions.IgnoreCase)] private static partial Regex PageBreakText();
    [GeneratedRegex(@"page-?break|newpage", RegexOptions.IgnoreCase)] private static partial Regex PageBreakHtml();
    [GeneratedRegex(@"<[^>]*>")] private static partial Regex Tags();
    [GeneratedRegex(@"^<br\s*/?>$", RegexOptions.IgnoreCase)] private static partial Regex BreakTag();
}
