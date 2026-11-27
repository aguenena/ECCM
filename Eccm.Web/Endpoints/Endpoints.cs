using System.Globalization;
using System.Text;
using Eccm.Web.Auth;
using Eccm.Web.Data;
using Eccm.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace Eccm.Web.Endpoints;

public static class EccmEndpoints
{
    public static void MapEccmEndpoints(this WebApplication app)
    {
        // ------------------------------------------------------------ sign in / out
        app.MapGet("/account/signin", (string? returnUrl) =>
            Results.Challenge(new AuthenticationProperties { RedirectUri = LocalUrl(returnUrl) }))
           .AllowAnonymous();

        app.MapGet("/account/signout", async (HttpContext http, IConfiguration config, SignInLog signIns) =>
        {
            if (http.User.Identity?.IsAuthenticated == true) await signIns.WriteAsync(http, http.User, "SIGN_OUT");
            // 0.2.1: after signing out of ECCM and Microsoft Entra the browser goes to the AmSpec web site (Eccm:SignedOutUrl),
            // not back to ECCM (which would start a new sign-in at once)
            var after = config["Eccm:SignedOutUrl"] is { Length: > 0 } u ? u : "https://www.amspecgroup.com/";
            if (config["Eccm:AuthMode"] == "Dev") return Results.Redirect(after);     // Dev sign-in has no session to end
            return Results.SignOut(new AuthenticationProperties { RedirectUri = after },
                                   [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
        }).AllowAnonymous();

        // idle sign-out from the self-service page: ends the ECCM session only (the person stays signed in
        // to Outlook / Teams etc.); Eccm:IdleFullSignOut = true also signs out of Microsoft Entra.
        app.MapGet("/account/idle", async (HttpContext http, IConfiguration config, SignInLog signIns) =>
        {
            const string done = "/signed-out?reason=idle";
            if (http.User.Identity?.IsAuthenticated == true) await signIns.WriteAsync(http, http.User, "IDLE_OUT");
            if (config["Eccm:AuthMode"] == "Dev") return Results.Redirect(done);
            if (config.GetValue("Eccm:IdleFullSignOut", false))
                return Results.SignOut(new AuthenticationProperties { RedirectUri = done },
                                       [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect(done);
        }).AllowAnonymous();

        // ------------------------------------------------------------ credential files (scope + files_YN checked, view logged)
        app.MapGet("/files/{fileId:int}", async (int fileId, bool? download, HttpContext http, Db db, EccmRepository repo, BlobStore blobs) =>
        {
            var ua = await UserAccess.LoadAsync(http.User, db);
            var f = await repo.FileAsync(fileId);
            if (f is null) return Results.NotFound();
            var own = await repo.EmployeeByEmailAsync(ua.Upn);
            if (!ua.CanViewFiles(f) && own?.EmployeeId != f.EmployeeId) return Results.Forbid();

            var (file, problem) = await blobs.OpenAsync(f.BlobAccount, f.BlobContainer, f.BlobPath, http.RequestAborted);
            if (file is null) return Results.Problem(problem, statusCode: 409, title: f.SourceFileName);
            await repo.AuditAsync(ua.Upn, "FILE_VIEW", "file", fileId.ToString(), f.EmployeeId, $"{f.DocCode} {f.DataClass} {f.BlobPath}");
            return Results.Stream(file.Content, f.ContentType ?? file.ContentType,
                                  download == true ? f.SourceFileName : null, enableRangeProcessing: false);
        }).RequireAuthorization(EccmRoles.SelfPolicy);   // scope / files right, or the person's own file (self-service)

        app.MapGet("/evidence/{evidenceId:int}", async (int evidenceId, HttpContext http, Db db, ShipmentRepository ships, EccmRepository repo, BlobStore blobs) =>
        {
            var ua = await UserAccess.LoadAsync(http.User, db);
            var ev = await ships.EvidenceFileAsync(evidenceId);
            if (ev is null) return Results.NotFound();
            if (await ships.GetAsync(ua, ev.ShipmentId) is null) return Results.Forbid();
            var (file, problem) = await blobs.OpenAsync(ev.BlobAccount, ev.BlobContainer, ev.BlobPath, http.RequestAborted);
            if (file is null) return Results.Problem(problem, statusCode: 409, title: ev.SourceFileName);
            await repo.AuditAsync(ua.Upn, "FILE_VIEW", "dg_evidence", evidenceId.ToString(), null, ev.BlobPath);
            return Results.Stream(file.Content, ev.ContentType ?? file.ContentType);
        }).RequireAuthorization(EccmRoles.UserPolicy);

        // ------------------------------------------------------------ CSV exports (C1 / C2 only: no files, no C3 numbers)
        app.MapGet("/export/{what}.csv", async (string what, string? scope, HttpContext http, Db db, EccmRepository repo, EccmClock clock) =>
        {
            var ua = await UserAccess.LoadAsync(http.User, db);
            var cfg = await repo.CfgAsync();
            var rules = new StatusRules(clock.Today, cfg);
            var vs = new ViewScope();
            if (!string.IsNullOrEmpty(scope))
            {
                // REGION scope (top-bar picker) matches on the offices of the region
                var region = scope.StartsWith("REGION:", StringComparison.OrdinalIgnoreCase) ? scope[7..] : null;
                var offices = region is null ? null
                    : (await repo.LocationsAsync()).Where(l => string.Equals(l.RegionCode, region, StringComparison.OrdinalIgnoreCase)).Select(l => l.LocationCode).ToList();
                vs.Set(scope, scope, offices);
            }
            var current = (await repo.CurrentCredentialsAsync(ua)).Where(c => vs.Includes(c.GeoRegion, c.CountryCode, c.LocationCode)).ToList();
            var byEmp = current.ToLookup(c => c.EmployeeId);
            var emps = (await repo.EmployeesAsync(ua)).Where(e => vs.Includes(e.GeoRegion, e.CountryCode, e.LocationCode)).ToList();
            var members = await repo.MembershipAsync();
            var sb = new StringBuilder();
            switch (what)
            {
                case "dg-shippers":
                case "ifia":
                    var code = what == "ifia" ? "IFIA" : "DG";
                    sb.AppendLine("status,reason,employee,hr_id,email,country,location,category,certifying_body,certificate_number,issued,expires,days_left,verified");
                    foreach (var e in emps.Where(e => members.In(code, e, byEmp[e.EmployeeId].ToList())))
                    {
                        var s = rules.Programme(code, byEmp[e.EmployeeId].ToList());
                        var c = s.Cred;
                        sb.AppendLine(Csv(s.Outcome.Text(), s.Reason, e.Name, e.HrId, e.WorkEmail, e.CountryCode, e.LocationName,
                            c?.CategoryName, c?.CertBodyName, c is null || c.DocCode != "DG" && c.DocCode != "IFIA" ? "" : c.CertificateNumber,
                            Fmt.D(c?.IssuedOn), Fmt.D(c?.ExpiresOn), c?.DaysLeft(clock.Today)?.ToString(), c is null ? "" : c.ApprovedYN ? "yes" : "no"));
                    }
                    break;
                case "employees":
                    sb.AppendLine("status,reason,employee,hr_id,census_id,email,region,country,state,location,dg_programme,ifia_programme,ifia_holder,hr_match,next_expiry_days");
                    foreach (var e in emps)
                    {
                        var cur = byEmp[e.EmployeeId].ToList();
                        var progs = members.Of(e, cur);
                        var s = rules.Employee(e, cur, progs);
                        sb.AppendLine(Csv(s.Outcome?.Text() ?? "", s.Reason, e.Name, e.HrId, e.MdmEmployeeId, e.WorkEmail, e.GeoRegion, e.CountryCode,
                            e.StateCode, e.LocationName, progs.Contains("DG") ? "yes" : "", progs.Contains("IFIA") ? "yes" : "", e.IfiaHolderYN ? "yes" : "",
                            e.MatchStatus, s.NextDays?.ToString()));
                    }
                    break;
                case "credentials":
                    sb.AppendLine("credential_id,doc_code,category,employee,hr_id,country,location,certifying_body,issued,expires,expiry_status,verified,files,source");
                    foreach (var c in current.OrderBy(c => c.DocCode).ThenBy(c => c.ExpiresOn))
                        sb.AppendLine(Csv(c.CredentialId.ToString(), c.DocCode, c.CategoryName, c.Name, c.HrId, c.CountryCode, c.LocationName,
                            c.CertBodyName, Fmt.D(c.IssuedOn), Fmt.D(c.ExpiresOn), c.ExpiryStatus, c.ApprovedYN ? "yes" : "no", c.FileCount.ToString(), c.SourceSystem));
                    break;
                default:
                    return Results.NotFound();
            }
            await repo.AuditAsync(ua.Upn, "EXPORT", "export", what, null, scope);
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv", $"eccm_{what}_{clock.Today:yyyyMMdd}.csv");
        }).RequireAuthorization(EccmRoles.UserPolicy);

        // ------------------------------------------------------------ eligibility API (AIMS, Phase 2)
        // GET /api/eligibility?employee=4EK070455&site=TERMINAL:12345&date=2026-11-20
        // Auth: header X-Api-Key = Eccm:EligibilityApiKey (system-to-system), or a signed-in ECCM user (their scope applies).
        app.MapGet("/api/eligibility", async (string employee, string site, DateTime? date, HttpContext http, IConfiguration config,
                                             Db db, EccmRepository repo, AdminRepository admin, EligibilityService elig, EccmClock clock) =>
        {
            var key = config["Eccm:EligibilityApiKey"];
            bool system = !string.IsNullOrEmpty(key) && http.Request.Headers.TryGetValue("X-Api-Key", out var given) && given == key;
            UserAccess? ua = null;
            if (!system)
            {
                if (http.User.Identity?.IsAuthenticated != true || !http.User.IsInRole(EccmRoles.User)) return Results.Unauthorized();
                ua = await UserAccess.LoadAsync(http.User, db);
            }

            var emp = await repo.EmployeeByKeyAsync(employee);
            if (emp is null || (ua is not null && !ua.CanSeeEmployee(emp.EmployeeId)))
                return Results.NotFound(new { error = "employee not found" });

            var reqs = await admin.SiteRequirementsAsync();
            var terminals = await repo.TerminalsAsync();
            var sites = EligibilityService.Sites(reqs, terminals, await repo.LocationsAsync());
            var s = Site.Parse(site, sites);
            if (s is null) return Results.NotFound(new { error = "site not found (use TERMINAL:<id>, LOCATION:<code> or ACTIVITY:<code>)" });

            var current = await repo.OwnCredentialsAsync(emp.EmployeeId);
            var r = elig.Check(emp, current, s, (date ?? clock.Today).Date, reqs, terminals);
            return Results.Ok(new
            {
                employee = r.Employee, hrId = r.HrId, site = r.Site, siteKey = s.Key, jobDate = r.JobDate.ToString("yyyy-MM-dd"),
                outcome = r.Outcome.Css(), outcomeText = r.Outcome.Text(), eligible = r.Outcome == Outcome.Ok,
                r.Summary, r.RequirementsKnown,
                items = r.Items.Select(i => new { requirement = i.Requirement, level = i.Level, held = i.Held,
                                                   expiresOn = i.ExpiresOn?.ToString("yyyy-MM-dd"), i.DaysOnJobDate,
                                                   outcome = i.Outcome.Css(), i.Note })
            });
        }).AllowAnonymous();
    }

    private static string LocalUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//") ? url : "/";

    private static string Csv(params string?[] values) =>
        string.Join(",", values.Select(v =>
        {
            var s = v ?? "";
            if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;              // no formula injection in Excel
            return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }));
}
