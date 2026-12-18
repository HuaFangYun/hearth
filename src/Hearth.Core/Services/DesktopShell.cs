namespace Hearth.Core.Services;

/// <summary>Part of the screen the user picked to ask about.</summary>
/// <param name="Jpeg">Sized for a model.</param>
/// <param name="FullSize">A PNG at full size, for reading small text on this computer (<see cref="Ocr"/>).</param>
public sealed record ScreenPicture(string FileName, byte[] Jpeg, byte[] FullSize);

/// <summary>
/// What the desktop app adds around its window: an icon by the clock that keeps Hearth running when the window is
/// closed, and a shortcut that works in any app to ask about part of the screen. Only the Windows desktop app has one;
/// everywhere else it's <see cref="NoDesktopShell"/>.
/// </summary>
public interface IDesktopShell
{
    bool Available { get; }

    /// <summary>Why the shortcut doesn't work right now (another app uses it); null when it does or it's off.</summary>
    string? ShortcutProblem { get; }

    /// <summary><see cref="ShortcutProblem"/> changed.</summary>
    event Action? Changed;

    /// <summary>The user picked part of the screen; the UI collects it with <see cref="TakePicture"/>.</summary>
    event Action? PictureReady;

    /// <summary>The picture waiting to go in a message, if any. It's handed out once.</summary>
    ScreenPicture? TakePicture();

    /// <summary>Lets the user pick part of the screen now, as the shortcut does.</summary>
    void AskAboutScreen();

    /// <summary>The user clicked an alert by the clock about this chat: show it.</summary>
    event Action<string>? OpenChat;

    /// <summary>Whether Hearth starts when the user signs in to the computer; null where that can't be set.</summary>
    bool? StartsAtSignIn { get; }

    /// <summary>Turns starting at sign-in on or off. Returns the problem, or null.</summary>
    string? SetStartAtSignIn(bool on);

    /// <summary>Quits Hearth (to install an update), even when closing the window would only hide it.</summary>
    void Quit();
}

public sealed class NoDesktopShell : IDesktopShell
{
    public bool Available => false;
    public string? ShortcutProblem => null;
    public event Action? Changed { add { } remove { } }
    public event Action? PictureReady { add { } remove { } }
    public ScreenPicture? TakePicture() => null;
    public void AskAboutScreen() { }
    public event Action<string>? OpenChat { add { } remove { } }
    public bool? StartsAtSignIn => null;
    public string? SetStartAtSignIn(bool on) => "Not available here.";
    public void Quit() { }
}
