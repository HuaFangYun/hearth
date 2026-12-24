using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Hearth.Core.Services;
using Hearth.UI.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Photino.Blazor;
using Photino.NET;
using static Hearth.Desktop.Windows.Native;

namespace Hearth.Desktop.Windows;

/// <summary>
/// The dock at the top middle of the screen (Settings → Desktop app): a second window in the same app, so it shows the
/// same bots, chats and alerts as the main one. It stays above other apps, never appears in the taskbar, and hides while
/// an app or a presentation fills the screen. What's in it is <see cref="Dock"/>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class DockWindow(IServiceProvider services, PhotinoWindow main) : IDisposable
{
    private PhotinoWindow? _window;
    private PhotinoWebViewManager? _web;
    private nint _handle;
    private volatile bool _on, _quitting;
    private bool _shown;
    private DockView _view = DockView.Bar;
    private Timer? _timer;
    private int _ticking;

    /// <summary>The user went to another app.</summary>
    public event Action? LostFocus;

    /// <summary>Shows or hides the dock. The first time makes it.</summary>
    public void Turn(bool on)
    {
        if (_on == on || _quitting) return;
        _on = on;
        main.Invoke(() =>
        {
            try
            {
                if (on && _window is null) Create();
                Place();
            }
            catch { _on = false; } // Hearth works without it
        });
        if (on) _timer ??= new Timer(_ => Tick(), null, 1000, 1000);
        else { _timer?.Dispose(); _timer = null; }
    }

    public void Show(DockView view, bool focus = false) => main.Invoke(() =>
    {
        _view = view;
        Place();
        if (focus && _handle != 0) SetForegroundWindow(_handle);
    });

    /// <summary>On the window thread, as every window has to be.</summary>
    private void Create()
    {
        var front = GetForegroundWindow();
        var window = new PhotinoWindow();
        _web = new PhotinoWebViewManager(window, services, new OwnDispatcher(services.GetRequiredService<Dispatcher>()), services.GetRequiredService<IFileProvider>(),
            services.GetRequiredService<JSComponentConfigurationStore>(), services.GetRequiredService<IOptions<PhotinoBlazorAppConfiguration>>());
        // Made off the screen, then put in place once it's styled.
        window.SetLogVerbosity(0).SetTitle("Hearth dock").SetChromeless(true).SetResizable(false).SetTopMost(true)
            .SetUseOsDefaultSize(false).SetUseOsDefaultLocation(false).SetSize(240, 38).SetLeft(-20000).SetTop(-20000)
            .SetContextMenuEnabled(false);
        window.RegisterCustomSchemeHandler(PhotinoWebViewManager.BlazorAppScheme, (object s, string scheme, string url, out string type) => _web.HandleWebRequest(s, scheme, url, out type));
        // Alt+F4 folds it up; Settings turns it off.
        window.RegisterWindowClosingHandler((_, _) => { if (!_quitting) LostFocus?.Invoke(); return !_quitting; });
        window.RegisterFocusOutHandler((_, _) => _ = Task.Run(async () =>
        {
            await Task.Delay(120); // until the next window is in front
            var next = GetForegroundWindow();
            // Not when it's the dock's own window, such as the one for choosing a file to attach.
            if (next != 0 && GetAncestor(next, GA_ROOTOWNER) != _handle) LostFocus?.Invoke();
        }));
        var web = _web;
        _ = web.Dispatcher.InvokeAsync(() => web.AddRootComponentAsync(typeof(Dock), "#app", ParameterView.Empty));
        web.Navigate("/");
        window.WaitForClose(); // returns at once: the main window's message loop runs this one too
        _window = window;
        _handle = window.WindowHandle;
        SetWindowLongPtrW(_handle, GWL_EXSTYLE, GetWindowLongPtrW(_handle, GWL_EXSTYLE) | (nint)(WS_EX_TOOLWINDOW | WS_EX_TOPMOST));
        // Its shape is set in Place: without Windows 11's own rounded corners and outline.
        var (square, noLine) = (1, unchecked((int)0xFFFFFFFE));
        _ = DwmSetWindowAttribute(_handle, 33, ref square, sizeof(int));
        _ = DwmSetWindowAttribute(_handle, 34, ref noLine, sizeof(int));
        if (front != 0 && front != _handle) SetForegroundWindow(front); // whoever was typing carries on
    }

    /// <summary>Where the dock goes now: against the top edge of the main display, in the middle (below a taskbar that's at the top).</summary>
    private void Place()
    {
        if (_handle == 0) return;
        var monitor = MonitorFromPoint(default, 1);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info)) return;
        if (!_on || ScreenIsTaken(info.Monitor))
        {
            if (_shown) Native.ShowWindow(_handle, SW_HIDE);
            _shown = false;
            return;
        }
        var scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
        // The roundings match .dock in hearth.css.
        var (width, height, round) = _view switch { DockView.Tucked => (48, 5, 4), DockView.Bar => (270, 34, 12), _ => (440, 660, 16) };
        int Real(int size) => (int)Math.Round(size * scale);
        var (w, top) = (Real(width), info.Work.Top);
        var h = Math.Min(Real(height), info.Work.Bottom - top - Real(12));
        var left = info.Work.Left + (info.Work.Right - info.Work.Left - w) / 2;
        if (_shown && GetWindowRect(_handle, out var now) && now.Left == left && now.Top == top && now.Right - now.Left == w && now.Bottom - now.Top == h) return;
        SetWindowPos(_handle, HWND_TOPMOST, left, top, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);
        // Flat against the edge of the screen and rounded below: the rounding at the top is above the window. Windows owns the shape once it's set.
        SetWindowRgn(_handle, CreateRoundRectRgn(0, -2 * Real(round), w + 1, h + 1, 2 * Real(round), 2 * Real(round)), true);
        _shown = true;
    }

    /// <summary>A presentation, a game or a video fills the screen.</summary>
    private bool ScreenIsTaken(RECT screen)
    {
        if (SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4) return true;
        // Windows doesn't report every one, so look at the window in front too: it covers the display and has no title bar.
        var front = GetForegroundWindow();
        if (front == 0 || front == _handle || front == main.WindowHandle || !GetWindowRect(front, out var r)) return false;
        if (r.Left > screen.Left || r.Top > screen.Top || r.Right < screen.Right || r.Bottom < screen.Bottom) return false;
        if ((GetWindowLongPtrW(front, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false; // maximized, with the taskbar set to hide
        var name = new char[64];
        var length = GetClassNameW(front, name, name.Length);
        return new string(name, 0, length) is not ("Progman" or "WorkerW"); // the desktop itself
    }

    /// <summary>Once a second: follows a change of display, scale or taskbar, and makes way for full-screen apps.</summary>
    private void Tick()
    {
        if (!_on || _quitting || Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try { main.Invoke(() => { if (!_quitting) Place(); }); }
        catch { /* closing */ }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }

    /// <summary>Hearth is closing: the dock no longer holds its window open.</summary>
    public void Quit() => _quitting = true;

    public void Dispose()
    {
        _quitting = true;
        _timer?.Dispose();
    }

    /// <summary>
    /// Runs work on the same thread as the main window's. Blazor keeps some of a page's state on its dispatcher (its
    /// sections), so two pages can't share one.
    /// </summary>
    private sealed class OwnDispatcher(Dispatcher main) : Dispatcher
    {
        public override bool CheckAccess() => main.CheckAccess();
        public override Task InvokeAsync(Action work) => main.InvokeAsync(work);
        public override Task InvokeAsync(Func<Task> work) => main.InvokeAsync(work);
        public override Task<T> InvokeAsync<T>(Func<T> work) => main.InvokeAsync(work);
        public override Task<T> InvokeAsync<T>(Func<Task<T>> work) => main.InvokeAsync(work);
    }
}
