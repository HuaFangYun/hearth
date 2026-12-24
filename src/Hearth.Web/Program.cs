using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Security.Cryptography;
using System.Text;
using Hearth.UI;
using Hearth.Core.Llm;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Hearth.Computer;
using Hearth.Web.Components;
using Microsoft.Extensions.Hosting.WindowsServices;

// `Hearth.Web --install-browser` downloads Chromium (+ its Linux libraries) for the bot computer and exits.
// Used when building the Docker image.
if (args.Contains("--install-browser"))
    return Microsoft.Playwright.Program.Main(["install", "--with-deps", "chromium"]);

// A restore staged on the Backup page is applied before anything opens the data folder.
BackupService.ApplyPendingRestore(new DefaultAppPaths().DataDirectory);

// As a Windows service (scripts/install-service-windows.ps1 -Service), Windows starts Hearth in its own folder, so the
// app's folder has to be named. AddWindowsService does nothing when Hearth isn't run as a service.
var isWindowsService = WindowsServiceHelpers.IsWindowsService();
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService ? AppContext.BaseDirectory : null,
});
builder.Services.AddWindowsService(o => o.ServiceName = "Hearth");
if (OperatingSystem.IsWindows() && isWindowsService)
    builder.Services.Configure<Microsoft.Extensions.Logging.EventLog.EventLogSettings>(o => { if (OperatingSystem.IsWindows()) o.SourceName = "Hearth"; });
// HEARTH_CONFIG: a JSON file with settings, for ones that shouldn't be where every user of the computer can read them
// (the password). Environment variables and the command line still win.
if (LegacyNames.Env("CONFIG") is { Length: > 0 } configFile)
    builder.Configuration.AddJsonFile(Path.GetFullPath(configFile), optional: false).AddEnvironmentVariables().AddCommandLine(args);
// HttpClient's request logs include full URLs — Telegram puts the bot token in the URL — so keep them out of logs.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

// A phone puts the tab to sleep when you switch apps; the page then has to rejoin its session. The default gives it 3
// minutes before it has to reload (losing what's on screen); chats keep running either way, so allow a longer break.
builder.Services.AddRazorComponents().AddInteractiveServerComponents(o =>
{
    o.DisconnectedCircuitRetentionPeriod = TimeSpan.FromMinutes(30);
    o.DisconnectedCircuitMaxRetained = 50;
});
// Allow larger uploads (documents, images) over the SignalR circuit.
builder.Services.AddSignalR(o => o.MaximumReceiveMessageSize = 4 * 1024 * 1024);
// Python and stdio MCP servers would let anyone who can open the page run code on this server,
// so they're off unless you opt in: "Hearth": { "AllowLocalProcesses": true } in appsettings.json.
// Settings keys are "Hearth:…"; the old "Locus:…" keys (from before the rename) still work.
string? Setting(IConfiguration c, string key) => c["Hearth:" + key] ?? c[LegacyNames.OldName + ":" + key];
var allowProcesses = bool.TryParse(Setting(builder.Configuration, "AllowLocalProcesses"), out var allow) && allow;
var passwordSet = !string.IsNullOrEmpty(Setting(builder.Configuration, "Password"));
var accountStore = new AccountStore(new DefaultAppPaths().DataDirectory);
// Optional sign-in with Microsoft work accounts (Entra ID): "Hearth:Microsoft" settings, see MicrosoftSignIn.
var microsoft = Hearth.Web.MicrosoftSignIn.From(builder.Configuration);
microsoft?.AddTo(builder.Services, accountStore);
// Optional single sign-on through another OpenID Connect provider: "Hearth:Oidc" settings, see HearthSso.
var sso = Hearth.Web.HearthSso.FromConfiguration(builder.Configuration);
sso?.AddTo(builder.Services);
// Everything Hearth is, for one account (each account gets its own set; see AccountHosts).
// computerAccess: for someone other than the owner, whether the owner lets them use this computer (asked each time).
void ConfigureAccount(IServiceCollection s, Func<bool>? computerAccess)
{
    s.AddHearth(new PlatformInfo("Web server", IsMobile: false, CanRunProcesses: allowProcesses, WebhookBaseUrl: "") { ComputerAccess = computerAccess });
    s.AddHearthComputer(); // the bots' browser; only usable when AllowLocalProcesses is on
    s.Replace(Microsoft.Extensions.DependencyInjection.ServiceDescriptor.Singleton<IAppRestarter, WebRestarter>());
    s.AddSingleton<IAccessInfo>(sp => new ServerAccessInfo(sp.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>(), passwordSet, () => accountStore.Enabled,
        microsoft is not null, microsoft?.PasswordSignIn ?? true, sso is not null));
}
ConfigureAccount(builder.Services, null);
// The app's Hearth services forward to the signed-in account's own set (the owner's when accounts are off).
Hearth.Web.AccountHosts.ForwardToAccounts(builder.Services);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton(accountStore);
builder.Services.AddSingleton(sp => new Hearth.Web.AccountHosts(sp, sp.GetRequiredService<AccountStore>(), ConfigureAccount));
builder.Services.AddScoped<Hearth.Web.CurrentAccount>();
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<Hearth.Web.CurrentAccount>());

