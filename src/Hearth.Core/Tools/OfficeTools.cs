using System.Text;
using System.Text.Json.Nodes;
using DocumentFormat.OpenXml.Packaging;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Hearth.Core.Services.Office;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Hearth.Core.Tools;

/// <summary>Making, converting and describing Word, Excel, PowerPoint and PDF files in the bots' workspace.</summary>
public static class OfficeFiles
{
    public static readonly string[] Extensions = [".docx", ".xlsx", ".pptx", ".pdf"];

    /// <summary>Old files are kept for undo up to this size.</summary>
    public const int UndoLimit = 3_000_000;
    private const int MaxContent = 2_000_000, MaxPicture = 20 * 1024 * 1024, MaxSource = 30 * 1024 * 1024;

    public static bool Handles(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => WordWriter.Mime,
        ".xlsx" => ExcelWriter.Mime,
        ".pptx" => SlidesWriter.Mime,
        ".pdf" => PdfWriter.Mime,
        _ => "application/octet-stream",
    };

    public static string KindName(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".docx" => "Word document",
        ".xlsx" => "Excel workbook",
        ".pptx" => "PowerPoint deck",
        ".pdf" => "PDF",
        _ => "file",
    };

    /// <summary>Makes a file of the path's kind from Markdown (or CSV, for a workbook).</summary>
    public static byte[] Make(string path, string content, DocOptions options, Func<string, byte[]?> pictures, List<string> notes)
    {
        if (content.Length > MaxContent) throw new ArgumentException("That's more than 2 million characters; split it into several files.");
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".xlsx") return ExcelWriter.Create(ExcelWriter.FromMarkdown(content, notes, options.Title), options);
        var blocks = DocMarkdown.Parse(content, pictures, notes);
        return ext switch
        {
            ".docx" => WordWriter.Create(blocks, options),
            ".pptx" => SlidesWriter.Create(blocks, options),
            ".pdf" => PdfWriter.Create(blocks, options, notes),
            _ => throw new ArgumentException("The path must end in .docx, .xlsx, .pptx or .pdf."),
        };
    }

    /// <summary>
    /// Pictures named in the Markdown, found next to the file being made or from the top of the workspace. Nothing
    /// outside the workspace is read.
    /// </summary>
    public static Func<string, byte[]?> Pictures(string root, string filePath) => name =>
    {
        var folder = Workspace.Relative(root, Path.GetDirectoryName(filePath) ?? root);
        foreach (var candidate in new[] { Path.Combine(folder, name), name })
        {
            try
            {
                var full = Workspace.Resolve(root, candidate);
                if (File.Exists(full) && new FileInfo(full).Length <= MaxPicture) return File.ReadAllBytes(full);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException) { }
        }
        return null;
    };

    /// <summary>A workspace file's content as Markdown, to make another kind of file from it.</summary>
    public static string ToMarkdown(string full, List<string> notes)
    {
        if (!File.Exists(full)) throw new FileNotFoundException("There's no such file in the workspace.");
        if (new FileInfo(full).Length > MaxSource) throw new ArgumentException("That file is larger than 30 MB.");
        var ext = Path.GetExtension(full).ToLowerInvariant();
        var bytes = File.ReadAllBytes(full);
        switch (ext)
        {
            case ".docx" or ".xlsx" or ".pptx":
                if (ext != ".xlsx") notes.Add("Pictures in the original weren't carried over.");
                return OfficePreview.ToMarkdown(ext, bytes) ?? throw new InvalidDataException("That file couldn't be read.");
            case ".pdf":
            {
                notes.Add("Text came from the PDF page by page; its layout and pictures weren't carried over.");
                using var pdf = UglyToad.PdfPig.PdfDocument.Open(bytes);
                var sb = new StringBuilder();
                foreach (var page in pdf.GetPages())
                {
                    if (page.Number > 1) sb.AppendLine().AppendLine("\\pagebreak").AppendLine();
                    foreach (var line in ContentOrderTextExtractor.GetText(page).Replace("\r", "").Split('\n'))
                        sb.AppendLine(line.Trim().Length == 0 ? "" : Escape(line.Trim()) + "  ");
                }
                return sb.ToString();
            }
            case ".csv" or ".tsv":
            {
                var rows = ExcelWriter.Csv(Encoding.UTF8.GetString(bytes));
                if (rows.Count == 0) return "";
                var width = rows.Max(r => r.Count);
                var sb = new StringBuilder();
                string Row(List<string> r) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < r.Count ? r[i].Replace("|", "\\|") : "")) + " |";
                sb.AppendLine(Row(rows[0])).AppendLine("|" + string.Concat(Enumerable.Repeat(" --- |", width)));
                foreach (var r in rows.Skip(1)) sb.AppendLine(Row(r));
                return sb.ToString();
            }
            case ".html" or ".htm":
                return TextExtractor.FromHtml(Encoding.UTF8.GetString(bytes)).text;
            default:
                if (!TextExtractor.IsSupported(full)) throw new ArgumentException("Only Word, Excel, PowerPoint, PDF, Markdown, text, CSV and HTML files can be converted.");
                return Encoding.UTF8.GetString(bytes);
        }
    }

    private static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '#' or '|' or '~') sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>What's in a file, in a few words: "a PowerPoint deck with 7 slides (61 KB)".</summary>
    public static string Describe(string path, byte[] file)
    {
        var size = file.Length >= 1_048_576 ? $"{file.Length / 1_048_576.0:0.#} MB" : $"{Math.Max(1, file.Length / 1024)} KB";
        try
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".pptx":
                    var slides = SlidesWriter.Count(file);
                    return $"a PowerPoint deck with {slides} slide{(slides == 1 ? "" : "s")} ({size})";
                case ".pdf":
                    var pages = PdfWriter.Count(file);
                    return $"a PDF with {pages} page{(pages == 1 ? "" : "s")} ({size})";
                case ".xlsx":
                {
                    using var ms = new MemoryStream(file);
                    using var doc = SpreadsheetDocument.Open(ms, false);
                    var names = doc.WorkbookPart?.Workbook?.Sheets?.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Select(s => s.Name?.Value).OfType<string>().ToList() ?? [];
                    return $"an Excel workbook with {names.Count} sheet{(names.Count == 1 ? "" : "s")}: {string.Join(", ", names.Take(12))} ({size})";
                }
                case ".docx":
                {
                    using var ms = new MemoryStream(file);
                    using var doc = WordprocessingDocument.Open(ms, false);
                    var body = doc.MainDocumentPart?.Document?.Body;
                    var tables = body?.Elements<DocumentFormat.OpenXml.Wordprocessing.Table>().Count() ?? 0;
                    var pictures = body?.Descendants<DocumentFormat.OpenXml.Wordprocessing.Drawing>().Count() ?? 0;
                    var words = body?.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
                        .Sum(p => p.InnerText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length) ?? 0;
                    var extras = new List<string> { $"about {words:N0} words" };
                    if (tables > 0) extras.Add($"{tables} table{(tables == 1 ? "" : "s")}");
                    if (pictures > 0) extras.Add($"{pictures} picture{(pictures == 1 ? "" : "s")}");
                    return $"a Word document with {string.Join(", ", extras)} ({size})";
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
        return $"a {KindName(path)} ({size})";
    }

    /// <summary>Writes the file and offers undo (the earlier file comes back, or the new one goes).</summary>
    public static async Task SaveAsync(string root, string full, byte[] bytes, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var existed = File.Exists(full);
        var previous = existed && new FileInfo(full).Length <= UndoLimit ? await File.ReadAllBytesAsync(full, ct) : null;
        await File.WriteAllBytesAsync(full, bytes, ct);
        if (existed && previous is null) return;
        var rel = Workspace.Relative(root, full);
        UndoScope.Offer(new UndoStep("file", existed ? $"Put back the earlier {rel}" : $"Delete {rel}", new JsonObject
        {
            ["path"] = full, ["previousBase64"] = previous is null ? null : Convert.ToBase64String(previous), ["after"] = UndoLog.Hash(bytes),
        }));
    }

    public static string Marking(AppSettings settings) => settings.Marking.Effective()?.Text ?? "";

    /// <summary>
    /// Keeps a copy of a file someone attached in the workspace's attachments folder, so a bot can change it or make
    /// another file from it. The same file attached twice is kept once. Returns its workspace path.
    /// </summary>
    public static async Task<string> SaveAttachmentAsync(string root, string name, byte[] bytes, CancellationToken ct = default)
    {
        var safe = string.Concat(Path.GetFileName(name).Split(Path.GetInvalidFileNameChars())).Trim();
        var ext = Path.GetExtension(safe);
        var stem = Path.GetFileNameWithoutExtension(safe);
        if (stem.Length == 0) stem = "attachment";
        if (stem.Length > 80) stem = stem[..80];
        var dir = Workspace.Resolve(root, "attachments");
        Directory.CreateDirectory(dir);
        for (var i = 1; i <= 200; i++)
        {
            var candidate = Path.Combine(dir, i == 1 ? stem + ext : $"{stem} ({i}){ext}");
            if (File.Exists(candidate))
            {
                if (new FileInfo(candidate).Length == bytes.Length && (await File.ReadAllBytesAsync(candidate, ct)).AsSpan().SequenceEqual(bytes))
                    return Workspace.Relative(root, candidate);
                continue;
            }
            await File.WriteAllBytesAsync(candidate, bytes, ct);
            return Workspace.Relative(root, candidate);
        }
        throw new IOException("There are too many attachments with that name.");
    }

    /// <summary>What a bot is told about an attached file that has a copy in the workspace.</summary>
    public static string AttachmentNote(string name, string saved) =>
        $"[A copy of {name} is in the workspace at {saved}: change it with edit_document, or make another kind of file from it with make_document (from: {saved}).]";

    public static string Footer(string rel, string marking, List<string> notes)
    {
        var sb = new StringBuilder($" It's in Library → Files ({rel}), where it can be previewed and downloaded.");
        if (marking.Length > 0) sb.Append($" Marked \"{marking}\" at the top and bottom of each page.");
        foreach (var note in notes.Distinct().Take(8)) sb.Append("\nNote: ").Append(note);
        return sb.ToString();
    }
}

