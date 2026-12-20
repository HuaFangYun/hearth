using System.Net;

namespace Hearth.Web;

/// <summary>
/// Whether a request comes from a browser on the computer running Hearth. Such requests skip sign-in (unless
/// Hearth:SignInOnThisComputer is true). A proxy or tunnel on this computer (Cloudflare, Tailscale, nginx, Caddy…) also
/// connects from this computer, so anything that shows signs of one is treated as coming from elsewhere.
/// </summary>
public static class LocalRequest
{
    /// <summary>Headers proxies and tunnels add. X-Original-* are what ASP.NET leaves after reading X-Forwarded-*.</summary>
    private static readonly string[] ProxyHeaders =
    [
        "X-Forwarded-For", "X-Forwarded-Host", "X-Forwarded-Proto", "X-Original-For", "X-Original-Host", "X-Original-Proto",
        "Forwarded", "X-Real-IP", "CF-Connecting-IP", "CF-Ray", "True-Client-IP", "Tailscale-User-Login", "Via",
    ];

    public static bool IsThisComputer(HttpContext ctx)
    {
        if (ctx.Connection.RemoteIpAddress is not { } ip) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (!IPAddress.IsLoopback(ip)) return false;
        var headers = ctx.Request.Headers;
        if (ProxyHeaders.Any(headers.ContainsKey)) return false;
        // The address in the browser is this computer (a proxy usually passes on its public name).
        if (!IsLocalName(ctx.Request.Host.Host)) return false;
        // Not a page from another website, open in this computer's browser, reaching in.
        if (headers.TryGetValue("Sec-Fetch-Site", out var site) && site.ToString() == "cross-site") return false;
        if (headers.Origin.Count > 0 && !(Uri.TryCreate(headers.Origin.ToString(), UriKind.Absolute, out var origin) && IsLocalName(origin.Host))) return false;
        return true;
    }

    private static bool IsLocalName(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || host is "127.0.0.1" or "[::1]" or "::1";
}
