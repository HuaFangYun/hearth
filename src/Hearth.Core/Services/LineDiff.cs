using Hearth.Core.Models;

namespace Hearth.Core.Services;

/// <summary>
/// Line differences between two texts, grouped into changes that can be taken or left one by one. The same two texts
/// always give the same changes, so a choice made on the approval card can be applied when the tool runs.
/// </summary>
public static class LineDiff
{
    private const int Context = 2;
    /// <summary>Above this many cells the middle is treated as one replaced block (keeps memory to about 16 MB).</summary>
    private const long MaxCells = 4_000_000;
    /// <summary>Above this many changed lines the line-matching table is used instead (about 16 MB at most either way).</summary>
    private const int MaxEdits = 2000;

    private enum Op : byte { Same, Remove, Add }
    private readonly record struct Edit(Op Op, int A, int B);

    /// <summary>What changing <paramref name="before"/> into <paramref name="after"/> does, ready for an approval card.</summary>
    public static FileChanges Describe(string path, string before, string after, bool selectable, bool newFile = false)
    {
        var (a, _) = Lines(before);
        var (b, _) = Lines(after);
        if (newFile) a = [];
        var edits = Script(a, b);
        var runs = Runs(edits);
        var changes = new FileChanges { Path = path, NewFile = newFile, Selectable = selectable && !newFile };
        var removed = 0;
        var added = 0;
        var budget = LineDiffLimits.MaxLines;
        for (var h = 0; h < runs.Count; h++)
        {
            var (from, to) = runs[h];
            var hunk = new ChangeHunk { Id = h + 1 };
            var line = -1;
            for (var k = from; k < to; k++)
                if (edits[k].Op != Op.Add) { line = edits[k].A; break; }
            hunk.Line = (line >= 0 ? line : NextOld(edits, to, a.Length)) + 1;
            var shown = 0;
            for (var k = from; k < to; k++)
            {
                var e = edits[k];
                if (e.Op == Op.Remove) removed++;
                if (e.Op == Op.Add) added++;
                if (e.Op == Op.Same) continue;
                if (shown >= LineDiffLimits.MaxLinesPerHunk || budget <= 0) { hunk.MoreLines++; continue; }
                shown++;
                budget--;
                (e.Op == Op.Remove ? hunk.Removed : hunk.Added).Add(Clip(e.Op == Op.Remove ? a[e.A] : b[e.B]));
            }
            var stop = h > 0 ? runs[h - 1].to : 0;
            for (var k = Math.Max(stop, from - Context); k < from; k++) hunk.Before.Add(Clip(a[edits[k].A]));
            var next = h + 1 < runs.Count ? runs[h + 1].from : edits.Count;
            for (var k = to; k < Math.Min(next, to + Context); k++) hunk.After.Add(Clip(a[edits[k].A]));
            if (changes.Hunks.Count < LineDiffLimits.MaxHunks) changes.Hunks.Add(hunk);
            else changes.Hidden++;
        }
        changes.Summary = newFile
            ? $"New file, {b.Length:N0} line{(b.Length == 1 ? "" : "s")}"
            : runs.Count == 0 ? "No changes"
            : $"{runs.Count} change{(runs.Count == 1 ? "" : "s")}: {removed:N0} line{(removed == 1 ? "" : "s")} removed, {added:N0} added";
        return changes;
    }

    /// <summary>The new text with only the changes not in <paramref name="leftOut"/> (by hunk id), in the old text's line endings.</summary>
    public static string Apply(string before, string after, IReadOnlySet<int> leftOut)
    {
        var (a, newline) = Lines(before);
        var (b, _) = Lines(after);
        var edits = Script(a, b);
        var runs = Runs(edits);
        var hunkOf = new int[edits.Count];
        for (var h = 0; h < runs.Count; h++)
            for (var k = runs[h].from; k < runs[h].to; k++) hunkOf[k] = h + 1;
        var output = new List<string>(Math.Max(a.Length, b.Length));
        for (var k = 0; k < edits.Count; k++)
        {
            var e = edits[k];
            var take = hunkOf[k] == 0 || !leftOut.Contains(hunkOf[k]);
            switch (e.Op)
            {
                case Op.Same: output.Add(a[e.A]); break;
                case Op.Remove when !take: output.Add(a[e.A]); break;
                case Op.Add when take: output.Add(b[e.B]); break;
            }
        }
        return string.Join(newline, output);
    }

    /// <summary>The changes as plain text for a chat app: the summary, then the first lines marked − and +.</summary>
    public static string Brief(FileChanges changes, int maxLines)
    {
        var sb = new System.Text.StringBuilder($"{changes.Path}: {changes.Summary}");
        var lines = 0;
        foreach (var h in changes.Hunks)
        {
            if (lines >= maxLines) break;
            sb.Append($"\n@ line {h.Line}");
            foreach (var (mark, text) in h.Removed.Select(t => ("− ", t)).Concat(h.Added.Select(t => ("+ ", t))))
            {
                if (lines++ >= maxLines) break;
                sb.Append('\n').Append(mark).Append(text.Length > 160 ? text[..160] + "…" : text);
            }
        }
        if (lines >= maxLines || changes.Hidden > 0) sb.Append("\n… open Hearth to see all of it.");
        if (changes.Selectable) sb.Append("\nAllow makes every change; to pick some, answer in Hearth.");
        return sb.ToString();
    }