var app = builder.Build();
// Behind "tailscale serve" or another HTTPS proxy: honor its X-Forwarded-* headers. Proxies on this computer are trusted;
// Hearth:TrustedProxies names others (needed in Docker, where a proxy is never on "this computer").
app.UseForwardedHeaders(Hearth.Web.TrustedProxies.Options(Setting(app.Configuration, "TrustedProxies"), inContainer: File.Exists("/.dockerenv")
    || app.Configuration["DOTNET_RUNNING_IN_CONTAINER"] == "true"));

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error", createScopeForErrors: true);

// Sign-in. With separate accounts on (Settings → Accounts), each person signs in with their name and password and
// sees only their own Hearth. Otherwise an optional single password (Hearth:Password / Hearth__Password env var),
// strongly recommended whenever Hearth is reachable from other machines. Microsoft sign-in (Entra ID) and single
// sign-on (Hearth:Oidc), when set up, work alongside either, or alone with Hearth:Microsoft:PasswordSignIn = false.
// Webhooks keep their own per-routine tokens, the API its key, Twilio its signatures; /health stays open.
var password = Setting(app.Configuration, "Password");
var accounts = app.Services.GetRequiredService<AccountStore>();
var passwordsOn = microsoft?.PasswordSignIn ?? true;
var cookieValue = string.IsNullOrEmpty(password) ? "" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("hearth-session:" + password)));
// On the computer running Hearth, sign-in is skipped and the owner's Hearth opens; phones and other computers still sign
// in. Hearth:SignInOnThisComputer = true asks there too (for a computer several people use). See LocalRequest.
var skipOnThisComputer = !(bool.TryParse(Setting(app.Configuration, "SignInOnThisComputer"), out var askHere) && askHere);
if (microsoft is not null || sso is not null)
    app.UseAuthentication(); // answers Microsoft's redirect back to /signin-oidc and single sign-on's under /login/sso
