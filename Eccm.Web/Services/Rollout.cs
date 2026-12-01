using Eccm.Web.Data;

namespace Eccm.Web.Services;

/// <summary>
/// User-defined roll-out phases (sql\10_eccm_rollout_phases.sql, same idea as LEMS "Modules &amp; phases").
/// A phase = WHAT (credential groups / types / app features) x WHERE (scope rules), switched on by its status.
///   WHERE: the most specific rule wins for a place: LOCATION (exact, then via rollup_main_code) &gt; AREA &gt; STATE &gt; REGION
///          &gt; COUNTRY &gt; GEO &gt; GLOBAL; two rules at the same level -&gt; off wins; no rule = off. A rule with a go-live
///          date counts only from that date.
///   WHEN:  PILOT / LIVE / COMPLETE = on; PLANNED / BUILD / ON_HOLD / CANCELLED = off.
///   Types in no (non-cancelled) phase are not gated (catalog Active only), so the app behaves as before for them.
///   App features (DG shipments) are not phases: a switch on their credential type, live where on AND the type is available.
/// Mirrors eccm.v_rollout_phase_location / v_rollout_type_location / v_rollout_feature_location (Power BI, loader).
/// </summary>
public sealed class Rollout
{
    public static readonly string[] Statuses = ["PLANNED", "BUILD", "PILOT", "LIVE", "COMPLETE", "ON_HOLD", "CANCELLED"];
    public static readonly string[] LiveStatuses = ["PILOT", "LIVE", "COMPLETE"];
    public static readonly string[] Levels = ["GLOBAL", "GEO", "COUNTRY", "REGION", "STATE", "AREA", "LOCATION"];
    public const string DgShipments = "DG_SHIPMENTS";

    public static readonly Rollout Empty = new(false, DateTime.Today, [], [], [], [], [], [], []);

    /// <summary>False before sql\10 has run: nothing is gated and DG shipments follow cfg SHIPMENTS_ENABLED_YN.</summary>
    public bool Installed { get; }
    public DateTime Today { get; }
    public IReadOnlyList<RolloutPhase> Phases { get; }
    public IReadOnlyList<PhaseItem> Items { get; }
    public IReadOnlyList<PhaseScope> Scopes { get; }
    public IReadOnlyList<AreaRow> Areas { get; }
    public IReadOnlyList<AppFeature> Features { get; }
    public IReadOnlyList<LocationRow> Locations { get; }

    private readonly Dictionary<string, LocationRow> _loc;
    private readonly Dictionary<int, DocType> _types;
    private readonly Dictionary<string, HashSet<int>> _phaseTypes;     // phase -> included type ids
    private readonly HashSet<int> _governed;                           // types in a phase that is not cancelled
    private readonly Dictionary<string, RolloutPhase> _phase;

