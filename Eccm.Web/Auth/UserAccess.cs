using System.Security.Claims;
using Dapper;
using Eccm.Web.Data;
using Microsoft.AspNetCore.Components.Authorization;

namespace Eccm.Web.Auth;

/// <summary>
/// What the signed-in person may see and do - the 06 security model (sql\06_eccm_security.sql):
///   ADMIN    Entra group ECCM_App_Admins: everything.
///   grants   eccm.v_user_rights_effective (cfg_user_rights in force today x role permissions): STEWARD / VIEWER / ELIG / PRIVACY,
///            WHERE = ALL / GEO / COUNTRY / REGION / STATE / LOCATION (+ sub-locations) / TERMINAL, WHAT = type or all.
///   MANAGER  automatic, HR reporting line and/or branch manager (eccm.map_manager_access, cfg MANAGER_*).
///   SELF     automatic, own records (work e-mail).
/// Per credential the paths are combined by eccm.v_credential_access (employee home place OR issuing place), per employee
/// by eccm.v_employee_access. Principals = UPN, e-mail and Entra group object ids. Loaded once per circuit / request.
/// </summary>
public sealed class UserAccess
{
    public string Upn { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsAdmin { get; init; }
    /// <summary>Tier 0 System Admin (platform pages). Always also <see cref="IsAdmin"/>.</summary>
    public bool IsSystemAdmin { get; init; }
    /// <summary>RLS_Office area / branch manager, or holder of a manager location grant (GEO / REGION / LOCATION, cfg MANAGER_GRANT_REASON).</summary>
    public bool IsOfficeManager { get; init; }
    /// <summary>May open Users &amp; scope: admins, team managers, area / regional / branch managers.</summary>
    public bool CanManageGrants => IsAdmin || IsManager || IsOfficeManager;

    /// <summary>Privacy rules: admins and Privacy officers (role permission PRIVACY_ADMIN).</summary>
    public bool CanEditPrivacy => IsAdmin || Rights.Any(r => r.CanAdminPrivacy);
    /// <summary>Credential catalog page: admins and stewards with the CATALOG_EDIT permission (they edit only their own types).</summary>
    public bool CanSeeCatalog => IsAdmin || Rights.Any(r => r.CanEditCatalog && ScopeRank(r.ScopeLevel) <= CatalogMaxRank);
    /// <summary>Catalog settings apply company-wide, so only steward grants at Region / State level or wider edit them (never office, port or terminal stewards).</summary>
    public const int CatalogMaxRank = 3;

    /// <summary>Width of a scope level (inf_scope_levels.level_rank): 0 = global ... 5 = terminal.</summary>
    public static int ScopeRank(string? level) => level?.ToUpperInvariant() switch
    {
        "ALL" or "GLOBAL" => 0, "GEO" => 1, "COUNTRY" => 2, "REGION" or "STATE" or "AREA" => 3,
        "LOCATION" or "CITY" => 4, "PORT" or "TERMINAL" => 5, _ => 0
    };

    /// <summary>May change this type's catalog settings: admins; or a steward grant with CATALOG_EDIT that covers the type
    /// (type, its group or all types) and reaches at least as wide as the type's scope. So a Location steward never changes a
    /// Global type such as IFIA or DG Shipper; C4 types also need the sensitive flag. Groups, new types, Active and the
    /// type's group / data class / scope / phase stay with admins.</summary>
    public bool CanEditCatalogType(DocType t) => IsAdmin || Rights.Any(r =>
        r.CanEditCatalog
        && (r.DocTypeId == t.DocTypeId || (r.DocTypeId is null && (r.GroupCode is null || string.Equals(r.GroupCode, t.GroupCode, StringComparison.OrdinalIgnoreCase))))
        && ScopeRank(r.ScopeLevel) <= Math.Min(CatalogMaxRank, ScopeRank(t.ScopeLevel))
        && (t.DataClass != "C4" || r.CanViewSensitive));
    public bool IsUser { get; init; }
    public IReadOnlyList<string> Principals { get; init; } = [];
    /// <summary>Grants in force today with the role's permissions applied (v_user_rights_effective).</summary>
    public IReadOnlyList<UserRight> Rights { get; init; } = [];
    /// <summary>credential_id -> combined rights over every path (SELF / MANAGER / grant).</summary>
    public IReadOnlyDictionary<int, CredAccess> Credentials { get; init; } = new Dictionary<int, CredAccess>();
    /// <summary>employee_id -> paths (SELF / MANAGER / grant rights ids).</summary>
    public IReadOnlyDictionary<int, EmpAccess> Employees { get; init; } = new Dictionary<int, EmpAccess>();
    /// <summary>doc_type_id -> Credential Group (sql\08), for grants on one group.</summary>
    public IReadOnlyDictionary<int, string> TypeGroups { get; init; } = new Dictionary<int, string>();
    /// <summary>Manager of at least one person (HR chain or branch manager).</summary>
    public bool IsManager { get; init; }
    public string? LoadError { get; init; }

    /// <summary>StewardEdit: a STEWARD grant with add / edit covers this credential (type x place) - may correct its details.</summary>
    public sealed record CredAccess(bool Edit, bool Approve, bool File, string Via, bool StewardEdit = false);
    public sealed class EmpAccess
    {
        public bool Self { get; set; }
        public bool Manager { get; set; }
        public HashSet<int> RightsIds { get; } = [];
    }

    public bool HasAnyScope => IsAdmin || Rights.Count > 0 || IsManager;
    public bool CanEditAnything => IsAdmin || IsManager || Rights.Any(r => r.CanEdit);
    public bool CanApproveAnything => IsAdmin || IsManager || Rights.Any(r => r.CanApprove);
    public string RoleLabel => IsAdmin ? "ECCM Administrator"
        : Rights.Any(r => r.RoleCode == "STEWARD") ? "Credential steward"
        : IsManager ? "Manager"
        : Rights.Any(r => r.RoleCode == "PRIVACY") ? "Privacy officer"
        : Rights.Any(r => r.RoleCode == "ELIG") ? "Eligibility checker"
        : Rights.Count > 0 ? "Viewer" : "No ECCM access";
    public string Initials => string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));

    public static readonly UserAccess Anonymous = new() { Upn = "anonymous", Name = "Not signed in" };

    /// <summary>SQL predicate limiting rows of a view aliased <paramref name="a"/>: credentials (needs credential_id) or,
    /// with <paramref name="byDocType"/> = false, employees (needs employee_id). Parameter: @principals.</summary>
    public string ScopeSql(string a, bool byDocType = true)
    {
        if (IsAdmin) return "1=1";
        return byDocType
            ? $"EXISTS (SELECT 1 FROM eccm.v_credential_access x WHERE x.principal IN @principals AND x.credential_id = {a}.credential_id)"
            : $"EXISTS (SELECT 1 FROM eccm.v_employee_access x WHERE x.principal IN @principals AND x.employee_id = {a}.employee_id)";
    }

    public DynamicParameters Params(object? extra = null)
    {
        var p = new DynamicParameters(extra);
        p.Add("principals", Principals.Count == 0 ? new List<string> { "-" } : Principals.ToList());
        return p;
    }

    // ------------------------------------------------------------------ credentials / files
    private CredAccess? Cred(int credentialId) => Credentials.GetValueOrDefault(credentialId);
    public bool CanSee(CredRow c) => IsAdmin || Cred(c.CredentialId) is not null;
    public bool CanEdit(CredRow c) => IsAdmin || Cred(c.CredentialId)?.Edit == true;
    /// <summary>Verifier: approve right on this credential (grant with Verify, or manager when cfg allows); never on one's own record.</summary>
    public bool CanApprove(CredRow c) => IsAdmin || Cred(c.CredentialId)?.Approve == true;
    public bool CanViewFiles(CredRow c) => IsAdmin || Cred(c.CredentialId)?.File == true;
    /// <summary>Open a file: the files right, or - while the credential waits for verification - the verify right
    /// (a verifier must see the evidence before approving). Checked by /files/{id}, which logs FILE_VIEW.</summary>
    public bool CanViewFiles(FileRow f) => IsAdmin || Cred(f.CredentialId) is { } a && (a.File || (a.Approve && !f.ApprovedYN));
    /// <summary>Correct a credential's details (category, issuer, number, dates, remarks): admins, or a credential steward
    /// whose add / edit grant covers this type and place (e.g. DG steward for the location). Never one's own record
    /// (admins excepted). Managers and SELF only add new records.</summary>
    public bool CanCorrect(CredRow c) =>
        IsAdmin || (Cred(c.CredentialId)?.StewardEdit == true
                    && !string.Equals(c.WorkEmail ?? "", Upn, StringComparison.OrdinalIgnoreCase));

    public string AccessVia(int credentialId) => IsAdmin ? "ADMIN" : Cred(credentialId)?.Via ?? "";

    // ------------------------------------------------------------------ employees
    public bool CanSee(EmpRow e) => CanSeeEmployee(e.EmployeeId);
    public bool CanSeeEmployee(int employeeId) => IsAdmin || Employees.ContainsKey(employeeId);

    /// <summary>Add a credential for this person (optionally of one type): a steward / editor grant covering them, or their manager.
    /// Not SELF - employees add their own on /me.</summary>
    public bool CanEdit(EmpRow e, int? docTypeId = null)
    {
        if (IsAdmin) return true;
        if (!Employees.TryGetValue(e.EmployeeId, out var a)) return false;
        if (a.Manager) return true;
        return Rights.Any(r => r.CanEdit && a.RightsIds.Contains(r.RightsId) && CoversWhat(r, docTypeId));
    }

    /// <summary>WHAT part of a grant: all types, one type, or one Credential Group (sql\08).</summary>
    private bool CoversWhat(UserRight r, int? docTypeId) =>
        (r.DocTypeId is null || docTypeId is null || r.DocTypeId == docTypeId)
        && (!r.GroupGrantYN || docTypeId is null
            || string.Equals(TypeGroups.GetValueOrDefault(docTypeId.Value), r.GroupCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>Set / clear an employee flag (programme membership): stewards with an edit grant covering the person and type, or admins.</summary>
    public bool CanSetFlag(EmpRow e, int docTypeId)
    {
        if (IsAdmin) return true;
        if (!Employees.TryGetValue(e.EmployeeId, out var a)) return false;
        return Rights.Any(r => r.CanEdit && r.RoleCode == "STEWARD" && a.RightsIds.Contains(r.RightsId) && CoversWhat(r, docTypeId));
    }

    // ------------------------------------------------------------------ places (shipments, site work)
    /// <summary>Grant covering a place (shipments are scoped by the shipping location).</summary>
    public bool CanEditPlace(string? geo, string? country, string? region, string? location, string? mainLocation, int? docTypeId = null) =>
        IsAdmin || Rights.Any(r => r.CanEdit && CoversWhat(r, docTypeId) && Covers(r, geo, country, region, null, location, mainLocation, null, docTypeId));

    public bool CanSeePlace(string? geo, string? country, string? region, string? location, string? mainLocation, int? docTypeId = null) =>
        IsAdmin || Rights.Any(r => CoversWhat(r, docTypeId) && Covers(r, geo, country, region, null, location, mainLocation, null, docTypeId));

    private static bool Covers(UserRight r, string? geo, string? country, string? region, string? stateKey, string? location,
                               string? mainLocation, string? terminal, int? docTypeId) =>
        (r.DocTypeId is null || docTypeId is null || r.DocTypeId == docTypeId)
        && r.ScopeLevel switch
        {
            "ALL" => true,
            "GEO" => Eq(r.ScopeValue, geo),
            "COUNTRY" => Eq(r.ScopeValue, country),
            "REGION" => Eq(r.ScopeValue, region),
            "STATE" => Eq(r.ScopeValue, stateKey),
            "LOCATION" => Eq(r.ScopeValue, location) || Eq(r.ScopeValue, mainLocation),
            "TERMINAL" => Eq(r.ScopeValue, terminal),
            _ => false
        };

    private static bool Eq(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Builds the access for a signed-in principal (claims already transformed).</summary>
    public static async Task<UserAccess> LoadAsync(ClaimsPrincipal user, Db db)
    {
        if (user.Identity?.IsAuthenticated != true) return Anonymous;
        var upn = user.Upn();
        var principals = PrincipalsOf(user);
        var isAdmin = user.IsInRole(EccmRoles.Admin);

        List<UserRight> rights = [];
        var creds = new Dictionary<int, CredAccess>();
        var emps = new Dictionary<int, EmpAccess>();
        var typeGroups = new Dictionary<int, string>();
        bool manager = false, officeManager = false;
        string? error = null;
        if (!isAdmin)
        {
            try
            {
                using var cn = await db.OpenAsync();
                var p = new { principals };
                rights = (await cn.QueryAsync<UserRight>(
                    "SELECT g.* FROM eccm.v_user_rights_effective g WHERE g.principal IN @principals", p)).ToList();

                foreach (var r in await cn.QueryAsync<(int CredentialId, int Edit, int Approve, int File, string Via, int Steward)>(
                    @"SELECT credential_id, MAX(CAST(can_edit AS int)), MAX(CAST(can_approve AS int)), MAX(CAST(can_view_file AS int)),
                             STRING_AGG(CAST(access_via AS nvarchar(max)), ','),
                             MAX(CASE WHEN role_code = 'STEWARD' AND can_edit = 1 THEN 1 ELSE 0 END)
                      FROM eccm.v_credential_access WHERE principal IN @principals GROUP BY credential_id", p))
                    creds[r.CredentialId] = new CredAccess(r.Edit == 1, r.Approve == 1, r.File == 1, r.Via, r.Steward == 1);

                foreach (var r in await cn.QueryAsync<(int EmployeeId, string RoleCode, int? RightsId)>(
                    "SELECT employee_id, role_code, rights_id FROM eccm.v_employee_access WHERE principal IN @principals", p))
                {
                    if (!emps.TryGetValue(r.EmployeeId, out var a)) emps[r.EmployeeId] = a = new EmpAccess();
                    if (r.RoleCode == "SELF") a.Self = true;
                    else if (r.RoleCode == "MANAGER") { a.Manager = true; manager = true; }
                    else if (r.RightsId is int id) a.RightsIds.Add(id);
                }
            }
            catch (Exception ex)
            {
                // database unreachable or 06 not run yet: the page shows the error; access stays empty (fail closed)
                error = ex.Message;
            }
            if (error is null)
            {
                try
                {
                    using var cn = await db.OpenAsync();
                    officeManager = await cn.ExecuteScalarAsync<int>(
                        @"SELECT CASE WHEN EXISTS (SELECT 1 FROM eccm.map_location_managers WHERE active_YN = 1 AND manager_email IN @principals)
                                        OR EXISTS (SELECT 1 FROM eccm.v_user_rights_effective WHERE principal IN @principals AND delegated_from IS NULL
                                                   AND grant_reason LIKE ISNULL((SELECT MAX(cfg_value) FROM eccm.cfg WHERE cfg_key = 'MANAGER_GRANT_REASON'), N'NAM manager location access') + N'%')
                                      THEN 1 ELSE 0 END", new { principals }) == 1;
                }
                catch (Exception) { }     // fail closed: not an office manager
            }
            if (error is null && rights.Any(r => r.GroupGrantYN))
            {
                try
                {
                    using var cn = await db.OpenAsync();
                    foreach (var (id, g) in await cn.QueryAsync<(int, string)>(
                        "SELECT doc_type_id, group_code FROM eccm.inf_doc_types WHERE group_code IS NOT NULL"))
                        typeGroups[id] = g;
                }
                catch (Exception ex) { error = ex.Message; rights = []; }   // fail closed
            }
        }

        return new UserAccess
        {
            Upn = upn,
            Name = user.DisplayName(),
            IsAdmin = isAdmin,
            IsUser = user.IsInRole(EccmRoles.User) || isAdmin,
            Principals = principals,
            Rights = rights,
            Credentials = creds,
            Employees = emps,
            TypeGroups = typeGroups,
            IsManager = manager,
            IsOfficeManager = officeManager,
            IsSystemAdmin = user.IsInRole(EccmRoles.SystemAdmin),
            LoadError = error
        };
    }

    /// <summary>UPN, e-mail (when different) and Entra group object ids.</summary>
    public static List<string> PrincipalsOf(ClaimsPrincipal user)
    {
        var principals = new List<string> { user.Upn() };
        var mail = user.FindFirst(ClaimTypes.Email)?.Value ?? user.FindFirst("email")?.Value;
        if (!string.IsNullOrEmpty(mail) && !principals.Contains(mail, StringComparer.OrdinalIgnoreCase)) principals.Add(mail);
        principals.AddRange(user.GroupIds());
        return principals;
    }
}

/// <summary>Scoped (one per Blazor circuit): the current person's <see cref="UserAccess"/>, loaded once.</summary>
public sealed class CurrentUser(AuthenticationStateProvider auth, Db db)
{
    private UserAccess? _access;
    private Task<UserAccess>? _loading;

    public Task<UserAccess> GetAsync() => _access is not null ? Task.FromResult(_access) : (_loading ??= LoadAsync());

    private async Task<UserAccess> LoadAsync()
    {
        var state = await auth.GetAuthenticationStateAsync();
        _access = await UserAccess.LoadAsync(state.User, db);
        return _access;
    }

    /// <summary>Reload after rights change (Users &amp; scope page) or on a workspace refresh.</summary>
    public void Reset() { _access = null; _loading = null; }
}