if (microsoft is not null)
{
    if (!accounts.Enabled && microsoft.AllowedUsers.Count == 0)
        app.Logger.LogWarning("Microsoft sign-in is set up, but separate accounts are off and Hearth:Microsoft:AllowedUsers is empty, so nobody can sign in with Microsoft yet.");
    if (!microsoft.PasswordSignIn && accounts.Enabled && accounts.Owner is { MicrosoftUser: null })
        app.Logger.LogWarning("Hearth:Microsoft:PasswordSignIn is false, but the owner account has no Microsoft sign-in linked, so the owner can't sign in. Link one in Settings → Accounts first, or turn passwords back on.");
}
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    var open = path.StartsWith("/login") || path == "/health" || path.StartsWith("/hooks/") || path.StartsWith("/v1/") || path.StartsWith("/phone/")
        || path == "/favicon.ico" || path is "/manifest.webmanifest" or "/sw.js" or "/apple-touch-icon.png" || path.StartsWith("/icon-");
    var signedIn = false;
    // Microsoft sign-in: checked against the accounts (or the allowed list) on every request, so removing someone
    // takes effect straight away.
    if (microsoft is not null && (await ctx.AuthenticateAsync(Hearth.Web.MicrosoftSignIn.SessionScheme)).Principal is { } msUser)
    {
        var (ok, who) = microsoft.Resolve(msUser, accounts);
        if (ok)
        {
            signedIn = true;
            if (who is not null) ctx.User = Hearth.Web.CurrentAccount.Principal(who);
        }
    }
    // Hearth's own account cookie, set by a password sign-in or by single sign-on (Hearth:Oidc).
    if (!signedIn && accounts.Enabled && (passwordsOn || sso is not null))
    {
        if (accounts.FromCookie(ctx.Request.Cookies["hearth_user"]) is { } who)
        {
            ctx.User = Hearth.Web.CurrentAccount.Principal(who);
            signedIn = true;
        }
    }
    else if (!signedIn && passwordsOn && password is { Length: > 0 })
        signedIn = ctx.Request.Cookies.TryGetValue("hearth_auth", out var c)
                   && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(c), Encoding.UTF8.GetBytes(cookieValue));
    // The computer running Hearth: no sign-in needed (as the owner, when there are separate accounts).
    var here = !signedIn && skipOnThisComputer && Hearth.Web.LocalRequest.IsThisComputer(ctx);
    if (here && accounts.Enabled && accounts.Owner is { } owner) ctx.User = Hearth.Web.CurrentAccount.Principal(owner);
    // With single sign-on, nobody gets in before the owner has signed in (the sign-in pages stay open).
    var noSignIn = !accounts.Enabled && password is not { Length: > 0 } && microsoft is null && sso is null;
    if (open || signedIn || here || noSignIn) { await next(); return; }
    if (HttpMethods.IsGet(ctx.Request.Method) && !path.StartsWith("/_")) ctx.Response.Redirect("/login");
    else ctx.Response.StatusCode = 401;
});
app.MapGet("/login", (HttpRequest req) => accounts.Enabled || password is { Length: > 0 } || microsoft is not null || sso is not null
    ? Results.Content(LoginPage(new(req.Query.ContainsKey("wrong"), accounts.Enabled, req.Query.ContainsKey("wait"),
        Passwords: passwordsOn && (accounts.Enabled || password is { Length: > 0 }), Microsoft: microsoft is not null,
        Denied: req.Query.ContainsKey("denied"), MicrosoftFailed: req.Query.ContainsKey("msfail"), SsoButton: sso?.LoginButton(),
        ThisComputer: skipOnThisComputer && Hearth.Web.LocalRequest.IsThisComputer(req.HttpContext))), "text/html")
    : Results.Redirect("/"));
app.MapGet("/login/microsoft", (HttpContext ctx) => microsoft is null
    ? Results.Redirect("/login")
    : Results.Challenge(new Microsoft.AspNetCore.Authentication.AuthenticationProperties { RedirectUri = "/" }, [Hearth.Web.MicrosoftSignIn.Scheme]));
var loginGuard = new Hearth.Core.Services.Phone.LoginGuard();
app.MapPost("/login", async (HttpContext ctx) =>
{
    if (!passwordsOn) return Results.Redirect("/login");
    var form = await ctx.Request.ReadFormAsync();
    await Task.Delay(400); // slow down guessing
    // Too many wrong passwords from one address: refused there for a while (matters once there's a public link).
    var from = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    if (!loginGuard.Allowed(from)) return Results.Redirect("/login?wait=1");
    var cookie = new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = ctx.Request.IsHttps, MaxAge = TimeSpan.FromDays(30) };
    if (accounts.Enabled)
    {
        if (accounts.Verify(form["name"].ToString(), form["password"].ToString()) is not { } who) { loginGuard.Failed(from); return Results.Redirect("/login?wrong=1"); }
        loginGuard.Succeeded(from);
        ctx.Response.Cookies.Append("hearth_user", accounts.CookieFor(who), cookie);
        return Results.Redirect("/");
    }
    if (password is not { Length: > 0 }) return Results.Redirect("/");
    if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(form["password"].ToString()), Encoding.UTF8.GetBytes(password)))
    {
        loginGuard.Failed(from);
        return Results.Redirect("/login?wrong=1");
    }
    loginGuard.Succeeded(from);
    ctx.Response.Cookies.Append("hearth_auth", cookieValue, cookie);
    return Results.Redirect("/");
}).DisableAntiforgery();
sso?.MapEndpoints(app, accounts);
app.MapGet("/signout", async (HttpContext ctx) =>
{
    ctx.Response.Cookies.Delete("hearth_user");
    ctx.Response.Cookies.Delete("hearth_auth");
    if (microsoft is not null) await ctx.SignOutAsync(Hearth.Web.MicrosoftSignIn.SessionScheme);
    return Results.Redirect("/login");
});

