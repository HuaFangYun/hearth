using System.Security.Claims;
using Hearth.Core.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Hearth.Web;

/// <summary>
/// Sign-in with Microsoft work accounts (Microsoft Entra ID) for a Hearth web server that other people reach. Set it in
/// appsettings.json under "Hearth:Microsoft", or with Hearth__Microsoft__… environment variables:
/// <list type="bullet">
/// <item>TenantId: your organization's tenant (directory) ID or primary domain. "common", "organizations" and
/// "consumers" aren't accepted, so only your organization's accounts can sign in.</item>
/// <item>ClientId: the app registration's application (client) ID.</item>
/// <item>ClientSecret: a client secret for that app registration.</item>
/// <item>AllowedUsers: with separate accounts off, the sign-in addresses let in, separated by commas. With accounts
/// on, each account is linked to its address in Settings → Accounts instead.</item>
/// <item>PasswordSignIn: false turns Hearth's own passwords off, so Microsoft sign-in is the only way in.</item>
/// </list>
/// Register https://&lt;your Hearth address&gt;/signin-oidc as the app's web redirect URI. A sign-in lasts
/// <see cref="SessionLength"/>; after that the person signs in with Microsoft again.
/// </summary>
public sealed class MicrosoftSignIn
{
    public const string Scheme = "microsoft";
    public const string SessionScheme = "hearth-microsoft";
    public const string CallbackPath = "/signin-oidc";
    public static readonly TimeSpan SessionLength = TimeSpan.FromHours(12);
    private const string NotAllowed = "not-allowed";

    public string Tenant { get; private init; } = "";
    public string ClientId { get; private init; } = "";
    public string ClientSecret { get; private init; } = "";
    /// <summary>With separate accounts off: who may sign in (compared without regard to case).</summary>
    public IReadOnlySet<string> AllowedUsers { get; private init; } = new HashSet<string>();
    public bool PasswordSignIn { get; private init; } = true;

    /// <summary>
    /// The settings, or null when Microsoft sign-in isn't set up. A setup that can't work stops Hearth from starting
    /// rather than leaving the server open.
    /// </summary>
    public static MicrosoftSignIn? From(IConfiguration config)
    {
        var s = config.GetSection("Hearth:Microsoft");
        string Value(string key) => s[key]?.Trim() ?? "";
        var (tenant, clientId, secret) = (Value("TenantId"), Value("ClientId"), Value("ClientSecret"));
        if (tenant.Length == 0 && clientId.Length == 0 && secret.Length == 0) return null;
        if (tenant.Length == 0 || clientId.Length == 0 || secret.Length == 0)
            throw new InvalidOperationException("Microsoft sign-in needs Hearth:Microsoft:TenantId, ClientId and ClientSecret.");
        if (tenant.ToLowerInvariant() is "common" or "organizations" or "consumers")
            throw new InvalidOperationException("Set Hearth:Microsoft:TenantId to your organization's tenant ID or domain, not \"" + tenant + "\", so only your organization can sign in.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(tenant, "^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$"))
            throw new InvalidOperationException("Hearth:Microsoft:TenantId isn't a tenant ID or domain.");
        return new MicrosoftSignIn
        {
            Tenant = tenant,
            ClientId = clientId,
            ClientSecret = secret,
            AllowedUsers = Value("AllowedUsers").Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase),
            PasswordSignIn = !bool.TryParse(Value("PasswordSignIn"), out var passwords) || passwords,
        };
    }

    public void AddTo(IServiceCollection services, AccountStore accounts)
    {
        services.AddAuthentication(o => o.DefaultScheme = SessionScheme)
            .AddCookie(SessionScheme, o =>
            {
                o.Cookie.Name = "hearth_ms";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.ExpireTimeSpan = SessionLength;
                o.SlidingExpiration = false;
                o.LoginPath = "/login";
                o.AccessDeniedPath = "/login";
            })
            .AddOpenIdConnect(Scheme, o =>
            {
                o.Authority = $"https://login.microsoftonline.com/{Uri.EscapeDataString(Tenant)}/v2.0";
                o.ClientId = ClientId;
                o.ClientSecret = ClientSecret;
                o.ResponseType = OpenIdConnectResponseType.Code;
                // The answer comes back as a normal link (not a cross-site form post), so the sign-in cookies can stay Lax.
                o.ResponseMode = OpenIdConnectResponseMode.Query;
                o.UsePkce = true;
                o.CallbackPath = CallbackPath;
                o.SignInScheme = SessionScheme;
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.Scope.Clear();
                foreach (var scope in new[] { "openid", "profile" }) o.Scope.Add(scope);
                o.TokenValidationParameters.NameClaimType = "name";
                o.CorrelationCookie.SameSite = SameSiteMode.Lax;
                o.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.NonceCookie.SameSite = SameSiteMode.Lax;
                o.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.Events.OnTokenValidated = async ctx =>
                {
                    var (allowed, account) = Resolve(ctx.Principal!, accounts);
                    if (!allowed) { ctx.Fail(NotAllowed); return; }
                    // The first sign-in with a linked address ties the account to this Microsoft account.
                    if (account is { MicrosoftObjectId: null } && ObjectId(ctx.Principal!) is { } oid)
                        await accounts.BindMicrosoftAsync(account.Id, oid);
                    ctx.Properties!.IsPersistent = true;
                };
                o.Events.OnRemoteFailure = ctx =>
                {
                    ctx.Response.Redirect(ctx.Failure?.Message == NotAllowed ? "/login?denied=1" : "/login?msfail=1");
                    ctx.HandleResponse();
                    return Task.CompletedTask;
                };
            });
    }

    private static string? ObjectId(ClaimsPrincipal user) => user.FindFirst("oid")?.Value;

    /// <summary>The addresses a Microsoft account signs in with (its user principal name). The optional email claim is
    /// left out on purpose: Microsoft doesn't verify it, so it mustn't decide who gets in.</summary>
    private static List<string> Addresses(ClaimsPrincipal user) =>
        new[] { user.FindFirst("preferred_username")?.Value, user.FindFirst("upn")?.Value }
            .Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Whether a Microsoft sign-in lets someone in, checked at sign-in and again on every request, so removing someone
    /// takes effect straight away. With separate accounts on it also says whose account it is; with them off, who's
    /// allowed comes from <see cref="AllowedUsers"/>.
    /// </summary>
    public (bool Allowed, Account? Account) Resolve(ClaimsPrincipal user, AccountStore accounts)
    {
        if (ObjectId(user) is not { } oid) return (false, null);
        var addresses = Addresses(user);
        if (accounts.Enabled)
        {
            var account = accounts.FindMicrosoft(oid, addresses);
            return (account is not null, account);
        }
        return (addresses.Any(AllowedUsers.Contains), null);
    }
}
