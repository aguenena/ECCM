using Dapper;
using Eccm.Web.Auth;
using Eccm.Web.Data;
using Microsoft.Extensions.Caching.Memory;

namespace Eccm.Web.Services;

/// <summary>
/// ECCM 0.2.0 (sql\app\11): writes eccm.log_sign_in - Admin > Sign-in log.
/// SIGN_IN   Entra token validated (OpenID Connect OnTokenValidated); in Dev mode once per person per 8 hours
/// FAILED    Entra sign-in failed (OnRemoteFailure: cancelled, consent, wrong tenant ...)
/// SIGN_OUT  /account/signout · IDLE_OUT /account/idle · NO_ACCESS the "No access to ECCM" page was shown
/// Best effort: a failure here never stops the sign-in (logged as a warning); before sql\11 has run nothing is written.
/// </summary>
public sealed class SignInLog(Db db, IConfiguration config, IMemoryCache cache, ILogger<SignInLog> log)
{
    private bool Dev => string.Equals(config["Eccm:AuthMode"], "Dev", StringComparison.OrdinalIgnoreCase);

    public async Task WriteAsync(HttpContext? http, string principal, string? displayName, string result, string? detail = null)
    {
        try
        {
            using var cn = await db.OpenAsync();
            await cn.ExecuteAsync(
                @"IF OBJECT_ID('eccm.log_sign_in') IS NOT NULL
                  INSERT INTO eccm.log_sign_in (principal, display_name, result, auth_mode, client_ip, user_agent, detail)
                  VALUES (@principal, @displayName, @result, @mode, @ip, @agent, @detail)",
                new
                {
                    principal = Cut(principal, 256) ?? "unknown",
                    displayName = Cut(displayName, 200),
                    result,
                    mode = Dev ? "DEV" : "ENTRA",
                    ip = Cut(ClientIp(http), 45),
                    agent = Cut(http?.Request.Headers.UserAgent.ToString(), 400),
                    detail = Cut(detail, 1000)
                });
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "ECCM sign-in log ({Result}) could not be written for {Principal}", result, principal);
        }
    }

    public Task WriteAsync(HttpContext? http, System.Security.Claims.ClaimsPrincipal? user, string result, string? detail = null) =>
        user?.Identity?.IsAuthenticated == true
            ? WriteAsync(http, user.Upn(), user.DisplayName(), result, detail)
            : WriteAsync(http, "unknown", null, result, detail);

    /// <summary>Dev sign-in signs every request in: log it once per person per 8 hours so the page is not empty locally.</summary>
    public async Task DevOnceAsync(HttpContext http)
    {
        if (!Dev || http.User.Identity?.IsAuthenticated != true) return;
        var key = "eccm-signin-dev:" + http.User.Upn().ToLowerInvariant();
        if (cache.TryGetValue(key, out _)) return;
        cache.Set(key, true, TimeSpan.FromHours(8));
        await WriteAsync(http, http.User, "SIGN_IN", "Dev sign-in (Eccm:AuthMode = Dev)");
    }

    /// <summary>"No access" page: once per person per hour (the page re-renders on every navigation).</summary>
    public async Task NoAccessOnceAsync(HttpContext? http, System.Security.Claims.ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true) return;
        var key = "eccm-noaccess:" + user.Upn().ToLowerInvariant();
        if (cache.TryGetValue(key, out _)) return;
        cache.Set(key, true, TimeSpan.FromHours(1));
        await WriteAsync(http, user, "NO_ACCESS", "Signed in without ECCM_App_Access, a grant or a team");
    }

    /// <summary>Container Apps / App Service put the caller in X-Forwarded-For (first entry).</summary>
    private static string? ClientIp(HttpContext? http)
    {
        if (http is null) return null;
        var xff = http.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrWhiteSpace(xff)) return xff.Split(',')[0].Trim();
        return http.Connection.RemoteIpAddress?.ToString();
    }

    private static string? Cut(string? s, int max) => string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s;
}
