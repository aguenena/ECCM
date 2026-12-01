using System.Security.Claims;
using System.Text.Encodings.Web;
using Dapper;
using Eccm.Web.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Eccm.Web.Auth;

public static class EccmRoles
{
    public const string User = "EccmUser";
    public const string Admin = "EccmAdmin";
    public const string UserPolicy = "EccmUser";
    public const string AdminPolicy = "EccmAdmin";
    /// <summary>Tier 0 System Admin (Entra ECCM_System_Admins): platform pages (sign-ins, releases, sync, how it's built). Implies Admin.</summary>
    public const string SystemAdmin = "EccmSysAdmin";
    public const string SystemAdminPolicy = "EccmSysAdmin";
    /// <summary>Any signed-in AmSpec account: the self-service page /me (own records only).</summary>
    public const string SelfPolicy = "EccmSelf";

    /// <summary>Optional app roles on the ECCM Web app registration (instead of / as well as the groups claim).</summary>
    public const string AppRoleUser = "ECCM.User";
    public const string AppRoleAdmin = "ECCM.Admin";
    public const string AppRoleSystemAdmin = "ECCM.SysAdmin";

    public static string Upn(this ClaimsPrincipal p) =>
        p.FindFirst("preferred_username")?.Value
        ?? p.FindFirst(ClaimTypes.Upn)?.Value
        ?? p.FindFirst(ClaimTypes.Email)?.Value
        ?? p.FindFirst("upn")?.Value
        ?? p.Identity?.Name
        ?? "unknown";

    public static string DisplayName(this ClaimsPrincipal p) =>
        p.FindFirst("name")?.Value ?? p.Identity?.Name ?? p.Upn();

    public static IEnumerable<string> GroupIds(this ClaimsPrincipal p) =>
        p.FindAll("groups").Select(c => c.Value);
}

/// <summary>
/// Turns Entra group membership (groups claim) or app roles into the two ECCM roles.
/// ECCM_App_Access -> EccmUser, ECCM_App_Admins -> EccmAdmin + EccmUser (object ids in Eccm:AccessGroupId / AdminGroupId).
/// 06 security model: people with a grant in force (eccm.v_user_rights_effective) or a team (eccm.v_manager_access: own team or a team delegated to them, sql\11) also get
/// EccmUser without the Entra group (Eccm:AutoAccess, default true). Looked up once per 5 minutes per person; fails closed.
/// </summary>
public sealed class EccmClaimsTransformation(IConfiguration config, Db db, IMemoryCache cache, ILogger<EccmClaimsTransformation> log) : IClaimsTransformation
{
    private const string Marker = "eccm-roles";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true || principal.Identities.Any(i => i.AuthenticationType == Marker))
            return principal;

        var accessGroup = config["Eccm:AccessGroupId"] ?? "";
        var adminGroup = config["Eccm:AdminGroupId"] ?? "";
        var groups = principal.GroupIds().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var appRoles = principal.FindAll("roles").Concat(principal.FindAll(ClaimTypes.Role)).Select(c => c.Value)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // System Admin: Entra group Eccm:SystemAdminGroupId (ECCM_System_Admins), app role ECCM.SysAdmin, or a UPN in Eccm:SystemAdmins
        var sysGroup = config["Eccm:SystemAdminGroupId"] ?? "";
        var sysUpns = config.GetSection("Eccm:SystemAdmins").Get<string[]>() ?? [];
        var upn = principal.Upn();
        bool isSys = (sysGroup.Length > 0 && groups.Contains(sysGroup)) || appRoles.Contains(EccmRoles.AppRoleSystemAdmin) || appRoles.Contains(EccmRoles.SystemAdmin)
                     || sysUpns.Contains(upn, StringComparer.OrdinalIgnoreCase);
        bool isAdmin = isSys || (adminGroup.Length > 0 && groups.Contains(adminGroup)) || appRoles.Contains(EccmRoles.AppRoleAdmin) || appRoles.Contains(EccmRoles.Admin);
        bool isUser = isAdmin || (accessGroup.Length > 0 && groups.Contains(accessGroup)) || appRoles.Contains(EccmRoles.AppRoleUser) || appRoles.Contains(EccmRoles.User);
        if (!isUser && config.GetValue("Eccm:AutoAccess", true))
            isUser = await HasGrantOrTeamAsync(principal);

        var id = new ClaimsIdentity(Marker, ClaimTypes.Name, ClaimTypes.Role);
        if (isUser) id.AddClaim(new Claim(ClaimTypes.Role, EccmRoles.User));
        if (isAdmin) id.AddClaim(new Claim(ClaimTypes.Role, EccmRoles.Admin));
        if (isSys) id.AddClaim(new Claim(ClaimTypes.Role, EccmRoles.SystemAdmin));
        var clone = principal.Clone();
        clone.AddIdentity(id);
        return clone;
    }

    private async Task<bool> HasGrantOrTeamAsync(ClaimsPrincipal principal)
    {
        var principals = UserAccess.PrincipalsOf(principal);
        var key = "eccm-auto:" + string.Join("|", principals).ToLowerInvariant();
        if (cache.TryGetValue(key, out bool known)) return known;
        bool ok = false;
        try
        {
            using var cn = await db.OpenAsync();
            ok = await cn.ExecuteScalarAsync<int>(
                @"SELECT CASE WHEN EXISTS (SELECT 1 FROM eccm.v_user_rights_effective WHERE principal IN @principals)
                                OR EXISTS (SELECT 1 FROM eccm.v_manager_access WHERE manager_principal IN @principals)   -- 11: + team delegations
                              THEN 1 ELSE 0 END", new { principals }) == 1;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "ECCM auto access lookup failed for {Upn}", principal.Upn());
        }
        cache.Set(key, ok, TimeSpan.FromMinutes(5));
        return ok;
    }
}

/// <summary>
/// Local development sign-in (Eccm:AuthMode = Dev): every request is signed in as Eccm:DevUser.
/// Never enable in Azure - Program.cs refuses Dev mode outside the Development environment.
/// </summary>
public sealed class DevAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
                                   UrlEncoder encoder, IConfiguration config)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "EccmDev";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var upn = config["Eccm:DevUser"] ?? "dev.user@amspecgroup.com";
        var name = config["Eccm:DevUserName"] ?? upn;
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, name),
            new("name", name),
            new("preferred_username", upn),
            new(ClaimTypes.Email, upn),
        };
        if (config.GetValue("Eccm:DevIsAdmin", true))
            claims.Add(new Claim("roles", EccmRoles.AppRoleAdmin));
        if (config.GetValue("Eccm:DevIsAdmin", true) && config.GetValue("Eccm:DevIsSystemAdmin", true))
            claims.Add(new Claim("roles", EccmRoles.AppRoleSystemAdmin));
        else
            claims.Add(new Claim("roles", EccmRoles.AppRoleUser));
        foreach (var g in (config["Eccm:DevGroups"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            claims.Add(new Claim("groups", g));

        var identity = new ClaimsIdentity(claims, SchemeName, ClaimTypes.Name, "roles");
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