app.UseAntiforgery();
app.MapStaticAssets();

// Health check for Docker, uptime monitors and the service scripts.
app.MapGet("/health", async (SettingsStore settings, ILlmClientFactory factory, HealthMonitor health) =>
{
    var s = await settings.GetAsync();
    return Results.Ok(new
    {
        status = "ok",
        modelServer = s.ActiveProvider.Name,
        modelServerUp = health.ModelServerUp,
        lastCheck = health.LastCheck,
    });
});

// OpenAI-compatible API: other apps, scripts and the editor bridge talk to Hearth and its bots.
// Off until turned on in Settings → API and webhooks, and every call needs the API key.
app.MapGet("/v1/models", async (HttpRequest req, SettingsStore settings, OpenAiApi api) =>
{
    if (!(await settings.GetAsync()).Api.Accepts(req.Headers.Authorization)) return ApiError(401, "Missing or wrong API key.");
    var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    return Results.Json(new
    {
        @object = "list",
        data = (await api.ModelsAsync()).Select(m => new { id = m.id, @object = "model", created, owned_by = "hearth", description = m.description }),
    });
});

app.MapPost("/v1/chat/completions", async (HttpContext ctx, SettingsStore settings, OpenAiApi api) =>
{
    if (!(await settings.GetAsync()).Api.Accepts(ctx.Request.Headers.Authorization)) { await ApiError(401, "Missing or wrong API key.").ExecuteAsync(ctx); return; }
    System.Text.Json.Nodes.JsonObject body;
    try { body = (await System.Text.Json.Nodes.JsonNode.ParseAsync(ctx.Request.Body) as System.Text.Json.Nodes.JsonObject) ?? throw new FormatException(); }
    catch { await ApiError(400, "Send a JSON body.").ExecuteAsync(ctx); return; }
    var model = body["model"]?.ToString() ?? OpenAiApi.PlainModel;
    var messages = (body["messages"] as System.Text.Json.Nodes.JsonArray ?? []).OfType<System.Text.Json.Nodes.JsonObject>()
        .Select(m => new ApiMessage(m["role"]?.ToString() ?? "user", ContentText(m["content"]))).ToList();
    var stream = body["stream"]?.GetValue<bool>() == true;
    var id = "chatcmpl-" + Guid.NewGuid().ToString("N")[..24];
    var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    try
    {
        if (!stream)
        {
            var text = await api.CompleteAsync(model, messages, null, ctx.RequestAborted);
            await Results.Json(new
            {
                id, @object = "chat.completion", created, model,
                choices = new[] { new { index = 0, message = new { role = "assistant", content = text }, finish_reason = "stop" } },
                usage = new { prompt_tokens = 0, completion_tokens = 0, total_tokens = 0 },
            }).ExecuteAsync(ctx);
            return;
        }
        ctx.Response.ContentType = "text/event-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        async Task Send(object chunk)
        {
            await ctx.Response.WriteAsync("data: " + System.Text.Json.JsonSerializer.Serialize(chunk) + "\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        await Send(new { id, @object = "chat.completion.chunk", created, model, choices = new[] { new { index = 0, delta = new { role = "assistant", content = "" }, finish_reason = (string?)null } } });
        await api.CompleteAsync(model, messages, delta =>
            Send(new { id, @object = "chat.completion.chunk", created, model, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = delta }, finish_reason = (string?)null } } }),
            ctx.RequestAborted);
        await Send(new { id, @object = "chat.completion.chunk", created, model, choices = new[] { new { index = 0, delta = new { role = (string?)null, content = (string?)null }, finish_reason = "stop" } } });
        await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
    }
    catch (KeyNotFoundException ex) { if (!ctx.Response.HasStarted) await ApiError(404, ex.Message).ExecuteAsync(ctx); }
    catch (ArgumentException ex) { if (!ctx.Response.HasStarted) await ApiError(400, ex.Message).ExecuteAsync(ctx); }
    catch (OperationCanceledException) { }
    catch (Exception ex) { if (!ctx.Response.HasStarted) await ApiError(500, ex.Message).ExecuteAsync(ctx); }
}).DisableAntiforgery();

