using Eccm.Web.Auth;
using Eccm.Web.Data;

namespace Eccm.Web.Services;

/// <summary>
/// Per-circuit cache of what most screens need: the user's access, settings, current credentials and employees
/// (Phase 1 is ~1,000 rows; reloaded after 2 minutes or after any change the user makes).
/// </summary>
public sealed class Workspace(EccmRepository repo, RolloutRepository rolloutRepo, CurrentUser currentUser, EccmClock clock, ViewScope scope)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);
    private DateTime _loadedUtc = DateTime.MinValue;
    private Task? _loading;

    private List<CredRow> _current = [];
    private List<EmpRow> _employees = [];

    /// <summary>Credential catalog: Group (L1) and Type (L2), reloaded with the data (side rail, type pages).</summary>
    public IReadOnlyList<DocType> Types { get; private set; } = [];
    public IReadOnlyList<DocGroup> Groups { get; private set; } = [];

    public UserAccess User { get; private set; } = UserAccess.Anonymous;
    public IReadOnlyDictionary<string, string> Cfg { get; private set; } = new Dictionary<string, string>();
    public StatusRules Rules { get; private set; } = new(DateTime.Today, new Dictionary<string, string>());
    /// <summary>Who is in which programme (employee flag or "Applies to").</summary>
    public Membership Members { get; private set; } = Membership.Empty;
    /// <summary>Roll-out phases (sql\10): which credential types and features are live at which office.</summary>
    public Rollout Rollout { get; private set; } = Rollout.Empty;
    public DateTime Today => clock.Today;
    public string? Error { get; private set; }
    /// <summary>Active AmSpec offices (eccm.inf_locations) with their business region: top-bar scope tree.</summary>
    public IReadOnlyList<LocationRow> Locations { get; private set; } = [];
    /// <summary>Business regions / divisions (eccm.inf_regions): code -> name, type.</summary>
    public IReadOnlyDictionary<string, (string Name, string? Type)> Regions { get; private set; } = new Dictionary<string, (string, string?)>();
    /// <summary>Raised after a reload (the side rail refreshes its counts).</summary>
    public event Action? Reloaded;
    public DateTime LoadedLocal => _loadedUtc == DateTime.MinValue ? clock.Now : clock.ToLocal(_loadedUtc);

    public Task EnsureAsync(bool force = false)
    {
        if (!force && _loading is { IsCompleted: false }) return _loading;
        if (!force && DateTime.UtcNow - _loadedUtc < MaxAge) return Task.CompletedTask;
        return _loading = LoadAsync();
    }

    public void Invalidate() => _loadedUtc = DateTime.MinValue;

    private async Task LoadAsync()
    {
        try
        {
            currentUser.Reset();                    // rights, manager team and credential access are re-read with the data
            User = await currentUser.GetAsync();
            if (User.LoadError is not null && !User.IsAdmin)
                throw new InvalidOperationException($"Your ECCM access could not be loaded ({User.LoadError}). Run sql\\06_eccm_security.sql in AmSpecApps.");
            Cfg = await repo.CfgAsync();
            Rules = new StatusRules(clock.Today, Cfg);
            _current = await repo.CurrentCredentialsAsync(User);
            _employees = await repo.EmployeesAsync(User, includeInactive: true);
            Members = await repo.MembershipAsync();
            Types = await repo.DocTypesAsync();
            Groups = await repo.GroupsAsync();
            Rollout = await rolloutRepo.LoadAsync(Types, clock.Today);
            Locations = Rollout.Locations.Count > 0 ? Rollout.Locations : await repo.LocationsAsync();
            Regions = (await repo.RegionsAsync()).GroupBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
                                                 .ToDictionary(g => g.Key, g => (g.First().Name, g.First().Type), StringComparer.OrdinalIgnoreCase);
            _scopeTree = null;
            var rollout = Rollout;
            Members.Available = rollout.Installed ? (id, e) => rollout.TypeAvailable(id, e) : null;
            _shipKey = null;
            _scopeTypesKey = null;
            _byEmp = null;
            Error = null;
            _loadedUtc = DateTime.UtcNow;
            Reloaded?.Invoke();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
    }

    private ILookup<int, CredRow>? _byEmp;
    private ILookup<int, CredRow> ByEmp => _byEmp ??= _current.ToLookup(c => c.EmployeeId);

    /// <summary>Current credentials inside the top-bar scope.</summary>
    public IEnumerable<CredRow> Current => _current.Where(c => scope.Includes(c.GeoRegion, c.CountryCode, c.LocationCode));
    /// <summary>All employees (active and leavers) inside the top-bar scope.</summary>
    public IEnumerable<EmpRow> Employees => _employees.Where(e => scope.Includes(e.GeoRegion, e.CountryCode, e.LocationCode));
    public IEnumerable<EmpRow> AllEmployeesUnscoped => _employees;
    public IReadOnlyList<CredRow> CurrentOf(int employeeId) => ByEmp[employeeId].ToList();

    public sealed record NavGroup(string Code, string Name, bool Confidential, IReadOnlyList<DocType> Types);

    /// <summary>Credential types rolled out somewhere in the user's scope (sql\10 phases): catalog Active and, when the type is in a
    /// phase, available at the office of at least one active employee the user can see inside the top-bar scope (admins: also any
    /// office inside the top-bar scope). Types in no phase only need Active. Cached per top-bar scope until the next reload.</summary>
    public bool RolledOutInScope(DocType t)
    {
        if (!t.ActiveYN) return false;
        if (!Rollout.Installed || !Rollout.Governed(t.DocTypeId)) return true;
        var key = scope.Value;
        if (_scopeTypes is null || _scopeTypesKey != key)
        {
            var places = Employees.Where(e => e.ActiveYN).Select(Rollout.PlaceOf).ToHashSet();
            if (User.IsAdmin)
                foreach (var l in Rollout.Locations.Where(l => l.ActiveYN && scope.Includes(l.GeoRegion, l.CountryCode, l.LocationCode)))
                    places.Add(Rollout.PlaceOf(l));
            _scopeTypes = Types.Where(x => x.ActiveYN && places.Any(p => Rollout.TypeAvailable(x, p))).Select(x => x.DocTypeId).ToHashSet();
            _scopeTypesKey = key;
        }
        return _scopeTypes.Contains(t.DocTypeId);
    }
    private HashSet<int>? _scopeTypes;
    private string? _scopeTypesKey;

    /// <summary>Side rail: active Credential Groups with their active types, in catalog order. Types not rolled out anywhere in the
    /// user's scope are left out, and a group with none left is hidden (<see cref="RolledOutInScope"/>). Confidential groups
    /// (Fitness for Duty, Medical) only for people who may see more than status: a sensitive grant, or admins when
    /// cfg ADMIN_SEES_CONFIDENTIAL_YN = 1. Before sql\08 (no groups) every active type is listed under "Credentials".</summary>
    public List<NavGroup> NavGroups()
    {
        var active = Types.Where(RolledOutInScope).ToList();
        if (Groups.Count == 0)
            return active.Count == 0 ? [] : [new NavGroup("", "Credentials", false, active)];
        var seeConfidential = User.IsAdmin ? Cfg.GetValueOrDefault("ADMIN_SEES_CONFIDENTIAL_YN") == "1" : User.Rights.Any(r => r.CanViewSensitive);
        var list = Groups.Where(g => g.ActiveYN && (!g.ConfidentialYN || seeConfidential))
                         .Select(g => new NavGroup(g.GroupCode, g.GroupName, g.ConfidentialYN,
                                                   active.Where(t => t.GroupCode == g.GroupCode).ToList()))
                         .Where(g => g.Types.Count > 0)
                         .ToList();
        var loose = active.Where(t => t.GroupCode is null || Groups.All(g => g.GroupCode != t.GroupCode)).ToList();
        if (loose.Count > 0 && User.IsAdmin) list.Add(new NavGroup("", "No group yet", false, loose));
        return list;
    }

    /// <summary>DG shipments + F 101 checklist = feature DG_SHIPMENTS of DG credentials: an on / off switch (Credential catalog -> DG,
    /// seeded off), live at offices where it is on AND DG is rolled out. On when live at an office inside the top-bar scope
    /// (side rail, Home, calendar); otherwise hidden for everyone. Before sql\10: cfg SHIPMENTS_ENABLED_YN = 1.</summary>
    public bool ShipmentsEnabled
    {
        get
        {
            if (!Rollout.Installed) return Cfg.GetValueOrDefault("SHIPMENTS_ENABLED_YN") == "1";
            var key = scope.Value;
            if (_shipKey != key)
            {
                _shipOn = Rollout.FeatureLiveAnywhere(Rollout.DgShipments, l => scope.Includes(l.GeoRegion, l.CountryCode, l.LocationCode));
                _shipKey = key;
            }
            return _shipOn;
        }
    }
    private string? _shipKey;
    private bool _shipOn;

    /// <summary>May a new DG shipment be raised at this office (feature DG_SHIPMENTS live there)?</summary>
    public bool ShipmentsAllowedAt(string? locationCode) =>
        !Rollout.Installed ? Cfg.GetValueOrDefault("SHIPMENTS_ENABLED_YN") == "1"
        : Rollout.Location(locationCode) is { } l && Rollout.FeatureLive(Rollout.DgShipments, Rollout.PlaceOf(l));

    /// <summary>Is the credential type rolled out for this person (sql\10 phases; always true before 10 / for types in no phase)?</summary>
    public bool Available(DocType t, EmpRow e) => Rollout.TypeAvailable(t, e);

    public bool AppEditsSharePointRows => Cfg.GetValueOrDefault("APP_EDIT_SP_ROWS_YN") == "1";
    public int Warn1 => int.TryParse(Cfg.GetValueOrDefault("EXPIRY_WARN_DAYS_1"), out var v) ? v : 30;
    public int Warn2 => int.TryParse(Cfg.GetValueOrDefault("EXPIRY_WARN_DAYS_2"), out var v) ? v : 90;
    public int UploadMaxBytes => (int.TryParse(Cfg.GetValueOrDefault("UPLOAD_MAX_MB"), out var mb) ? mb : 20) * 1024 * 1024;

    public sealed record Person(EmpRow Emp, Outcome? Outcome, string Reason, int? NextDays, string? NextWhat);

    /// <summary>Is the person in this programme (DG: flag "DG shipper"; IFIA: "Applies to" or holds one)?</summary>
    public bool InProgramme(string docCode, EmpRow e) => Members.In(docCode, e, CurrentOf(e.EmployeeId));
    public List<string> ProgrammesOf(EmpRow e) => Members.Of(e, CurrentOf(e.EmployeeId));
    public (Outcome? Outcome, string Reason, int? NextDays, string? NextWhat) StatusOf(EmpRow e)
    {
        var cur = CurrentOf(e.EmployeeId);
        return Rules.Employee(e, cur, Members.Of(e, cur));
    }

    /// <summary>Active employees with their programme status (worst of the programmes they are in).</summary>
    public List<Person> People(bool includeInactive = false) =>
        Employees.Where(e => includeInactive || e.ActiveYN)
                 .Select(e => { var s = StatusOf(e); return new Person(e, s.Outcome, s.Reason, s.NextDays, s.NextWhat); })
                 .ToList();

    public sealed record Holder(EmpRow Emp, ProgrammeStatus Status);

    /// <summary>People in a programme (employee flag, or "Applies to" + holders), active only unless includeLeavers.</summary>
    public List<Holder> Programme(string docCode, bool includeLeavers = false) =>
        Employees.Where(e => (includeLeavers || e.ActiveYN) && InProgramme(docCode, e))
                 .Select(e => new Holder(e, Rules.Programme(docCode, CurrentOf(e.EmployeeId))))
                 .ToList();

    /// <summary>One entry of the top-bar scope tree: Geo region > Country > Region (business region, US) > Location.</summary>
    public sealed record ScopeNode(string Value, string Level, string Code, string Name, string? Parent, int Depth,
                                   int People, string Path, string? Tag = null)
    {
        /// <summary>Text the type-to-filter box searches: name, code, level and every parent (so "usa hou" works).</summary>
        public string SearchText { get; } = $"{Name} {Code} {Path} {Tag}";
        /// <summary>Label kept in ViewScope (page sub-titles).</summary>
        public string Label => Level switch
        {
            "GEO" => $"Geo region · {Name}",
            "COUNTRY" => $"Country · {Name}",
            "REGION" => $"Region · {Name} ({Code})",
            _ => $"{Name} ({Code})"
        };
    }

    private List<ScopeNode>? _scopeTree;

    /// <summary>Scope tree for the top bar, built from the employees the user may see (active staff, rights applied),
    /// in display order (each node right after its parent). Regions come from the office (eccm.inf_locations.region_code);
    /// offices without a region sit directly under their country. Rebuilt after each reload.</summary>
    public IReadOnlyList<ScopeNode> ScopeTree()
    {
        if (_scopeTree is not null) return _scopeTree;
        var loc = Locations.GroupBy(l => l.LocationCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var rows = _employees.Where(e => e.ActiveYN && e.GeoRegion is not null)
            .Select(e =>
            {
                var l = e.LocationCode is null ? null : loc.GetValueOrDefault(e.LocationCode);
                var region = l?.RegionCode is { Length: > 0 } rc && (l.CountryCode is null || e.CountryCode is null || string.Equals(l.CountryCode, e.CountryCode, StringComparison.OrdinalIgnoreCase)) ? rc : null;
                return (Geo: e.GeoRegion!, Country: e.CountryCode, CountryName: e.CountryName, Region: region,
                        Loc: e.LocationCode, LocName: e.LocationName ?? l?.LocationName);
            }).ToList();

        var list = new List<ScopeNode>();
        foreach (var g in rows.GroupBy(r => r.Geo, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key))
        {
            var geoV = $"GEO:{g.Key}";
            list.Add(new(geoV, "GEO", g.Key, g.Key, null, 0, g.Count(), g.Key));
            foreach (var c in g.Where(r => r.Country is not null).GroupBy(r => r.Country!, StringComparer.OrdinalIgnoreCase)
                               .Select(c => (Rows: c, Name: c.Select(r => r.CountryName).FirstOrDefault(n => n is not null) ?? c.Key))
                               .OrderBy(c => c.Name))
            {
                var cV = $"COUNTRY:{c.Rows.Key}";
                var cPath = $"{g.Key} › {c.Name}";
                list.Add(new(cV, "COUNTRY", c.Rows.Key, c.Name, geoV, 1, c.Rows.Count(), cPath));
                foreach (var r in c.Rows.Where(r => r.Region is not null).GroupBy(r => r.Region!, StringComparer.OrdinalIgnoreCase).OrderBy(r => r.Key))
                {
                    var info = Regions.GetValueOrDefault(r.Key);
                    var rName = string.IsNullOrWhiteSpace(info.Name) ? r.Key : info.Name;
                    var rV = $"REGION:{r.Key}";
                    var rPath = $"{cPath} › {rName}";
                    list.Add(new(rV, "REGION", r.Key, rName, cV, 2, r.Count(), rPath, info.Type == "DIVISION" ? "division" : null));
                    AddLocations(r, rV, 3, rPath);
                }
                AddLocations(c.Rows.Where(r => r.Region is null), cV, 2, cPath);
            }
        }
        return _scopeTree = list;

        void AddLocations(IEnumerable<(string Geo, string? Country, string? CountryName, string? Region, string? Loc, string? LocName)> src, string parent, int depth, string path)
        {
            foreach (var l in src.Where(r => r.Loc is not null).GroupBy(r => r.Loc!, StringComparer.OrdinalIgnoreCase)
                                 .Select(l => (Rows: l, Name: l.Select(r => r.LocName).FirstOrDefault(n => n is not null) ?? l.Key))
                                 .OrderBy(l => l.Name))
                list.Add(new($"LOCATION:{l.Rows.Key}", "LOCATION", l.Rows.Key, l.Name, parent, depth, l.Rows.Count(), $"{path} › {l.Name}"));
        }
    }

    /// <summary>Offices of a business region (REGION scope): every office with that region code, plus the
    /// offices the scope tree placed under it.</summary>
    public IReadOnlyList<string> RegionLocations(string regionCode) =>
        Locations.Where(l => string.Equals(l.RegionCode, regionCode, StringComparison.OrdinalIgnoreCase)).Select(l => l.LocationCode)
                 .Concat(ScopeTree().Where(n => n.Level == "LOCATION" && n.Parent == $"REGION:{regionCode}").Select(n => n.Code))
                 .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