    public Rollout(bool installed, DateTime today, IReadOnlyList<RolloutPhase> phases, IReadOnlyList<PhaseItem> items,
                   IReadOnlyList<PhaseScope> scopes, IReadOnlyList<AreaRow> areas, IReadOnlyList<AppFeature> features,
                   IReadOnlyList<LocationRow> locations, IReadOnlyList<DocType> types)
    {
        Installed = installed;
        Today = today.Date;
        Phases = phases.OrderBy(p => p.SortOrder).ThenBy(p => p.PhaseCode).ToList();
        Items = items;
        Scopes = scopes;
        Areas = areas;
        Features = features;
        Locations = locations;
        _phase = Phases.ToDictionary(p => p.PhaseCode, StringComparer.OrdinalIgnoreCase);
        _loc = locations.GroupBy(l => l.LocationCode).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _types = types.ToDictionary(t => t.DocTypeId);

        _phaseTypes = new(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Phases)
        {
            var mine = items.Where(i => i.PhaseCode.Equals(p.PhaseCode, StringComparison.OrdinalIgnoreCase)).ToList();
            var set = new HashSet<int>();
            foreach (var t in types)
            {
                // a TYPE item beats the GROUP item; include_YN = 0 excludes
                var byType = mine.Where(i => i.ItemKind == "TYPE" && i.DocTypeId == t.DocTypeId).OrderBy(i => i.IncludeYN).FirstOrDefault();
                var byGroup = t.GroupCode is null ? null
                    : mine.Where(i => i.ItemKind == "GROUP" && string.Equals(i.GroupCode, t.GroupCode, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.IncludeYN).FirstOrDefault();
                if ((byType ?? byGroup)?.IncludeYN == true) set.Add(t.DocTypeId);
            }
            _phaseTypes[p.PhaseCode] = set;
        }
        _governed = Phases.Where(p => p.Status != "CANCELLED").SelectMany(p => _phaseTypes[p.PhaseCode]).ToHashSet();
    }

    // ------------------------------------------------------------------ places
    /// <summary>Where a person or office is, for matching scope rules.</summary>
    public sealed record Place(string? Geo, string? Country, string? Region, string? State, string? Location, string? Rollup)
    {
        public static readonly Place Nowhere = new(null, null, null, null, null, null);
    }

    public Place PlaceOf(LocationRow l) => new(l.GeoRegion, l.CountryCode, l.RegionCode, l.StateKey, l.LocationCode, l.RollupMainCode);

    /// <summary>The employee's home office (its region, state and main location from the location master); without an office,
    /// the employee's country / GeoRegion only (so COUNTRY / GEO / GLOBAL rules still match).</summary>
    public Place PlaceOf(EmpRow e) =>
        e.LocationCode is not null && _loc.TryGetValue(e.LocationCode, out var l)
            ? new(l.GeoRegion ?? e.GeoRegion, l.CountryCode ?? e.CountryCode, l.RegionCode, l.StateKey ?? e.StateKey, l.LocationCode, l.RollupMainCode)
            : new(e.GeoRegion, e.CountryCode, null, e.StateKey, e.LocationCode, null);

    public LocationRow? Location(string? code) => code is not null && _loc.TryGetValue(code, out var l) ? l : null;

    // ------------------------------------------------------------------ phases
    public RolloutPhase? Phase(string? code) => code is not null && _phase.TryGetValue(code, out var p) ? p : null;
    public static bool IsLiveStatus(string? status) => status is "PILOT" or "LIVE" or "COMPLETE";

    private static int Rank(PhaseScope s, Place p, Func<string, string?, bool> inArea) => s.ScopeLevel switch
    {
        "LOCATION" when Eq(s.ScopeValue, p.Location) => 1,
        "LOCATION" when Eq(s.ScopeValue, p.Rollup) => 2,
        "AREA" when inArea(s.ScopeValue ?? "", p.Location) || inArea(s.ScopeValue ?? "", p.Rollup) => 3,
        "STATE" when Eq(s.ScopeValue, p.State) => 4,
        "REGION" when Eq(s.ScopeValue, p.Region) => 5,
        "COUNTRY" when Eq(s.ScopeValue, p.Country) => 6,
        "GEO" when Eq(s.ScopeValue, p.Geo) => 7,
        "GLOBAL" => 8,
        _ => 0
    };

    private static bool Eq(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool InArea(string area, string? location) =>
        location is not null && Areas.Any(a => a.ActiveYN && Eq(a.AreaCode, area) && a.Locations.Contains(location, StringComparer.OrdinalIgnoreCase));

    /// <summary>The rule of a phase that decides for this place (most specific; off wins a tie), or null = no rule (off).</summary>
    public PhaseScope? RuleFor(string phase, Place p) =>
        Scopes.Where(s => s.PhaseCode.Equals(phase, StringComparison.OrdinalIgnoreCase))
              .Select(s => (S: s, R: Rank(s, p, InArea)))
              .Where(x => x.R > 0)
              .OrderBy(x => x.R).ThenBy(x => x.S.EnabledYN)
              .Select(x => x.S)
              .FirstOrDefault();

    public bool PhaseLive(string phase, Place p)
    {
        if (Phase(phase) is not { } ph || !IsLiveStatus(ph.Status)) return false;
        var rule = RuleFor(phase, p);
        return rule is { EnabledYN: true } && (rule.GoLive is null || rule.GoLive.Value.Date <= Today);
    }

    /// <summary>Why a phase is on / off at a place (matrix tooltips).</summary>
    public string Explain(string phase, Place p)
    {
        var ph = Phase(phase);
        var rule = RuleFor(phase, p);
        var where = rule is null ? "no scope rule" : $"{LevelLabel(rule.ScopeLevel)}{(rule.ScopeValue is null ? "" : " " + rule.ScopeValue)} {(rule.EnabledYN ? "on" : "off")}";
        if (ph is null) return "unknown phase";
        if (!IsLiveStatus(ph.Status)) return $"{ph.Status.ToLowerInvariant()} · {where}";
        if (rule is { EnabledYN: true, GoLive: DateTime d } && d.Date > Today) return $"from {d:yyyy-MM-dd} · {where}";
        return where;
    }

    // ------------------------------------------------------------------ credential types
    public IReadOnlyCollection<int> TypesOf(string phase) => _phaseTypes.TryGetValue(phase, out var s) ? s : [];
    /// <summary>In a phase that is live now (pilot / live / complete), anywhere. Without roll-out tables every type counts.</summary>
    public bool InLivePhase(int docTypeId) =>
        !Installed || Phases.Any(p => IsLiveStatus(p.Status) && _phaseTypes[p.PhaseCode].Contains(docTypeId));
    public bool Governed(int docTypeId) => !Installed || _governed.Contains(docTypeId);
    public List<RolloutPhase> PhasesOfType(int docTypeId) =>
        Phases.Where(p => _phaseTypes.TryGetValue(p.PhaseCode, out var s) && s.Contains(docTypeId)).ToList();

    /// <summary>Catalog Active, and (when the type is in a phase) a live phase covers it at this place.</summary>
    public bool TypeAvailable(DocType t, Place p) =>
        t.ActiveYN && (!Installed || !_governed.Contains(t.DocTypeId)
                       || Phases.Any(ph => _phaseTypes[ph.PhaseCode].Contains(t.DocTypeId) && PhaseLive(ph.PhaseCode, p)));

    public bool TypeAvailable(int docTypeId, Place p) => _types.TryGetValue(docTypeId, out var t) ? TypeAvailable(t, p) : !Installed;
    public bool TypeAvailable(DocType t, EmpRow e) => TypeAvailable(t, PlaceOf(e));
    public bool TypeAvailable(int docTypeId, EmpRow e) => TypeAvailable(docTypeId, PlaceOf(e));

    /// <summary>Message when a type is not available for the person (null = available).</summary>
    public string? WhyNot(DocType t, EmpRow e)
    {
        if (!t.ActiveYN) return "inactive in the credential catalog";
        if (TypeAvailable(t, e)) return null;
        var p = PhasesOfType(t.DocTypeId).Where(x => x.Status != "CANCELLED").ToList();
        return p.Count == 0 ? "not in a roll-out phase"
            : $"not rolled out at {e.LocationName ?? e.CountryName ?? e.CountryCode ?? "this place"} yet ({string.Join(", ", p.Select(x => $"{x.PhaseCode} {x.Status.ToLowerInvariant()}"))})";
    }

    // ------------------------------------------------------------------ features
    public AppFeature? Feature(string code) => Features.FirstOrDefault(f => f.FeatureCode.Equals(code, StringComparison.OrdinalIgnoreCase));

    public List<RolloutPhase> PhasesOfFeature(string feature) =>
        Phases.Where(p => Items.Any(i => i.ItemKind == "FEATURE" && i.PhaseCode.Equals(p.PhaseCode, StringComparison.OrdinalIgnoreCase)
                                         && string.Equals(i.FeatureCode, feature, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Switched on (catalog) and its credential type is available at this place.</summary>
    public bool FeatureLive(string feature, Place p)
    {
        if (Feature(feature) is not { ActiveYN: true, EnabledYN: true } f) return false;
        return f.ParentDocTypeId is not int parent || TypeAvailable(parent, p);
    }

    public IEnumerable<AppFeature> FeaturesOf(int docTypeId) => Features.Where(f => f.ActiveYN && f.ParentDocTypeId == docTypeId);

    /// <summary>Live at any active office the predicate accepts (e.g. the top-bar scope).</summary>
    public bool FeatureLiveAnywhere(string feature, Func<LocationRow, bool>? where = null) =>
        Locations.Where(l => l.ActiveYN && (where?.Invoke(l) ?? true)).Any(l => FeatureLive(feature, PlaceOf(l)));

    // ------------------------------------------------------------------ labels
    public static string LevelLabel(string level) => level switch
    {
        "GLOBAL" => "Global",
        "GEO" => "GeoRegion",
        "COUNTRY" => "Country",
        "REGION" => "Region",
        "STATE" => "State",
        "AREA" => "Area",
        "LOCATION" => "Office",
        _ => level
    };

    public static string StatusChip(string status) => status switch
    {
        "LIVE" or "COMPLETE" => "ok",
        "PILOT" => "info",
        "BUILD" => "warn",
        "ON_HOLD" or "CANCELLED" => "bad",
        _ => "neutral"
    };

    public static string StatusLabel(string status) => status switch
    {
        "PLANNED" => "Planned",
        "BUILD" => "Build",
        "PILOT" => "Pilot · on",
        "LIVE" => "Live · on",
        "COMPLETE" => "Complete · on",
        "ON_HOLD" => "On hold",
        "CANCELLED" => "Cancelled",
        _ => status
    };
}