// Webhook triggers for bot routines: POST /hooks/{routineId}?token=SECRET (or X-Hearth-Token header).
app.MapPost("/hooks/{routineId}", async (string routineId, HttpRequest req, RoutineRunner runner) =>
{
    if (req.ContentLength > 1_000_000) return Results.StatusCode(413);
    using var reader = new StreamReader(req.Body);
    var body = await reader.ReadToEndAsync();
    var token = req.Query["token"].FirstOrDefault() ?? req.Headers["X-Hearth-Token"].FirstOrDefault();
    return await runner.HandleWebhookAsync(routineId, token, body, req.ContentType, req.Headers.UserAgent.ToString()) switch
    {
        RoutineRunner.WebhookResult.Accepted => Results.Accepted(),
        RoutineRunner.WebhookResult.Forbidden => Results.StatusCode(403),
        RoutineRunner.WebhookResult.Disabled => Results.Conflict("Routine is turned off."),
        _ => Results.NotFound(),
    };
}).DisableAntiforgery();

// Phone calls (Twilio ConversationRelay). Twilio signs every request with the account's auth token; unsigned or
// wrongly signed requests get 403.
app.UseWebSockets();
static async Task<Dictionary<string, string>> TwilioForm(HttpRequest req) =>
    req.HasFormContentType ? (await req.ReadFormAsync()).ToDictionary(f => f.Key, f => f.Value.ToString()) : [];
app.MapPost(Hearth.Core.Services.Phone.PhoneService.IncomingPath, async (HttpRequest req, Hearth.Core.Services.Phone.PhoneService phone) =>
{
    var form = await TwilioForm(req);
    if (!await phone.IsFromTwilioAsync(req.Path, req.QueryString.Value ?? "", form, req.Headers["X-Twilio-Signature"])) return Results.StatusCode(403);
    return Results.Content(await phone.IncomingAsync(form), "text/xml");
}).DisableAntiforgery();
app.MapPost(Hearth.Core.Services.Phone.PhoneService.StatusPath, async (HttpRequest req, Hearth.Core.Services.Phone.PhoneService phone) =>
{
    var form = await TwilioForm(req);
    if (!await phone.IsFromTwilioAsync(req.Path, req.QueryString.Value ?? "", form, req.Headers["X-Twilio-Signature"])) return Results.StatusCode(403);
    await phone.StatusAsync(form);
    return Results.NoContent();
}).DisableAntiforgery();
app.MapPost(Hearth.Core.Services.Phone.PhoneService.EndedPath, async (HttpRequest req, Hearth.Core.Services.Phone.PhoneService phone) =>
{
    var form = await TwilioForm(req);
    if (!await phone.IsFromTwilioAsync(req.Path, req.QueryString.Value ?? "", form, req.Headers["X-Twilio-Signature"])) return Results.StatusCode(403);
    return Results.Content(Hearth.Core.Services.Phone.Twilio.Empty, "text/xml"); // relay finished: hang up
}).DisableAntiforgery();
app.Map(Hearth.Core.Services.Phone.PhoneService.RelayPath, async (HttpContext ctx, Hearth.Core.Services.Phone.PhoneService phone) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    if (!await phone.IsRelayFromTwilioAsync(ctx.Request.QueryString.Value ?? "", ctx.Request.Headers["X-Twilio-Signature"]))
    {
        ctx.Response.StatusCode = 403;
        return;
    }
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    var buffer = new byte[16 * 1024];
    async Task<string?> Receive(CancellationToken ct)
    {
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await socket.ReceiveAsync(buffer, ct);
            if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
            if (ms.Length > 1_000_000) return null;
            if (r.EndOfMessage) return Encoding.UTF8.GetString(ms.ToArray());
        }
    }
    Task Send(string text, CancellationToken ct) => socket.State == System.Net.WebSockets.WebSocketState.Open
        ? socket.SendAsync(Encoding.UTF8.GetBytes(text), System.Net.WebSockets.WebSocketMessageType.Text, true, ct)
        : Task.CompletedTask;
    try { await phone.RunRelayAsync(Receive, Send, ctx.RequestAborted); }
    catch (System.Net.WebSockets.WebSocketException) { }
    if (socket.State == System.Net.WebSockets.WebSocketState.Open)
        await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
});

