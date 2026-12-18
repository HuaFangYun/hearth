using System.Runtime.InteropServices;
using Hearth.UI;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Hearth.Computer;
using Hearth.Desktop.Windows;
using Microsoft.Extensions.DependencyInjection;
using Photino.Blazor;

namespace Hearth.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var os = OperatingSystem.IsLinux() ? "Linux" : OperatingSystem.IsWindows() ? "Windows" : "macOS";
        var data = new DefaultAppPaths().DataDirectory;

        // Windows: one Hearth per data folder. Opening it again shows the window of the one that's running.
        SingleInstance? instance = null;
        if (OperatingSystem.IsWindows())
        {
            if (args.Contains("--quit"))
            {
                Environment.ExitCode = SingleInstance.QuitRunning(data, TimeSpan.FromSeconds(20)) ? 0 : 1;
                return;
            }
            instance = SingleInstance.Claim(data);
            if (instance is null) { SingleInstance.ShowRunning(data); return; }
        }

        BackupService.ApplyPendingRestore(data);
        var builder = PhotinoBlazorAppBuilder.CreateDefault(args);
        const int webhookPort = 5299;
        if (OperatingSystem.IsWindows()) builder.Services.AddSingleton<IDesktopShell, WindowsShell>();
        builder.Services.AddHearth(new PlatformInfo($"{os} ({RuntimeInformation.OSArchitecture})", IsMobile: false,
            WebhookBaseUrl: $"http://localhost:{webhookPort}/"));
        builder.Services.AddHearthComputer();
        builder.RootComponents.Add<HearthRoutes>("#app");

        var app = builder.Build();

        // Routines, folder watchers and a localhost-only webhook endpoint run while the app is open.
        app.Services.GetRequiredService<RoutineRunner>().EnsureStarted();
        app.Services.GetRequiredService<WebhookListener>().Start(webhookPort, onNetwork: false);
        var icon = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "hearth.ico" : "hearth.png");
        if (File.Exists(icon)) app.MainWindow.SetIconFile(icon);
        app.MainWindow
            .SetLogVerbosity(0)
            .SetTitle("Hearth")
            .SetSize(1240, 820)
            .SetMinSize(420, 520)
            .SetUseOsDefaultSize(false)
            .Center();

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            app.MainWindow.ShowMessage("Hearth crashed", e.ExceptionObject.ToString());

        if (OperatingSystem.IsWindows())
        {
            using var shell = (WindowsShell)app.Services.GetRequiredService<IDesktopShell>();
            using (instance)
            {
                shell.Start(app.MainWindow, instance!);
                app.Run();
            }
            return;
        }
        app.Run();
    }
}
