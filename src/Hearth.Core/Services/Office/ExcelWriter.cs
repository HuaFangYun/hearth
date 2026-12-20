using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Hearth.Core.Services.Office;

/// <summary>A sheet to write: rows of cell text, the first <see cref="HeaderRows"/> of them headings.</summary>
public sealed record SheetInput(string Name, List<List<string>> Rows, int HeaderRows);

/// <summary>
/// Excel (.xlsx) files with Microsoft's Open XML SDK. Cell text is typed the way a person would expect: numbers,
/// $amounts, percentages, dates (2026-01-31 or 1/31/2026) and TRUE/FALSE become values Excel can add up; text starting
/// with = is a formula (worked out when the file opens); codes with leading zeros stay text. Headers are bold, frozen
/// and filterable, and print on every page; the marking (such as CUI) prints in the header and footer.
/// </summary>
public static partial class ExcelWriter
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static byte[] Create(IReadOnlyList<SheetInput> sheets, DocOptions options)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook(new BookViews(new WorkbookView()), new Sheets(),
                new CalculationProperties { CalculationId = 191029U, FullCalculationOnLoad = true });
            var styles = new ExcelStyles(wb);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var sheet in sheets.Count > 0 ? sheets : [new SheetInput("Sheet1", [], 0)])
                AddSheet(wb, styles, sheet with { Name = UniqueName(sheet.Name, names) }, options.Marking, first: names.Count == 1);
            doc.PackageProperties.Title = options.Title;
            doc.PackageProperties.Creator = "Hearth";
            doc.PackageProperties.Created = DateTime.UtcNow;
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return ms.ToArray();
    }

    /// <summary>The sheets in some Markdown: each table is one, named by the heading above it; or CSV when there are no tables.</summary>
    public static List<SheetInput> FromMarkdown(string content, List<string> notes, string? title = null)
    {
        var fallback = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        var sheets = new List<SheetInput>();
        string? heading = null;
        var otherText = false;
        foreach (var block in DocMarkdown.Parse(content, null, []))
        {
            switch (block)
            {
                case DocHeading h:
                    heading = DocMarkdown.Text(h.Runs).Trim();
                    break;
                case DocTable t:
                    sheets.Add(new SheetInput(heading ?? (sheets.Count == 0 ? fallback : null) ?? $"Sheet{sheets.Count + 1}", t.Rows.Select(r => r.Select(Cell).ToList()).ToList(), t.HeaderRows));
                    break;
                case DocParagraph or DocListItem or DocCode:
                    otherText = true;
                    break;
            }
        }
        if (sheets.Count == 0)
        {
            var rows = Csv(content);
            if (rows.Count > 0) sheets.Add(new SheetInput(heading ?? fallback ?? "Sheet1", rows, rows.Count > 1 ? 1 : 0));
        }
        else if (otherText) notes.Add("Text outside the tables isn't in the spreadsheet (each table is a sheet).");
        return sheets;
    }

    /// <summary>Rows from a Markdown table, CSV, tab-separated text or a single value (for writing cells).</summary>
    public static List<List<string>> Rows(string content)
    {
        var table = DocMarkdown.Parse(content, null, []).OfType<DocTable>().FirstOrDefault();
        return table is not null ? table.Rows.Select(r => r.Select(Cell).ToList()).ToList() : Csv(content);
    }

    /// <summary>A table cell's text, with **bold** kept as a marker the writer understands.</summary>
    private static string Cell(IReadOnlyList<DocRun> runs)
    {
        var text = DocMarkdown.Text(runs).Trim();
        return runs.Count > 0 && runs.All(r => r.Style.HasFlag(RunStyle.Bold)) && text.Length > 0 ? "**" + text + "**" : text;
    }

    // ------------------------------------------------------------------ editing an existing workbook

    public static (byte[] file, string summary) SetCells(byte[] file, string? sheetName, string cell, List<List<string>> rows) =>
        Edit(file, (wb, styles) =>
        {
            var (part, name) = FindSheet(wb, sheetName);
            var (col, row) = ParseCell(cell) ?? throw new ArgumentException($"\"{cell}\" isn't a cell like B2.");
            var data = part.Worksheet!.GetFirstChild<SheetData>() ?? part.Worksheet.AppendChild(new SheetData());
            Write(data, styles, rows, row, col);
            part.Worksheet!.RemoveAllChildren<SheetDimension>();
            var last = $"{Column(col + Math.Max(1, rows.Max(r => r.Count)) - 1)}{row + rows.Count - 1}";
            return $"wrote {rows.Count} row{(rows.Count == 1 ? "" : "s")} on {name}, {Column(col)}{row}:{last}";
        });

    public static (byte[] file, string summary) AppendRows(byte[] file, string? sheetName, List<List<string>> rows) =>
        Edit(file, (wb, styles) =>
        {
            var (part, name) = FindSheet(wb, sheetName);
            var data = part.Worksheet!.GetFirstChild<SheetData>() ?? part.Worksheet.AppendChild(new SheetData());
            var used = data.Elements<Row>().Where(r => r.Elements<Cell>().Any(c => c.CellValue is not null || c.InlineString is not null || c.CellFormula is not null)).ToList();
            var lastRow = used.Count == 0 ? 0 : used.Max(r => (int)(r.RowIndex?.Value ?? 0));
            var firstCol = used.Count == 0 ? 0 : used.SelectMany(r => r.Elements<Cell>()).Select(c => ParseCell(c.CellReference?.Value ?? "")?.col ?? 0).DefaultIfEmpty(0).Min();
            Write(data, styles, rows, lastRow + 1, firstCol);
            var newLast = lastRow + rows.Count;
            // Filters and Excel tables that ended at the old last row grow to take the new rows.
            if (part.Worksheet!.GetFirstChild<AutoFilter>() is { Reference.Value: { } af } filter && EndsAt(af, lastRow))
                filter.Reference = Regrow(af, newLast);
            foreach (var t in part.TableDefinitionParts)
                if (t.Table?.Reference?.Value is { } tr && EndsAt(tr, lastRow))
                {
                    t.Table.Reference = Regrow(tr, newLast);
                    if (t.Table.AutoFilter?.Reference?.Value is { } tf) t.Table.AutoFilter.Reference = Regrow(tf, newLast);
                }
            part.Worksheet!.RemoveAllChildren<SheetDimension>();
            return $"added {rows.Count} row{(rows.Count == 1 ? "" : "s")} to {name} (rows {lastRow + 1}–{newLast})";
        });

    public static (byte[] file, string summary) AddSheet(byte[] file, SheetInput sheet, string? marking) =>
        Edit(file, (wb, styles) =>
        {
            var names = wb.Workbook!.Sheets?.Elements<Sheet>().Select(s => s.Name?.Value ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var name = UniqueName(sheet.Name, names);
            AddSheet(wb, styles, sheet with { Name = name }, marking, first: false);
            return $"added the sheet {name} ({sheet.Rows.Count} rows)";
        });

    /// <summary>Replaces text in text cells (not in formulas or numbers). Returns how many cells changed.</summary>
    public static (byte[] file, int count) Replace(byte[] file, string find, string replaceWith)
    {
        var count = 0;
        var result = Edit(file, (wb, _) =>
        {
            if (wb.SharedStringTablePart?.SharedStringTable is { } sst)
                foreach (var item in sst.Elements<SharedStringItem>())
                    count += TextReplace.InParagraph(item.Descendants<Text>().ToList(), t => t.Text, (t, s) => { t.Text = s; t.Space = SpaceProcessingModeValues.Preserve; }, find, replaceWith);
            foreach (var ws in wb.WorksheetParts)
                foreach (var inline in ws.Worksheet?.Descendants<InlineString>() ?? [])
                    count += TextReplace.InParagraph(inline.Descendants<Text>().ToList(), t => t.Text, (t, s) => { t.Text = s; t.Space = SpaceProcessingModeValues.Preserve; }, find, replaceWith);
            return "";
        });
        return (result.file, count);
    }

    private static (byte[] file, string summary) Edit(byte[] file, Func<WorkbookPart, ExcelStyles, string> change)
    {
        using var ms = new MemoryStream();
        ms.Write(file);
        ms.Position = 0;
        string summary;
        using (var doc = SpreadsheetDocument.Open(ms, true))
        {
            var wb = doc.WorkbookPart ?? throw new InvalidDataException("This Excel file has no workbook in it.");
            summary = change(wb, new ExcelStyles(wb));
            // Formulas may have changed: Excel works everything out again when the file opens.
            if (wb.CalculationChainPart is { } chain) wb.DeletePart(chain);
            var calc = wb.Workbook!.GetFirstChild<CalculationProperties>();
            if (calc is null) wb.Workbook.Append(calc = new CalculationProperties { CalculationId = 191029U });
            calc.FullCalculationOnLoad = true;
            doc.PackageProperties.Modified = DateTime.UtcNow;
        }
        return (ms.ToArray(), summary);
    }

    private static (WorksheetPart part, string name) FindSheet(WorkbookPart wb, string? name)
    {
        var sheets = wb.Workbook!.Sheets?.Elements<Sheet>().ToList() ?? [];
        var sheet = string.IsNullOrWhiteSpace(name) ? sheets.FirstOrDefault()
            : sheets.FirstOrDefault(s => string.Equals(s.Name?.Value, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (sheet?.Id?.Value is not { } id || wb.GetPartById(id) is not WorksheetPart part)
            throw new ArgumentException(sheets.Count == 0 ? "This workbook has no sheets." :
                $"There's no sheet called \"{name}\". Sheets: {string.Join(", ", sheets.Select(s => s.Name?.Value))}.");
        part.Worksheet ??= new Worksheet(new SheetData());
        return (part, sheet.Name?.Value ?? "the sheet");
    }

    // ------------------------------------------------------------------ writing sheets

    private static void AddSheet(WorkbookPart wb, ExcelStyles styles, SheetInput sheet, string? marking, bool first)
    {
        var part = wb.AddNewPart<WorksheetPart>();
        var rows = sheet.Rows;
        var columns = Math.Max(1, rows.Count == 0 ? 1 : rows.Max(r => r.Count));
        var header = Math.Min(sheet.HeaderRows, rows.Count);
        var data = new SheetData();
        var widths = Write(data, styles, rows, 1, 0, header);

        var ws = new Worksheet();
        ws.Append(new SheetProperties(new PageSetupProperties { FitToPage = true }));
        var view = new SheetView { WorkbookViewId = 0U, TabSelected = first };
        if (header > 0 && rows.Count > header)
        {
            view.Append(new Pane { VerticalSplit = header, TopLeftCell = $"A{header + 1}", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen });
            view.Append(new Selection { Pane = PaneValues.BottomLeft, ActiveCell = $"A{header + 1}", SequenceOfReferences = new ListValue<StringValue> { InnerText = $"A{header + 1}" } });
        }
        ws.Append(new SheetViews(view));
        ws.Append(new SheetFormatProperties { DefaultRowHeight = 15D });
        var cols = new Columns();
        for (var c = 0; c < columns; c++)
            cols.Append(new Column { Min = (uint)c + 1, Max = (uint)c + 1, Width = Math.Clamp(widths[c] * 1.1 + 2, 8, 60), CustomWidth = true });
        ws.Append(cols);
        ws.Append(data);
        var filtered = header > 0 && rows.Count > header;
        var range = $"A{header}:{Column(columns - 1)}{rows.Count}";
        if (filtered) ws.Append(new AutoFilter { Reference = range });
        ws.Append(new PageMargins { Left = 0.7, Right = 0.7, Top = 0.75, Bottom = 0.75, Header = 0.3, Footer = 0.3 });
        ws.Append(new PageSetup { Orientation = columns > 6 ? OrientationValues.Landscape : OrientationValues.Portrait, FitToWidth = 1U, FitToHeight = 0U });
        ws.Append(HeaderFooter(marking));
        part.Worksheet = ws;

        var sheetsEl = wb.Workbook!.Sheets ??= new Sheets();
        var sheetId = sheetsEl.Elements<Sheet>().Select(s => s.SheetId?.Value ?? 0U).DefaultIfEmpty(0U).Max() + 1;
        var index = sheetsEl.Elements<Sheet>().Count();
        sheetsEl.Append(new Sheet { Id = wb.GetIdOfPart(part), SheetId = sheetId, Name = sheet.Name });

        if (header > 0)
        {
            var quoted = "'" + sheet.Name.Replace("'", "''") + "'";
            var names = wb.Workbook.DefinedNames;
            if (names is null)
            {
                names = new DefinedNames();
                if (wb.Workbook.GetFirstChild<CalculationProperties>() is { } calc) wb.Workbook.InsertBefore(names, calc);
                else wb.Workbook.Append(names);
            }
            names.Append(new DefinedName($"{quoted}!$1:${header}") { Name = "_xlnm.Print_Titles", LocalSheetId = (uint)index });
            if (filtered)
                names.Append(new DefinedName($"{quoted}!${string.Join("$", range.Split(':')[0].SplitCell())}:${string.Join("$", range.Split(':')[1].SplitCell())}")
                    { Name = "_xlnm._FilterDatabase", LocalSheetId = (uint)index, Hidden = true });
        }
    }

    private static string[] SplitCell(this string cell)
    {
        var m = CellRef().Match(cell);
        return [m.Groups[1].Value, m.Groups[2].Value];
    }

    private static HeaderFooter HeaderFooter(string? marking)
    {
        // In header codes "&" starts a code, so the marking's own "&" is doubled.
        var mark = marking is { Length: > 0 } ? "&C&\"-,Bold\"" + marking.Replace("&", "&&") : "";
        var hf = new HeaderFooter();
        if (mark.Length > 0) hf.Append(new OddHeader(mark));
        hf.Append(new OddFooter(mark + "&RPage &P of &N"));
        return hf;
    }

    /// <summary>Writes rows from (row, col), 1-based row and 0-based column. Returns each column's widest text.</summary>
    private static double[] Write(SheetData data, ExcelStyles styles, List<List<string>> rows, int startRow, int startCol, int headerRows = 0)
    {
        var columns = rows.Count == 0 ? 1 : Math.Max(1, rows.Max(r => r.Count));
        var widths = new double[columns];
        for (var r = 0; r < rows.Count; r++)
        {
            var header = r < headerRows;
            var total = !header && rows[r].Count > 0 && TotalRow().IsMatch(rows[r][0].Trim('*', ' '));
            for (var c = 0; c < rows[r].Count; c++)
            {
                var raw = rows[r][c] ?? "";
                var bold = raw.Length > 4 && raw.StartsWith("**") && raw.EndsWith("**");
                if (bold) raw = raw[2..^2];
                var value = header ? CellData.TextOf(raw) : CellData.Parse(raw);
                if (value.Kind == CellKind.Empty && !header) continue;
                uint? style = header || bold || total || value.Format is not null || value.BuiltIn != 0 || value.Text.Length > 60
                    ? styles.Get(value.BuiltIn, value.Format, bold: header || bold || total, header: header, topBorder: total, wrap: header || value.Text.Length > 60)
                    : null;
                Put(data, startRow + r, startCol + c, value, style);
                if (c < widths.Length) widths[c] = Math.Max(widths[c], Math.Min(60, value.Shown.Length));
            }
        }
        return widths;
    }

    private static void Put(SheetData data, int rowIndex, int col, CellData v, uint? style)
    {
        var row = data.Elements<Row>().FirstOrDefault(x => x.RowIndex?.Value == (uint)rowIndex);
        if (row is null)
        {
            row = new Row { RowIndex = (uint)rowIndex };
            var after = data.Elements<Row>().LastOrDefault(x => (x.RowIndex?.Value ?? 0) < rowIndex);
            if (after is null) data.PrependChild(row);
            else data.InsertAfter(row, after);
        }
        row.Spans = null;
        var reference = Column(col) + rowIndex;
        var cell = row.Elements<Cell>().FirstOrDefault(x => x.CellReference?.Value == reference);
        if (cell is null)
        {
            cell = new Cell { CellReference = reference };
            var before = row.Elements<Cell>().FirstOrDefault(x => (ParseCell(x.CellReference?.Value ?? "")?.col ?? int.MaxValue) > col);
            if (before is null) row.Append(cell);
            else row.InsertBefore(cell, before);
        }
        cell.RemoveAllChildren();
        cell.DataType = null;
        if (style is { } s) cell.StyleIndex = s;
        switch (v.Kind)
        {
            case CellKind.Empty:
                break;
            case CellKind.Formula:
                cell.CellFormula = new CellFormula(v.Text);
                break;
            case CellKind.Number:
                cell.CellValue = new CellValue(v.Number);
                break;
            case CellKind.Bool:
                cell.DataType = CellValues.Boolean;
                cell.CellValue = new CellValue(v.Number != 0 ? "1" : "0");
                break;
            default:
                cell.DataType = CellValues.InlineString;
                cell.InlineString = new InlineString(new Text(v.Text) { Space = SpaceProcessingModeValues.Preserve });
                break;
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>0 → A, 27 → AB.</summary>
    public static string Column(int index)
    {
        var sb = new StringBuilder();
        for (var n = index + 1; n > 0; n = (n - 1) / 26) sb.Insert(0, (char)('A' + (n - 1) % 26));
        return sb.ToString();
    }

    /// <summary>"B7" → (1, 7).</summary>
    public static (int col, int row)? ParseCell(string reference)
    {
        var m = CellRef().Match(reference.Trim().Replace("$", "").ToUpperInvariant());
        if (!m.Success || !int.TryParse(m.Groups[2].Value, out var row) || row < 1 || row > 1_048_576) return null;
        var col = 0;
        foreach (var ch in m.Groups[1].Value) col = col * 26 + (ch - 'A' + 1);
        return col is < 1 or > 16384 ? null : (col - 1, row);
    }

    private static bool EndsAt(string range, int row) => range.Split(':') is [_, var end] && ParseCell(end)?.row == row;

    private static string Regrow(string range, int lastRow)
    {
        var parts = range.Split(':');
        var end = ParseCell(parts[1])!.Value;
        return $"{parts[0]}:{Column(end.col)}{lastRow}";
    }

    /// <summary>Excel's sheet name rules: 31 characters, none of []:*?/\, not blank, unique.</summary>
    private static string UniqueName(string name, HashSet<string> taken)
    {
        var clean = BadSheetChars().Replace(name ?? "", " ").Trim().Trim('\'');
        if (clean.Length == 0 || clean.Equals("History", StringComparison.OrdinalIgnoreCase)) clean = "Sheet";
        if (clean.Length > 31) clean = clean[..31].TrimEnd();
        var result = clean;
        for (var i = 2; taken.Contains(result); i++)
        {
            var suffix = $" ({i})";
            result = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        taken.Add(result);
        return result;
    }

    /// <summary>CSV or tab-separated rows (quotes as in RFC 4180).</summary>
    public static List<List<string>> Csv(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');
        if (lines.Length == 0) return [];
        var tab = lines.Split('\n').Count(l => l.Contains('\t')) > lines.Split('\n').Length / 2;
        var sep = tab ? '\t' : ',';
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var ch = lines[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < lines.Length && lines[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"' && cell.ToString().Trim().Length == 0) { cell.Clear(); quoted = true; }
            else if (ch == sep) { row.Add(cell.ToString().Trim()); cell.Clear(); }
            else if (ch == '\n') { row.Add(cell.ToString().Trim()); cell.Clear(); rows.Add(row); row = []; }
            else cell.Append(ch);
        }
        row.Add(cell.ToString().Trim());
        rows.Add(row);
        return rows.Where(r => r.Any(c => c.Length > 0)).ToList();
    }

    [GeneratedRegex(@"^([A-Z]{1,3})(\d{1,7})$")] private static partial Regex CellRef();
    [GeneratedRegex(@"[\[\]:*?/\\]")] private static partial Regex BadSheetChars();
    [GeneratedRegex(@"^(grand\s+)?totals?:?$", RegexOptions.IgnoreCase)] private static partial Regex TotalRow();
}

internal enum CellKind { Empty, Text, Number, Bool, Formula }

/// <summary>A cell's value with the number format it should show in.</summary>
internal readonly partial record struct CellData(CellKind Kind, string Text, double Number, uint BuiltIn = 0, string? Format = null)
{
    /// <summary>About how it looks in the cell (for column widths).</summary>
    public string Shown => Kind switch
    {
        CellKind.Number when Format is "yyyy-mm-dd" || BuiltIn == 14 => "2026-12-31",
        CellKind.Number => (BuiltIn is 9 or 10 ? (Number * 100).ToString("#,##0.##", CultureInfo.InvariantCulture) + "%" : Number.ToString("#,##0.##", CultureInfo.InvariantCulture)) + (Format?.StartsWith('$') == true ? "$" : ""),
        CellKind.Formula => "0000000000",
        _ => Text,
    };

    public static CellData TextOf(string raw) => raw.Trim().Length == 0 ? new(CellKind.Empty, "", 0) : new(CellKind.Text, raw.Trim(), 0);

    public static CellData Parse(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return new(CellKind.Empty, "", 0);
        if (s.StartsWith('\'')) return new(CellKind.Text, s[1..], 0);
        if (s.Length > 1 && s[0] == '=') return new(CellKind.Formula, s[1..], 0);
        if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return new(CellKind.Bool, "TRUE", 1);
        if (s.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return new(CellKind.Bool, "FALSE", 0);
        // Part numbers, ZIP codes and IDs: leading zeros and long digit strings stay as typed.
        if (LeadingZero().IsMatch(s) || s.Count(char.IsDigit) > 15) return new(CellKind.Text, s, 0, 49);
        if (IsoDate().Match(s) is { Success: true } iso && DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d1))
            return new(CellKind.Number, s, d1.ToOADate(), 0, "yyyy-mm-dd");
        if (UsDate().IsMatch(s) && DateTime.TryParseExact(s, ["M/d/yyyy", "MM/dd/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d2))
            return new(CellKind.Number, s, d2.ToOADate(), 14);
        if (NumberText().Match(s) is { Success: true } m)
        {
            var digits = m.Groups["num"].Value.Replace(",", "") + m.Groups["dec"].Value;
            if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return new(CellKind.Text, s, 0);
            var negative = m.Groups["neg"].Success || m.Groups["neg2"].Success || m.Groups["paren"].Success;
            if (m.Groups["paren"].Success != m.Groups["close"].Success) return new(CellKind.Text, s, 0);
            if (negative) n = -n;
            var decimals = m.Groups["dec"].Success;
            if (m.Groups["pct"].Success) return new(CellKind.Number, s, n / 100, decimals ? 10u : 9u);
            if (m.Groups["cur"].Success) return new(CellKind.Number, s, n, 0, decimals ? "$#,##0.00" : "$#,##0");
            if (m.Groups["num"].Value.Contains(',')) return new(CellKind.Number, s, n, decimals ? 4u : 3u);
            return new(CellKind.Number, s, n);
        }
        return new(CellKind.Text, s, 0);
    }

    [GeneratedRegex(@"^0\d+$")] private static partial Regex LeadingZero();
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")] private static partial Regex IsoDate();
    [GeneratedRegex(@"^\d{1,2}/\d{1,2}/\d{4}$")] private static partial Regex UsDate();
    [GeneratedRegex(@"^(?<paren>\()?(?<neg>-)?\s*(?<cur>\$)?\s*(?<neg2>-)?(?<num>\d{1,3}(?:,\d{3})+|\d+)(?<dec>\.\d+)?\s*(?<pct>%)?(?<close>\))?$")]
    private static partial Regex NumberText();
}

/// <summary>Finds or adds the cell formats a workbook needs, so cells written into someone's own file look right.</summary>
internal sealed class ExcelStyles
{
    private readonly Stylesheet _s;

    public ExcelStyles(WorkbookPart wb)
    {
        var part = wb.WorkbookStylesPart ?? wb.AddNewPart<WorkbookStylesPart>();
        part.Stylesheet ??= new Stylesheet();
        _s = part.Stylesheet;
        _s.Fonts ??= new Fonts(new Font(new FontSize { Val = 11D }, new FontName { Val = "Calibri" }, new FontFamilyNumbering { Val = 2 }));
        if (!_s.Fonts.Elements<Font>().Any()) _s.Fonts.Append(new Font(new FontSize { Val = 11D }, new FontName { Val = "Calibri" }));
        _s.Fills ??= new Fills();
        if (_s.Fills.Elements<Fill>().Count() < 2)
        {
            _s.Fills.RemoveAllChildren();
            _s.Fills.Append(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }));
        }
        _s.Borders ??= new Borders();
        if (!_s.Borders.Elements<Border>().Any()) _s.Borders.Append(EmptyBorder());
        _s.CellStyleFormats ??= new CellStyleFormats(new CellFormat { NumberFormatId = 0U, FontId = 0U, FillId = 0U, BorderId = 0U });
        _s.CellFormats ??= new CellFormats();
        if (!_s.CellFormats.Elements<CellFormat>().Any()) _s.CellFormats.Append(new CellFormat { NumberFormatId = 0U, FontId = 0U, FillId = 0U, BorderId = 0U, FormatId = 0U });
        _s.CellStyles ??= new CellStyles(new CellStyle { Name = "Normal", FormatId = 0U, BuiltinId = 0U });
        Counts();
    }

    public uint Get(uint builtIn, string? format, bool bold, bool header, bool topBorder, bool wrap)
    {
        var numFmt = format is null ? builtIn : NumberFormat(format);
        var font = bold ? Find(_s.Fonts!, BoldFont()) : 0U;
        var fill = header ? Find(_s.Fills!, new Fill(new PatternFill(new ForegroundColor { Rgb = "FFD9E1F2" }, new BackgroundColor { Indexed = 64U }) { PatternType = PatternValues.Solid })) : 0U;
        var border = header ? Find(_s.Borders!, BorderWith(bottom: true)) : topBorder ? Find(_s.Borders!, BorderWith(bottom: false)) : 0U;
        var xf = new CellFormat
        {
            NumberFormatId = numFmt, FontId = font, FillId = fill, BorderId = border, FormatId = 0U,
            ApplyNumberFormat = numFmt != 0 ? true : null, ApplyFont = font != 0 ? true : null, ApplyFill = fill != 0 ? true : null,
            ApplyBorder = border != 0 ? true : null, ApplyAlignment = wrap ? true : null,
        };
        if (wrap) xf.Append(new Alignment { WrapText = true, Vertical = header ? VerticalAlignmentValues.Center : VerticalAlignmentValues.Top });
        var index = Find(_s.CellFormats!, xf);
        Counts();
        return index;
    }

    private uint NumberFormat(string code)
    {
        _s.NumberingFormats ??= new NumberingFormats();
        var existing = _s.NumberingFormats.Elements<NumberingFormat>().FirstOrDefault(f => f.FormatCode?.Value == code);
        if (existing?.NumberFormatId?.Value is { } id) return id;
        var next = Math.Max(164U, _s.NumberingFormats.Elements<NumberingFormat>().Select(f => (f.NumberFormatId?.Value ?? 0U) + 1).DefaultIfEmpty(164U).Max());
        _s.NumberingFormats.Append(new NumberingFormat { NumberFormatId = next, FormatCode = code });
        _s.NumberingFormats.Count = (uint)_s.NumberingFormats.ChildElements.Count;
        return next;
    }

    private Font BoldFont()
    {
        var font = (Font)_s.Fonts!.Elements<Font>().First().CloneNode(true);
        if (font.Bold is null) font.PrependChild(new Bold());
        return font;
    }

    private static Border EmptyBorder() => new(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder());

    private static Border BorderWith(bool bottom)
    {
        var color = new Color { Rgb = bottom ? "FF8EA9DB" : "FF808080" };
        return new Border(new LeftBorder(),
            new RightBorder(),
            bottom ? new TopBorder() : new TopBorder(color) { Style = BorderStyleValues.Thin },
            bottom ? new BottomBorder(color) { Style = BorderStyleValues.Thin } : new BottomBorder(),
            new DiagonalBorder());
    }

    /// <summary>The index of an equal element in the list, adding it when there's none.</summary>
    private static uint Find(OpenXmlCompositeElement list, OpenXmlElement wanted)
    {
        var i = 0U;
        foreach (var child in list.ChildElements)
        {
            if (child.OuterXml == wanted.OuterXml) return i;
            i++;
        }
        list.Append(wanted);
        return i;
    }

    private void Counts()
    {
        _s.Fonts!.Count = (uint)_s.Fonts.ChildElements.Count;
        _s.Fills!.Count = (uint)_s.Fills.ChildElements.Count;
        _s.Borders!.Count = (uint)_s.Borders.ChildElements.Count;
        _s.CellStyleFormats!.Count = (uint)_s.CellStyleFormats.ChildElements.Count;
        _s.CellFormats!.Count = (uint)_s.CellFormats.ChildElements.Count;
        _s.CellStyles!.Count = (uint)_s.CellStyles.ChildElements.Count;
    }
}
