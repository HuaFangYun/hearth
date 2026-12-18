using System.Diagnostics;
using System.Runtime.Versioning;
using Hearth.Core.Services;

namespace Hearth.Desktop.Windows;

/// <summary>
/// The second half of an update, run by the new version from the data folder
/// (<c>Hearth.exe --apply-update --to &lt;install folder&gt; --wait-for &lt;pid&gt; --version &lt;v&gt; --updates &lt;folder&gt;</c>):
/// waits for the old Hearth to quit, keeps a copy of it, copies itself over it and starts it. If copying fails, the
/// copy of the old version goes back, so Hearth always starts again.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class UpdateApplier
{
    public static void Run(string[] args)
    {
        string Arg(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1]
            : throw new ArgumentException($"{name} is missing.");
        var to = Path.GetFullPath(Arg("--to"));
        var updates = Path.GetFullPath(Arg("--updates"));
        var version = Arg("--version");
        var from = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
        var previous = Path.Combine(updates, "previous");
        // Never copy the data folder along, wherever it is (someone may have unpacked Hearth into it).
        var data = Path.GetDirectoryName(updates)!;
        bool InData(string dir) => dir.Equals(data, StringComparison.OrdinalIgnoreCase) || dir.StartsWith(data + '\\', StringComparison.OrdinalIgnoreCase);
        UpdateResult result;
        try
        {
            if (!File.Exists(Path.Combine(to, "Hearth.exe"))) throw new IOException($"{to} isn't a Hearth folder.");
            if (to.Equals(from, StringComparison.OrdinalIgnoreCase)) throw new IOException("The update is already in place.");
            try
            {
                using var old = Process.GetProcessById(int.Parse(Arg("--wait-for")));
                if (!old.WaitForExit(60_000)) throw new IOException("Hearth didn't quit, so the update wasn't installed.");
            }
            catch (ArgumentException) { /* it has already quit */ }

            if (Directory.Exists(previous)) Directory.Delete(previous, true);
            Copy(to, previous, InData);
            var replaced = new List<string>();
            try { Copy(from, to, _ => false, replaced); }
            catch (Exception ex)
            {
                // Put back exactly what was replaced, going on past any file that can't be (so one stuck file can't leave a mix).
                var stuck = Restore(previous, to, replaced);
                throw new IOException(stuck == 0
                    ? $"Some files couldn't be replaced ({ex.Message}), so the version before was put back."
                    : $"Some files couldn't be replaced ({ex.Message}), and {stuck} couldn't be put back. Copy everything in {previous} over {to} to repair Hearth.");
            }
            result = new UpdateResult(true, version, $"Updated to {version}.", DateTimeOffset.Now);
        }
        catch (Exception ex)
        {
            result = new UpdateResult(false, version, $"The update to {version} didn't install: {ex.Message}", DateTimeOffset.Now);
        }
        UpdateService.WriteResult(updates, result);
        var exe = Path.Combine(to, "Hearth.exe");
        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = to });
    }

    /// <summary>Copies a folder's files over another's, trying each file a few times (the old copy may still hold one).</summary>
    /// <param name="done">Gets each file written, in case it has to be put back.</param>
    private static void Copy(string from, string to, Func<string, bool> skip, List<string>? done = null)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(file));
            CopyFile(file, target);
            done?.Add(target);
        }
        foreach (var dir in Directory.EnumerateDirectories(from))
            if (!skip(Path.GetFullPath(dir))) Copy(dir, Path.Combine(to, Path.GetFileName(dir)), skip, done);
    }

    private static void CopyFile(string file, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { File.Copy(file, target, overwrite: true); return; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(500); }
            catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(500); }
        }
    }

    /// <summary>Copies back the saved copy of each replaced file; files the update added are left. Returns how many couldn't be.</summary>
    private static int Restore(string previous, string to, List<string> replaced)
    {
        var stuck = 0;
        foreach (var target in replaced)
        {
            var saved = Path.Combine(previous, Path.GetRelativePath(to, target));
            if (!File.Exists(saved)) continue;
            try { CopyFile(saved, target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stuck++; }
        }
        return stuck;
    }
}