/// <summary>Makes a Word, Excel, PowerPoint or PDF file in the workspace from Markdown, or converts a workspace file.</summary>
public sealed class MakeDocumentTool(IBotComputer computer) : ITool
{
    public string Name => "make_document";
    public string DisplayName => "Make document";
    public string Icon => "📄";
    public string Description =>
        "Create a real Word (.docx), Excel (.xlsx), PowerPoint (.pptx) or PDF file in the workspace, on this computer (no " +
        "Microsoft 365 needed). The path's extension picks the kind. Write the content in Markdown: # headings, paragraphs, " +
        "**bold**, *italic*, [links](https://…), - bullets, 1. numbered lists, - [ ] checklists, > quotes, ``` code, tables, " +
        "pictures saved in the workspace as ![alt](charts/q3.png) (PNG or JPEG), and \\pagebreak on its own line. " +
        "PowerPoint: each ## heading (or a --- line) starts a slide and is its title; a first slide with only a title and a " +
        "short line becomes the title slide; lines after \"Notes:\" become that slide's speaker notes; long text and tables " +
        "continue on extra slides. Excel: each Markdown table becomes a sheet named by the heading above it (or give CSV); " +
        "numbers, $amounts, percents, dates (2026-01-31) and TRUE/FALSE become real values, text starting with = is a formula " +
        "(=SUM(B2:B9)), and codes with leading zeros stay as typed; a row starting \"Total\" is bold. The marking banner (such " +
        "as CUI), if set, goes on every page. To convert a workspace file instead (report.docx → report.pdf, data.csv → " +
        "data.xlsx, slides.pptx → handout.docx), give from and leave content empty.";
    public JsonObject Parameters => Schema.Object(
        ("path", "string", "Where to save it in the workspace, ending in .docx, .xlsx, .pptx or .pdf, e.g. reports/q3-review.pptx", true),
        ("content", "string", "The content in Markdown (or CSV for a workbook)", false),
        ("title", "string", "Document title (file properties, and a title at the top if the content has none)", false),
        ("from", "string", "A workspace file to convert instead of content: .docx, .xlsx, .pptx, .pdf, .md, .txt, .csv or .html", false));
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var root = computer.WorkspaceDirectory;
        var rel = args.Str("path");
        if (string.IsNullOrWhiteSpace(rel)) return ToolResult.Error("path is required, e.g. reports/q3-review.docx");
        if (!OfficeFiles.Handles(rel)) return ToolResult.Error("path must end in .docx, .xlsx, .pptx or .pdf.");
        try
        {
            var full = Workspace.Resolve(root, rel);
            var notes = new List<string>();
            var content = args.Str("content");
            var title = args.Str("title")?.Trim();
            if (args.Str("from") is { Length: > 0 } from)
            {
                var source = Workspace.Resolve(root, from);
                if (string.Equals(source, full, StringComparison.OrdinalIgnoreCase)) return ToolResult.Error("from and path are the same file; use edit_document to change a file.");
                content = await Task.Run(() => OfficeFiles.ToMarkdown(source, notes), ct);
                if (string.IsNullOrWhiteSpace(title) && Path.GetExtension(source).ToLowerInvariant() is ".pdf" or ".csv" or ".tsv" or ".xlsx")
                    title = Path.GetFileNameWithoutExtension(source);
            }
            if (string.IsNullOrWhiteSpace(content)) return ToolResult.Error("content is required (Markdown, or CSV for a workbook), or from: a workspace file to convert.");
            var marking = OfficeFiles.Marking(ctx.Settings);
            var options = new DocOptions(string.IsNullOrWhiteSpace(title) ? null : title, marking.Length > 0 ? marking : null);
            var bytes = await Task.Run(() => OfficeFiles.Make(full, content, options, OfficeFiles.Pictures(root, full), notes), ct);
            await OfficeFiles.SaveAsync(root, full, bytes, ct);
            var where = Workspace.Relative(root, full);
            return new ToolResult($"Made {where}: {OfficeFiles.Describe(full, bytes)}." + OfficeFiles.Footer(where, marking, notes));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
            or FormatException or System.Xml.XmlException or OpenXmlPackageException or NotSupportedException)
        {
            return ToolResult.Error(ex.Message);
        }
    }
}

