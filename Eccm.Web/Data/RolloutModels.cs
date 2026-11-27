namespace Eccm.Web.Data;

// Roll-out phases (sql\10_eccm_rollout_phases.sql)

/// <summary>eccm.inf_rollout_phases: a user-defined phase (P1, P2, P8 ...).</summary>
public sealed class RolloutPhase
{
    public string PhaseCode { get; set; } = "";
    public string PhaseName { get; set; } = "";
    public string? PhaseDescription { get; set; }
    public int SortOrder { get; set; } = 100;
    public string Status { get; set; } = "PLANNED";
    public DateTime? PlannedStart { get; set; }
    public DateTime? PlannedGoLive { get; set; }
    public DateTime? PlannedFinish { get; set; }
    public DateTime? ActualGoLive { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
    public bool IsOn => Services.Rollout.IsLiveStatus(Status);
    public RolloutPhase Clone() => (RolloutPhase)MemberwiseClone();
}

/// <summary>eccm.cfg_phase_items: WHAT a phase rolls out - a credential GROUP, a credential TYPE or an app FEATURE.</summary>
public sealed class PhaseItem
{
    public int ItemId { get; set; }
    public string PhaseCode { get; set; } = "";
    public string ItemKind { get; set; } = "TYPE";     // GROUP | TYPE | FEATURE
    public string? GroupCode { get; set; }
    public int? DocTypeId { get; set; }
    public string? FeatureCode { get; set; }
    /// <summary>0 = exclude this type from a group item of the same phase.</summary>
    public bool IncludeYN { get; set; } = true;
    public string? Notes { get; set; }
}

/// <summary>eccm.cfg_phase_scope: WHERE a phase is switched on / off (most specific rule wins).</summary>
public sealed class PhaseScope
{
    public int ScopeId { get; set; }
    public string PhaseCode { get; set; } = "";
    public string ScopeLevel { get; set; } = "COUNTRY";   // GLOBAL | GEO | COUNTRY | REGION | STATE | AREA | LOCATION
    public string? ScopeValue { get; set; }
    public bool EnabledYN { get; set; } = true;
    public DateTime? GoLive { get; set; }
    public bool LoadTerminalsYN { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
    public PhaseScope Clone() => (PhaseScope)MemberwiseClone();
}

/// <summary>eccm.inf_areas + map_area_locations: a named group of offices (each office also covers its sub-locations).</summary>
public sealed class AreaRow
{
    public string AreaCode { get; set; } = "";
    public string AreaName { get; set; } = "";
    public string? AreaDescription { get; set; }
    public bool ActiveYN { get; set; } = true;
    public List<string> Locations { get; set; } = [];
}

/// <summary>eccm.inf_app_features: an app module that belongs to a credential type (DG_SHIPMENTS under DG) with an on / off switch;
/// live where it is switched on and its type is available (rolled out).</summary>
public sealed class AppFeature
{
    public string FeatureCode { get; set; } = "";
    public string FeatureName { get; set; } = "";
    public string? FeatureDescription { get; set; }
    public int? ParentDocTypeId { get; set; }
    public string? AppRoute { get; set; }
    /// <summary>The switch (Credential catalog -> the type's Features line).</summary>
    public bool EnabledYN { get; set; }
    public bool ActiveYN { get; set; } = true;
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
}