// Routines, triggers, chat apps and the health monitor run on the server even when nobody has the page open —
// for every account.
var hosts = app.Services.GetRequiredService<Hearth.Web.AccountHosts>();
hosts.StartAll();
app.Lifetime.ApplicationStopping.Register(hosts.PrepareForShutdown);

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(HearthRoutes).Assembly);

app.Run();
return 0;

static IResult ApiError(int status, string message) =>
    Results.Json(new { error = new { message, type = status == 401 ? "authentication_error" : "invalid_request_error" } }, statusCode: status);

// OpenAI messages carry text as a string or as parts ([{type:"text", text}], images are skipped).
static string ContentText(System.Text.Json.Nodes.JsonNode? content) => content switch
{
    null => "",
    System.Text.Json.Nodes.JsonArray parts => string.Join("\n", parts.OfType<System.Text.Json.Nodes.JsonObject>()
        .Where(p => p["type"]?.ToString() is "text" or "input_text").Select(p => p["text"]?.ToString() ?? "")),
    _ => content.ToString(),
};

static string LoginPage(LoginState s) => $$"""
    <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
    <title>Hearth — sign in</title>
    <style>
      body{margin:0;min-height:100vh;display:grid;place-items:center;background:#0a0a0a;color:#ececec;font-family:-apple-system,Segoe UI,Roboto,sans-serif}
      form{background:#141414;border:1px solid #2a2a2a;border-radius:16px;padding:2rem;width:min(90vw,320px);display:flex;flex-direction:column;gap:.8rem}
      h1{margin:0;font-size:1.3rem} input{font-family:inherit;padding:.65rem .8rem;border-radius:10px;border:1px solid #2a2a2a;background:#0a0a0a;color:#ececec;font-size:1rem}
      button,.ms{padding:.65rem;border-radius:10px;border:0;background:#f5f5f5;color:#0a0a0a;font-family:inherit;font-weight:600;font-size:1rem;cursor:pointer}
      .ms{display:flex;align-items:center;justify-content:center;gap:.6rem;text-decoration:none;border:1px solid #2a2a2a}
      .ms:focus-visible,.sso:focus-visible,button:focus-visible,input:focus-visible{outline:2px solid #8ab4ff;outline-offset:2px}
      .or{display:flex;align-items:center;gap:.6rem;color:#8a8a8a;font-size:.85rem}.or::before,.or::after{content:"";flex:1;border-top:1px solid #2a2a2a}
      .err{color:#ff6b6b;font-size:.9rem}
      .here{margin:0;color:#c8c8c8;font-size:.9rem;line-height:1.4}.here a{color:#8ab4ff}
      .sso{display:block;text-align:center;padding:.65rem;border-radius:10px;background:#2563eb;color:#fff;font-family:inherit;font-weight:600;font-size:1rem;text-decoration:none}
    </style></head><body>
    <form method="post" action="/login"><h1>◎ Hearth</h1>
      {{(s.ThisComputer ? "<p class=\"here\">You're on the computer running Hearth, so you don't need to sign in here. <a href=\"/\">Open Hearth</a></p>" : "")}}
      {{(s.Wrong ? $"<div class=\"err\" role=\"alert\">Wrong {(s.WithName ? "name or password" : "password")}.</div>" : "")}}
      {{(s.Wait ? "<div class=\"err\" role=\"alert\">Too many wrong tries. Wait a few minutes and try again.</div>" : "")}}
      {{(s.Denied ? "<div class=\"err\" role=\"alert\">That Microsoft account isn't allowed to use this Hearth. Ask whoever runs it to add you.</div>" : "")}}
      {{(s.MicrosoftFailed ? "<div class=\"err\" role=\"alert\">Microsoft sign-in didn't finish. Try again.</div>" : "")}}
      {{(s.Microsoft ? "<a class=\"ms\" href=\"/login/microsoft\"><svg width=\"18\" height=\"18\" viewBox=\"0 0 21 21\" aria-hidden=\"true\"><rect width=\"10\" height=\"10\" fill=\"#f25022\"/><rect x=\"11\" width=\"10\" height=\"10\" fill=\"#7fba00\"/><rect y=\"11\" width=\"10\" height=\"10\" fill=\"#00a4ef\"/><rect x=\"11\" y=\"11\" width=\"10\" height=\"10\" fill=\"#ffb900\"/></svg>Sign in with Microsoft</a>" : "")}}
      {{s.SsoButton ?? ""}}
      {{(s.Buttons && s.Passwords ? "<div class=\"or\">or</div>" : "")}}
      {{(s.Passwords && s.WithName ? "<input name=\"name\" placeholder=\"Your name\" aria-label=\"Your name\" autocomplete=\"username\" autocapitalize=\"none\"" + (s.Buttons ? "" : " autofocus") + ">" : "")}}
      {{(s.Passwords ? "<input type=\"password\" name=\"password\" placeholder=\"Password\" aria-label=\"Password\" autocomplete=\"current-password\"" + (s.Buttons || s.WithName ? "" : " autofocus") + "><button type=\"submit\">Sign in</button>" : "")}}
      </form></body></html>
    """;

