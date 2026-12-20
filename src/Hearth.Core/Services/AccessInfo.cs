namespace Hearth.Core.Services;

/// <summary>Provided by the web host so the UI can explain how to reach Hearth from a phone.</summary>
public interface IAccessInfo
{
    IReadOnlyList<string> ListenUrls { get; }
    bool PasswordSet { get; }
    /// <summary>Visitors have to sign in: a password is set, separate accounts are on, or Microsoft sign-in is set up.</summary>
    bool SignInRequired => PasswordSet;
    /// <summary>Sign-in with Microsoft work accounts (Entra ID) is set up on this server.</summary>
    bool MicrosoftSignIn => false;
    /// <summary>Hearth's own passwords work. Off when the server allows only Microsoft sign-in.</summary>
    bool PasswordSignIn => true;
}
