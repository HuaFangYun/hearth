using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Hearth.Computer.Desktop;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Microsoft.Win32;
using Photino.NET;
using static Hearth.Desktop.Windows.Native;

namespace Hearth.Desktop.Windows;

/// <summary>
/// The flame by the clock: it keeps Hearth running when the window is closed, holds the shortcut that asks about part
/// of the screen from any app, and shows alerts while the window is out of sight. It has its own thread and message
/// loop, so it stays responsive while the window is busy.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsShell(SettingsStore settings, PushNotifier alerts, ConversationStore conversations, IAppPaths paths,
    IServiceProvider services)
    : IDesktopShell, IDisposable
{
    /// <summary>Alerts worth interrupting for. Finished routines and the weekly recap wait in Hearth.</summary>
    private static readonly HashSet<string> AlertKinds = ["approvals", "problems", "tasks", "followups", "heartbeat"];
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private const uint TrayMessage = WM_APP + 1, RunMessage = WM_APP + 2;
    private const int HotkeyId = 1, AskTimer = 1;
    private const int MenuOpen = 1, MenuAsk = 2, MenuQuit = 3, MenuDock = 4;

    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _work = new();
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private WndProc? _proc; // kept: Windows calls it for as long as the window lives
    private nint _tray, _main, _icon;
    private uint _taskbarCreated;
    private volatile bool _iconShown, _quitting;
    private volatile DesktopAppSettings _now = new();
    private string? _registered;
    private DockWindow? _dock;
    private ScreenPicture? _picture;
    /// <summary>The chat the last alert was about, opened when it's clicked.</summary>
    private volatile string? _alertChat;

    public bool Available => true;
    public string? ShortcutProblem { get; private set; }
    public event Action? Changed;
    public event Action? PictureReady;
    public event Action<string>? OpenPage;
    public event Action<DockView>? DockAsked;

    public void SetDock(DockView view) => _dock?.Show(view);

    public void ShowPage(string page)
    {
        OpenPage?.Invoke(page);
        Run(ShowWindow);
    }

    public ScreenPicture? TakePicture() => Interlocked.Exchange(ref _picture, null);
    public void AskAboutScreen() => Run(Pick);

    /// <summary>
    /// Adds the icon and shortcut to <paramref name="window"/>, before it opens. <paramref name="background"/>: started at
    /// sign-in, so the window stays out of sight (behind the icon) until it's wanted.
    /// </summary>
    public void Start(PhotinoWindow window, SingleInstance instance, bool background)
    {
        _now = Task.Run(settings.GetAsync).GetAwaiter().GetResult().Desktop;
        background &= _now.KeepRunning;
        if (background) window.SetMinimized(true);
        window.RegisterWindowCreatedHandler((_, _) =>
        {
            _main = window.WindowHandle;
            if (background && _iconShown) Native.ShowWindow(_main, SW_HIDE);
            _dock = new DockWindow(services, window);
            _dock.LostFocus += () => DockAsked?.Invoke(DockView.Bar);
            // From another thread: the dock is made once the window's own loop is running.
            if (_now.Dock) _ = Task.Run(() => _dock.Turn(true));
        });
        window.RegisterWindowClosingHandler((_, _) => StayBehindIcon());
        instance.Listen(() => Run(ShowWindow), Quit);
        settings.Changed += OnSettingsChanged;
        alerts.Alerted += OnAlert;

        _thread = new Thread(Loop) { IsBackground = true, Name = "Hearth tray icon" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Closing the window: true keeps it, hidden behind the icon.</summary>
    private bool StayBehindIcon()
    {
        // Without its icon there'd be no way back to the window, so then it just closes.
        if (_quitting || !_iconShown || !_now.KeepRunning) { _dock?.Quit(); return false; }
        Native.ShowWindow(_main, SW_HIDE);
        if (!_now.KeepRunningExplained)
        {
            Run(() => Say("Hearth is still running", "Routines and replies carry on. To quit, right-click the flame by the clock."));
            _ = Task.Run(async () =>
            {
                var s = await settings.GetAsync();
                s.Desktop.KeepRunningExplained = true;
                await settings.SaveAsync(s);
            });
        }
        return true;
    }

    /// <summary>An alert, shown by the clock while the window is closed or behind other apps.</summary>
    private void OnAlert(HearthAlert alert)
    {
        if (!_now.Alerts || !AlertKinds.Contains(alert.Kind) || _main == 0) return;
        if (Native.IsWindowVisible(_main) && !IsIconic(_main) && GetForegroundWindow() == _main) return; // it's in front of the user
        _ = Task.Run(async () =>
        {
            var text = alert.Detail;
            // Notifications can show on the lock screen: what a private chat says stays in Hearth.
            if (alert.ConversationId is not null && OutlookPrivacy(await settings.GetAsync(), await conversations.GetAsync(alert.ConversationId)))
                text = "Open Hearth to see more.";
            Run(() => Say(Clip(alert.Title, 63), Clip(text.Length > 0 ? text : "Open Hearth to see more.", 255), alert.ConversationId));
        });
    }

    private static bool OutlookPrivacy(AppSettings s, Conversation? c) => Core.Services.Mail.OutlookPrivacy.KeepsLocal(s, c);
    private static string Clip(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private void OnSettingsChanged() => _ = Task.Run(async () =>
    {
        _now = (await settings.GetAsync()).Desktop;
        Run(ApplyShortcut);
        _dock?.Turn(_now.Dock);
    });

    // ------------------------------------------------------------------ the tray thread

    private void Loop()
    {
        try
        {
            UseRealPixels();
            _proc = Handle;
            RegisterClass("HearthTray", _proc);
            _tray = CreateWindowExW(WS_EX_TOOLWINDOW, "HearthTray", "Hearth", WS_POPUP, 0, 0, 0, 0, 0, 0, 0, 0);
            _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            AddIcon();
            ApplyShortcut();
        }
        catch { /* Hearth works without the icon: closing the window then closes it */ }
        finally { _ready.Set(); }
        if (_tray == 0) return;
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    /// <summary>Runs <paramref name="action"/> on the tray thread.</summary>
    private void Run(Action action)
    {
        if (_tray == 0) return;
        _work.Enqueue(action);
        PostMessageW(_tray, RunMessage, 0, 0);
    }

    private nint Handle(nint hwnd, uint msg, nint w, nint l)
    {
        try
        {
            switch (msg)
            {
                case RunMessage:
                    while (_work.TryDequeue(out var action)) action();
                    return 0;
                case WM_HOTKEY: Pick(); return 0;
                case WM_TIMER when w == AskTimer:
                    KillTimer(hwnd, AskTimer);
                    Pick();
                    return 0;
                case TrayMessage:
                    switch ((uint)(l & 0xFFFF))
                    {
                        case NIN_SELECT or NIN_KEYSELECT: ShowWindow(); break;
                        case NIN_BALLOONUSERCLICK:
                            ShowWindow();
                            if (_alertChat is { } chat) OpenPage?.Invoke($"c/{chat}");
                            break;
                        case WM_CONTEXTMENU: Menu(Native.Coordinates(w)); break;
                    }
                    return 0;
                case WM_CLOSE:
                    UnregisterHotKey(hwnd, HotkeyId);
                    var data = Icon(0);
                    Shell_NotifyIconW(NIM_DELETE, ref data);
                    if (_icon != 0) DestroyIcon(_icon);
                    DestroyWindow(hwnd);
                    return 0;
                case WM_DESTROY: PostQuitMessage(0); return 0;
                case var m when m == _taskbarCreated && m != 0: AddIcon(); return 0; // Explorer restarted
            }
        }
        catch { return 0; } // an exception here would end the process
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private NOTIFYICONDATA Icon(uint flags) => new()
    {
        Size = Marshal.SizeOf<NOTIFYICONDATA>(), Hwnd = _tray, Id = 1, Flags = flags, CallbackMessage = TrayMessage, Icon = _icon,
        Tip = "Hearth", Info = "", InfoTitle = "", Version = 4,
    };

    private void AddIcon()
    {
        if (_icon == 0)
            _icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "hearth.ico"), 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        var data = Icon(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        _iconShown = _icon != 0 && Shell_NotifyIconW(NIM_ADD, ref data);
        if (_iconShown) Shell_NotifyIconW(NIM_SETVERSION, ref data);
    }

    /// <summary>A short message from the icon. Clicking it opens <paramref name="chat"/>, if there is one.</summary>
    private void Say(string title, string text, string? chat = null)
    {
        _alertChat = chat;
        var data = Icon(NIF_INFO);
        (data.InfoTitle, data.Info, data.InfoFlags) = (title, text, NIIF_USER);
        Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    private void Menu((int x, int y) at)
    {
        var menu = CreatePopupMenu();
        try
        {
            AppendMenuW(menu, 0, MenuOpen, "&Open Hearth");
            AppendMenuW(menu, 0, MenuAsk, "&Ask about the screen" + (_registered is null ? "" : "\t" + _registered));
            if (_now.Dock) AppendMenuW(menu, 0, MenuDock, "Open the &dock");
            AppendMenuW(menu, 0x800, 0, null);
            AppendMenuW(menu, 0, MenuQuit, "&Quit Hearth");
            SetMenuDefaultItem(menu, MenuOpen, 0);
            SetForegroundWindow(_tray); // so a click elsewhere closes the menu
            var picked = TrackPopupMenuEx(menu, 0x100 | 0x2, at.x, at.y, _tray, 0); // returns the choice; either button picks
            PostMessageW(_tray, WM_NULL, 0, 0);
            if (picked == MenuOpen) ShowWindow();
            else if (picked == MenuAsk) SetTimer(_tray, AskTimer, 250, 0); // once the menu has faded from the screen
            else if (picked == MenuDock) { DockAsked?.Invoke(DockView.Open); _dock?.Show(DockView.Open, focus: true); }
            else if (picked == MenuQuit) Quit();
        }
        finally { DestroyMenu(menu); }
    }

    private void ShowWindow()
    {
        if (_main == 0) return;
        Native.ShowWindow(_main, IsIconic(_main) ? SW_RESTORE : SW_SHOW);
        SetForegroundWindow(_main);
    }

    public void Quit()
    {
        _quitting = true;
        PostMessageW(_main, WM_CLOSE, 0, 0);
    }

    // ------------------------------------------------------------------ asking about the screen

    private void ApplyShortcut()
    {
        var wanted = _now.AskAboutScreen ? _now.Shortcut : null;
        if (wanted == _registered && ShortcutProblem is null) return;
        if (_registered is not null) UnregisterHotKey(_tray, HotkeyId);
        _registered = null;
        var problem = wanted is null ? null : Register(wanted);
        if (wanted is not null && problem is null) _registered = wanted;
        ShortcutProblem = problem;
        Changed?.Invoke();
    }

    private string? Register(string shortcut)
    {
        try
        {
            var (mods, key) = DesktopBackends.ParseCombo(shortcut);
            var flags = mods.Aggregate(0x4000u, (f, m) => f | m switch { "alt" => 0x1u, "ctrl" => 0x2u, "shift" => 0x4u, _ => 0x8u }); // 0x4000: once per press
            if (RegisterHotKey(_tray, HotkeyId, flags, DesktopBackends.WindowsKeyCode(key))) return null;
            return Marshal.GetLastWin32Error() == ERROR_HOTKEY_ALREADY_REGISTERED
                ? $"Another app already uses {shortcut}. Choose a different shortcut."
                : $"Windows doesn't allow {shortcut} as a shortcut. Choose a different one.";
        }
        catch (ArgumentException) { return $"{shortcut} isn't a shortcut Hearth can use. Choose a different one."; }
    }

    private void Pick()
    {
        try { ScreenPicker.Open(Picked); }
        catch { Say("Couldn't read the screen", "Try again in a moment."); } // e.g. the screen is locked
    }

    private void Picked(Bitmap? part)
    {
        if (part is null) return;
        _ = Task.Run(() =>
        {
            try
            {
                using (part) _picture = ScreenPicker.ToPicture(part);
                PictureReady?.Invoke();
                Run(ShowWindow);
            }
            catch { Run(() => Say("Couldn't use that picture", "Try again in a moment.")); }
        });
    }

    // ------------------------------------------------------------------ starting at sign-in

    /// <summary>The name in the Run key: one per data folder, as each folder has its own Hearth.</summary>
    private string RunName => OwnDataFolder ? $"Hearth ({Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.DataDirectory)))})" : "Hearth";

    /// <summary>Started with a data folder other than the usual one (HEARTH_DATA_DIR or --data-dir).</summary>
    private static bool OwnDataFolder => LegacyNames.Env("DATA_DIR") is { Length: > 0 };

    public bool? StartsAtSignIn
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(RunName) is string command && command.Contains(Environment.ProcessPath ?? "Hearth.exe", StringComparison.OrdinalIgnoreCase);
            }
            catch { return null; }
        }
    }

    public string? SetStartAtSignIn(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!on) { key.DeleteValue(RunName, throwOnMissingValue: false); return null; }
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Hearth couldn't find its own program file.");
            var command = $"\"{exe}\" --background";
            if (OwnDataFolder) command += $" --data-dir \"{Path.GetFullPath(paths.DataDirectory)}\"";
            key.SetValue(RunName, command);
            return null;
        }
        catch (Exception ex) { return "Windows didn't allow that: " + ex.Message; }
    }

    public void Dispose()
    {
        _dock?.Dispose();
        alerts.Alerted -= OnAlert;
        settings.Changed -= OnSettingsChanged;
        if (_tray != 0) PostMessageW(_tray, WM_CLOSE, 0, 0); // takes the icon away
        _thread?.Join(TimeSpan.FromSeconds(2));
    }
}