    private static (string[] lines, string newline) Lines(string text) =>
        (text.Replace("\r\n", "\n").Split('\n'), text.Contains("\r\n") ? "\r\n" : "\n");

    private static string Clip(string line) =>
        line.Length > LineDiffLimits.MaxLineLength ? line[..LineDiffLimits.MaxLineLength] + "…" : line;

    private static int NextOld(List<Edit> edits, int from, int length)
    {
        for (var k = from; k < edits.Count; k++) if (edits[k].A >= 0) return edits[k].A;
        return length;
    }

    /// <summary>The edit script: lines kept, removed and added, front to back.</summary>
    private static List<Edit> Script(string[] a, string[] b)
    {
        var start = 0;
        while (start < a.Length && start < b.Length && a[start] == b[start]) start++;
        int endA = a.Length, endB = b.Length;
        while (endA > start && endB > start && a[endA - 1] == b[endB - 1]) { endA--; endB--; }

        var edits = new List<Edit>(a.Length + b.Length);
        for (var i = 0; i < start; i++) edits.Add(new(Op.Same, i, i));
        int n = endA - start, m = endB - start;
        if (!Myers(a, b, start, n, m, edits)) Table(a, b, start, n, m, edits);
        for (int i = endA, j = endB; i < a.Length; i++, j++) edits.Add(new(Op.Same, i, j));
        return edits;
    }

    /// <summary>The fallback for many changed lines: a line-matching table when it's small enough, else one big change.</summary>
    private static void Table(string[] a, string[] b, int start, int n, int m, List<Edit> edits)
    {
        if ((long)(n + 1) * (m + 1) <= MaxCells)
        {
            // Longest common subsequence, filled from the end so the walk below goes front to back.
            var w = m + 1;
            var lcs = new int[(n + 1) * w];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lcs[i * w + j] = a[start + i] == b[start + j] ? lcs[(i + 1) * w + j + 1] + 1 : Math.Max(lcs[(i + 1) * w + j], lcs[i * w + j + 1]);
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (a[start + x] == b[start + y]) { edits.Add(new(Op.Same, start + x, start + y)); x++; y++; }
                else if (lcs[(x + 1) * w + y] >= lcs[x * w + y + 1]) { edits.Add(new(Op.Remove, start + x, -1)); x++; }
                else { edits.Add(new(Op.Add, -1, start + y)); y++; }
            }
            for (; x < n; x++) edits.Add(new(Op.Remove, start + x, -1));
            for (; y < m; y++) edits.Add(new(Op.Add, -1, start + y));
        }
        else
        {
            for (var x = 0; x < n; x++) edits.Add(new(Op.Remove, start + x, -1));
            for (var y = 0; y < m; y++) edits.Add(new(Op.Add, -1, start + y));
        }
    }

    /// <summary>
    /// Myers' diff of the middle of the texts (the shortest edit script, in time and memory that grow with the number of
    /// changed lines rather than the file's size). False when it would take more than <see cref="MaxEdits"/> changed lines.
    /// </summary>
    private static bool Myers(string[] a, string[] b, int start, int n, int m, List<Edit> edits)
    {
        var max = Math.Min(n + m, MaxEdits);
        var off = max + 1;
        var v = new int[2 * max + 3];
        var trace = new List<int[]>();
        var found = -1;
        for (var d = 0; d <= max && found < 0; d++)
        {
            // How far each diagonal had got before this step (diagonals -d-1 … d+1), for the walk back.
            var snap = new int[2 * d + 3];
            Array.Copy(v, off - d - 1, snap, 0, 2 * d + 3);
            trace.Add(snap);
            for (var k = -d; k <= d; k += 2)
            {
                var x = k == -d || (k != d && v[off + k - 1] < v[off + k + 1]) ? v[off + k + 1] : v[off + k - 1] + 1;
                var y = x - k;
                while (x < n && y < m && a[start + x] == b[start + y]) { x++; y++; }
                v[off + k] = x;
                if (x >= n && y >= m) { found = d; break; }
            }
        }
        if (found < 0) return false;
        var back = new List<Edit>(n + m);
        int bx = n, by = m;
        for (var d = found; d >= 0; d--)
        {
            var snap = trace[d];
            var k = bx - by;
            var prevK = k == -d || (k != d && snap[k - 1 + d + 1] < snap[k + 1 + d + 1]) ? k + 1 : k - 1;
            var prevX = snap[prevK + d + 1];
            var prevY = prevX - prevK;
            while (bx > prevX && by > prevY) { back.Add(new(Op.Same, start + bx - 1, start + by - 1)); bx--; by--; }
            if (d > 0) back.Add(bx == prevX ? new(Op.Add, -1, start + prevY) : new(Op.Remove, start + prevX, -1));
            bx = prevX;
            by = prevY;
        }
        back.Reverse();
        edits.AddRange(back);
        return true;
    }

    /// <summary>Ranges [from, to) of the script that are changes; two changes one unchanged line apart count as one.</summary>
    private static List<(int from, int to)> Runs(List<Edit> edits)
    {
        var runs = new List<(int from, int to)>();
        var k = 0;
        while (k < edits.Count)
        {
            if (edits[k].Op == Op.Same) { k++; continue; }
            var from = k;
            while (k < edits.Count && edits[k].Op != Op.Same) k++;
            if (runs.Count > 0 && from - runs[^1].to <= 1) runs[^1] = (runs[^1].from, k);
            else runs.Add((from, k));
        }
        return runs;
    }
}