/// <summary>What the sign-in page shows.</summary>
record LoginState(bool Wrong, bool WithName, bool Wait, bool Passwords, bool Microsoft, bool Denied, bool MicrosoftFailed, string? SsoButton = null,
    bool ThisComputer = false)
{
    /// <summary>A Microsoft or single sign-on button is shown.</summary>
    public bool Buttons => Microsoft || SsoButton is not null;
}

/// <summary>Where this server listens, for the "Phone access" card.</summary>
/// <summary>Stops the server; the background service (launchd/systemd/Docker) starts it again.</summary>
sealed class WebRestarter(IHostApplicationLifetime lifetime, IHostLifetime? host = null) : IAppRestarter
{
    public bool CanRestart => LegacyNames.Env("SERVICE") == "1" || File.Exists("/.dockerenv");
    public void Restart() => _ = Task.Delay(500).ContinueWith(_ =>
    {
        // Windows starts a service again only when it ends with an error.
        if (OperatingSystem.IsWindows() && host is WindowsServiceLifetime service) service.ExitCode = 1;
        lifetime.StopApplication();
    });
}

sealed class ServerAccessInfo(Microsoft.AspNetCore.Hosting.Server.IServer server, bool passwordSet, Func<bool> accountsOn,
    bool microsoftSignIn, bool passwordSignIn, bool singleSignOn) : IAccessInfo
{
    public bool SignInRequired => passwordSet || accountsOn() || microsoftSignIn || singleSignOn;
    public bool MicrosoftSignIn => microsoftSignIn;
    public bool PasswordSignIn => passwordSignIn;
    public IReadOnlyList<string> ListenUrls =>
        server.Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses.ToList() ?? [];
    public bool PasswordSet => passwordSet;
}