/// <summary>Changes a Word, Excel, PowerPoint or PDF file in the workspace, keeping its look.</summary>
public sealed class EditDocumentTool(IBotComputer computer) : ITool
{
    public string Name => "edit_document";
    public string DisplayName => "Edit document";
    public string Icon => "📝";
    public string Description =>
        "Change a Word, Excel, PowerPoint or PDF file in the workspace (one a bot made, or one the user attached), keeping its " +
        "formatting. Read it first with read_file. Actions: " +
        "replace — find → replace_with everywhere (Word incl. headers and footers, Excel text cells, PowerPoint slides and notes); " +
        "append — add content to the end (Markdown: Word paragraphs, lists and tables in the file's own styles; PowerPoint slides " +
        "in the deck's own layouts, a slide per ## heading; PDF pages; Excel: rows as CSV or a Markdown table under the last row of sheet); " +
        "set_cells — Excel: write rows (CSV or a Markdown table) starting at cell, e.g. B2; " +
        "add_sheet — Excel: a new sheet named sheet from a Markdown table or CSV (first row is the header); " +
        "delete_slide — PowerPoint: remove slide number slide. Undo puts the earlier file back.";
    public JsonObject Parameters => Schema.Object(
        ("path", "string", "The file in the workspace (.docx, .xlsx, .pptx or .pdf)", true),
        ("action", "string", "replace, append, set_cells, add_sheet or delete_slide", true),
        ("find", "string", "replace: the exact text to find", false),
        ("replace_with", "string", "replace: the new text (empty removes it)", false),
        ("content", "string", "append, set_cells, add_sheet: Markdown, or CSV / a Markdown table for Excel", false),
        ("sheet", "string", "Excel: the sheet (default: the first); add_sheet: the new sheet's name", false),
        ("cell", "string", "set_cells: the top-left cell, e.g. B2", false),
        ("slide", "integer", "delete_slide: the slide number, counting from 1", false));
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var root = computer.WorkspaceDirectory;
        var rel = args.Str("path");
        if (string.IsNullOrWhiteSpace(rel)) return ToolResult.Error("path is required.");
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        if (!OfficeFiles.Handles(rel)) return ToolResult.Error("edit_document works on .docx, .xlsx, .pptx and .pdf files; use write_file for text files.");
        var action = (args.Str("action") ?? "").Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
        try
        {
            var full = Workspace.Resolve(root, rel);
            if (!File.Exists(full)) return ToolResult.Error($"There's no {rel} in the workspace. Use make_document to create it.");
            if (new FileInfo(full).Length > 50 * 1024 * 1024) return ToolResult.Error("That file is larger than 50 MB.");
            var file = await File.ReadAllBytesAsync(full, ct);
            var marking = OfficeFiles.Marking(ctx.Settings);
            var notes = new List<string>();
            var content = args.Str("content") ?? "";
            var sheet = args.Str("sheet")?.Trim();
            var where = Workspace.Relative(root, full);

            List<DocBlock> Blocks()
            {
                if (string.IsNullOrWhiteSpace(content)) throw new ArgumentException("content is required for append.");
                return DocMarkdown.Parse(content, OfficeFiles.Pictures(root, full), notes);
            }
            List<List<string>> Rows()
            {
                var rows = ExcelWriter.Rows(content);
                return rows.Count > 0 ? rows : throw new ArgumentException("content is required: rows as CSV or a Markdown table.");
            }

            (byte[] bytes, string done) result = (action, ext) switch
            {
                ("replace", ".pdf") => throw new ArgumentException("Text in a PDF can't be replaced. Convert it with make_document (from: this file, path: a .docx), edit that, then make the PDF again."),
                ("replace", _) => Replace(file, ext, args.Str("find") ?? "", args.Str("replace_with") ?? ""),
                ("append", ".docx") => (WordWriter.Append(file, Blocks()), "added the content at the end"),
                ("append", ".pptx") => SlidesWriter.Append(file, Blocks(), marking.Length > 0 ? marking : null) is var (p, n)
                    ? (p, $"added {n} slide{(n == 1 ? "" : "s")} at the end") : default,
                ("append", ".pdf") => PdfWriter.Append(file, Blocks(), new DocOptions(null, marking.Length > 0 ? marking : null), notes) is var (d, pages)
                    ? (d, $"added {pages} page{(pages == 1 ? "" : "s")} at the end") : default,
                ("append", ".xlsx") => ExcelWriter.AppendRows(file, sheet, Rows()),
                ("set_cells", ".xlsx") => ExcelWriter.SetCells(file, sheet, args.Str("cell") ?? "A1", Rows()),
                ("add_sheet", ".xlsx") => AddSheet(file, sheet, content, marking),
                ("delete_slide", ".pptx") => SlidesWriter.DeleteSlide(file, args["slide"] is { } s && int.TryParse(s.ToString(), out var number) ? number
                    : throw new ArgumentException("slide (a number) is required.")) is var (x, title) ? (x, $"deleted slide {args["slide"]} (\"{title}\")") : default,
                ("set_cells" or "add_sheet", _) => throw new ArgumentException($"{action} works on Excel files only."),
                ("delete_slide", _) => throw new ArgumentException("delete_slide works on PowerPoint files only."),
                _ => throw new ArgumentException("action must be replace, append, set_cells, add_sheet or delete_slide."),
            };
            if (result.bytes is null) return ToolResult.Error($"Nothing changed: {result.done}.");
            await OfficeFiles.SaveAsync(root, full, result.bytes, ct);
            return new ToolResult($"Changed {where} ({result.done}). It's now {OfficeFiles.Describe(full, result.bytes)}." + OfficeFiles.Footer(where, "", notes));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException
            or FormatException or System.Xml.XmlException or OpenXmlPackageException or NotSupportedException)
        {
            return ToolResult.Error(ex.Message);
        }
    }

    private static (byte[] bytes, string done) Replace(byte[] file, string ext, string find, string replaceWith)
    {
        if (find.Length == 0) throw new ArgumentException("find is required for replace.");
        (byte[] bytes, int count) Run(string what) => ext switch
        {
            ".docx" => WordWriter.Replace(file, what, replaceWith),
            ".xlsx" => ExcelWriter.Replace(file, what, replaceWith),
            _ => SlidesWriter.Replace(file, what, replaceWith),
        };
        var (bytes, count) = Run(find);
        // read_file shows these files as Markdown, where \$ \* \_ and the like are escaped: a bot may copy those.
        if (count == 0 && System.Text.RegularExpressions.Regex.Replace(find, @"\\([\\`*_{}\[\]()#+\-.!|$<>~])", "$1") is var plain && plain != find)
            (bytes, count) = Run(plain);
        return count == 0 ? (null!, $"\"{find}\" isn't in the file (it's matched exactly, including capitals)")
            : (bytes, $"replaced {count} place{(count == 1 ? "" : "s")}");
    }

    private static (byte[] bytes, string done) AddSheet(byte[] file, string? sheet, string content, string marking)
    {
        var rows = ExcelWriter.Rows(content);
        if (rows.Count == 0) throw new ArgumentException("content is required: the sheet's rows as a Markdown table or CSV.");
        return ExcelWriter.AddSheet(file, new SheetInput(string.IsNullOrWhiteSpace(sheet) ? "Sheet" : sheet, rows, rows.Count > 1 ? 1 : 0), marking.Length > 0 ? marking : null);
    }
}
