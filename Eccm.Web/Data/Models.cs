namespace Eccm.Web.Data;

/// <summary>One credential as eccm.v_credential_register returns it, plus a few base-table columns.</summary>
public sealed class CredRow
{
    public int CredentialId { get; set; }
    public int? SpItemId { get; set; }
    public int DocTypeId { get; set; }
    public string DocCode { get; set; } = "";
    public string DocName { get; set; } = "";
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public int? CertBodyId { get; set; }
    public string? CertBodyName { get; set; }
    public string? CertificateNumber { get; set; }
    public DateTime IssuedOn { get; set; }
    public DateTime? ExpiresOn { get; set; }
    public bool ApprovedYN { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedOn { get; set; }
    public bool NoFollowUpYN { get; set; }
    public string? Remarks { get; set; }
    public string ExpiryStatus { get; set; } = "";
    public int? DaysToExpiry { get; set; }
    public int EmployeeId { get; set; }
    public string HrId { get; set; } = "";
    public string? MdmEmployeeId { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? WorkEmail { get; set; }
    public bool EmployeeActiveYN { get; set; }
    public string? GeoRegion { get; set; }
    public string? CountryCode { get; set; }
    public string? CountryName { get; set; }
    public string? StateCode { get; set; }
    public string? StateName { get; set; }
    public string? StateKey { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? ScopeLevel { get; set; }
    public string? ScopeValue { get; set; }
    public string? ScopeLabel { get; set; }
    public int FileCount { get; set; }
    public string SourceSystem { get; set; } = "SP";
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
    /// <summary>Details corrected by an admin in ECCM (sql\07); the SharePoint loader keeps them.</summary>
    public bool EditedInEccmYN { get; set; }
    public string? EditedBy { get; set; }
    public DateTime? EditedOn { get; set; }

    public string Name => $"{FirstName} {LastName}".Trim();
    public string Label => string.IsNullOrEmpty(CategoryName) ? DocName : $"{DocName} · {CategoryName}";
    public string Where => LocationName ?? CountryName ?? CountryCode ?? "—";
    /// <summary>Days to expiry measured against <paramref name="on"/> (null = no expiry date).</summary>
    public int? DaysLeft(DateTime on) => ExpiresOn is null ? null : (int)(ExpiresOn.Value.Date - on.Date).TotalDays;
    public bool FromSharePoint => string.Equals(SourceSystem, "SP", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One employee as eccm.v_employee_register returns it.</summary>
public sealed class EmpRow
{
    public int EmployeeId { get; set; }
    public int? SpEmployeeId { get; set; }
    public string HrId { get; set; } = "";
    public string? MdmEmployeeId { get; set; }
    public string? WorkdayWorkerId { get; set; }
    public string MatchStatus { get; set; } = "";
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? WorkEmail { get; set; }
    public bool ActiveYN { get; set; }
    public DateTime? TerminationDate { get; set; }
    public string SourceSystem { get; set; } = "SP";
    public string? GeoRegion { get; set; }
    public string? CountryCode { get; set; }
    public string? CountryName { get; set; }
    public string? StateCode { get; set; }
    public string? StateName { get; set; }
    public string? StateKey { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? JobTitle { get; set; }
    public string? Department { get; set; }
    /// <summary>HR function: census customArea3 (LAB, OPS, INSPECTOR, ...).</summary>
    public string? FunctionCode { get; set; }
    public bool DgShipperYN { get; set; }
    public bool IfiaEligibleYN { get; set; }
    public bool IfiaHolderYN { get; set; }
    public DateTime? IfiaDate { get; set; }
    public DateTime? CreatedOn { get; set; }
    public DateTime? ModifiedOn { get; set; }

    public string Name => $"{FirstName} {LastName}".Trim();
    public string Where => LocationName ?? CountryName ?? CountryCode ?? "—";
    public bool InMdm => MatchStatus.StartsWith("MDM", StringComparison.OrdinalIgnoreCase) || MatchStatus.StartsWith("WD", StringComparison.OrdinalIgnoreCase);
    public string SourceLabel => InMdm ? "MDM" : "Directory";
}

public sealed class FileRow
{
    public int FileId { get; set; }
    public int CredentialId { get; set; }
    public string SourceFileName { get; set; } = "";
    public string BlobAccount { get; set; } = "";
    public string BlobContainer { get; set; } = "";
    public string BlobPath { get; set; } = "";
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public string DataClass { get; set; } = "C2";
    public string? LifecycleStatus { get; set; }
    public string? TierTarget { get; set; }
    public string? BlobTier { get; set; }
    public bool LegalHoldYN { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    // credential / employee (for the access check and the documents tab)
    public int EmployeeId { get; set; }
    public int DocTypeId { get; set; }
    public string DocCode { get; set; } = "";
    public string? CategoryName { get; set; }
    public string? CertificateNumber { get; set; }
    public bool ApprovedYN { get; set; }
    public string? GeoRegion { get; set; }
    public string? CountryCode { get; set; }
    public string? StateKey { get; set; }
    public string? LocationCode { get; set; }
}

public sealed class DocType
{
    public int DocTypeId { get; set; }
    public string DocCode { get; set; } = "";
    public string DocName { get; set; } = "";
    public int? ValidityMonths { get; set; }
    public bool HasCategoriesYN { get; set; }
    public string ScopeLevel { get; set; } = "GLOBAL";
    public string? DefaultScopeValue { get; set; }
    public string DataClass { get; set; } = "C2";
    public bool ActiveYN { get; set; }
    public string? Family { get; set; }
    public int? RenewalLeadDays { get; set; }
    public string? ImageUpload { get; set; }
    public string? VerifierRole { get; set; }
    public string? Phase { get; set; }
    /// <summary>Employees may upload this type themselves on /me (catalog checkbox).</summary>
    public bool SelfUploadYN { get; set; }
    /// <summary>Employee flag (e.g. DG_SHIPPER "DG shipper"): only flagged people are in this programme; set on the employee card.
    /// Null = no flag: the population comes from "Applies to" (required rules) plus everyone holding one.</summary>
    public string? EmployeeFlagCode { get; set; }
    public string? EmployeeFlagLabel { get; set; }
    // sql\08 credential hierarchy: Group (L1) > Type (L2) > Variant (L3, inf_doc_categories)
    public string? GroupCode { get; set; }
    public string? GroupName { get; set; }
    public int? GroupSort { get; set; }
    /// <summary>Other scope levels a credential of this type may use (comma list, e.g. "PORT,CITY,STATE,COUNTRY"); null = ScopeLevel only.</summary>
    public string? AllowedScopeLevels { get; set; }
    /// <summary>ECCM owns the row: the SharePoint loader never updates it.</summary>
    public bool EccmOwnedYN { get; set; }
    public DocType Clone() => (DocType)MemberwiseClone();
    public bool HasFlag => !string.IsNullOrWhiteSpace(EmployeeFlagCode);
    public string FlagLabel => string.IsNullOrWhiteSpace(EmployeeFlagLabel) ? (EmployeeFlagCode ?? "") : EmployeeFlagLabel!;
    public int Credentials { get; set; }
}

/// <summary>L1 Credential Group (eccm.inf_doc_groups): the security profile of every type in it.</summary>
public sealed class DocGroup
{
    public string GroupCode { get; set; } = "";
    public string GroupName { get; set; } = "";
    public string? GroupDescription { get; set; }
    public string DataClass { get; set; } = "C2";
    public bool ConfidentialYN { get; set; }
    public string? BlobContainer { get; set; }
    public string? MaskLabel { get; set; }
    public int SortOrder { get; set; }
    public bool ActiveYN { get; set; } = true;
}

/// <summary>eccm.cfg_group_access: what a role sees of a group - NONE / STATUS / DETAILS / FILES, upload, approve.</summary>
public sealed class GroupAccess
{
    public string GroupCode { get; set; } = "";
    public string RoleCode { get; set; } = "";
    public string AccessLevel { get; set; } = "STATUS";
    public bool UploadYN { get; set; }
    public bool ApproveYN { get; set; }
    public string? Note { get; set; }
}

/// <summary>L3 Variant (table eccm.inf_doc_categories, labelled "Variant" in the app).</summary>
public sealed class DocCategory
{
    public int CategoryId { get; set; }
    public int DocTypeId { get; set; }
    public string? CategoryName { get; set; }
    public string? ScopeLevel { get; set; }
    public string? DefaultScopeValue { get; set; }
    public int? ValidityMonths { get; set; }
    public bool ActiveYN { get; set; } = true;
    public int Credentials { get; set; }
}

public sealed class CertBody
{
    public int CertBodyId { get; set; }
    public string CertBodyName { get; set; } = "";
    public string? CountryCode { get; set; }
    public bool ActiveYN { get; set; }
    /// <summary>doc_type_id the issuer is linked to (eccm.cfg_doc_type_cert_bodies).</summary>
    public int? DocTypeId { get; set; }
    public string? LinkSource { get; set; }
}

/// <summary>Who a credential type applies to: a function (LAB / OPS / INSPECTOR ...) or a job title.</summary>
/// <summary>eccm.employee_flags row (SharePoint flags; source_system ECCM = set on the employee card, the loader leaves it).</summary>
public sealed class EmpFlag
{
    public int EmployeeId { get; set; }
    public string FlagCode { get; set; } = "";
    public bool FlagYN { get; set; }
    public DateTime? FlagDate { get; set; }
    public string SourceSystem { get; set; } = "SP";
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
}

public sealed class AppliesRule
{
    public int AppliesId { get; set; }
    public int DocTypeId { get; set; }
    public string AppliesBy { get; set; } = "FUNCTION";     // ALL | FUNCTION | JOB_TITLE  (value * = all of them)
    public string AppliesValue { get; set; } = "";
    public string Requirement { get; set; } = "REQUIRED";   // REQUIRED | OPTIONAL
    public bool ActiveYN { get; set; } = true;
    public bool IsAll => AppliesValue.Trim() == "*";
    public string Label => AppliesBy switch
    {
        "ALL" => "All employees",
        "FUNCTION" => IsAll ? "All functions" : "Function · " + AppliesValue,
        _ => IsAll ? "All job titles" : "Job title · " + AppliesValue
    };
}

public sealed class LocationRow
{
    public string LocationCode { get; set; } = "";
    public string LocationName { get; set; } = "";
    public string? LocationClass { get; set; }
    public string? CountryCode { get; set; }
    public string? GeoRegion { get; set; }
    public string? RegionCode { get; set; }
    public string? RollupMainCode { get; set; }
    /// <summary>US state ISO (US-NJ) of the office, for STATE scope rules.</summary>
    public string? StateKey { get; set; }
    public bool ActiveYN { get; set; }
}

public sealed class TerminalRow
{
    public int TerminalId { get; set; }
    public string TerminalName { get; set; } = "";
    public string? PortName { get; set; }
    public string? CountryCode { get; set; }
    public string? StateCode { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
}

public sealed class UserRight
{
    public int RightsId { get; set; }
    public string Principal { get; set; } = "";
    public string PrincipalType { get; set; } = "USER";
    public string ScopeLevel { get; set; } = "LOCATION";
    public string? ScopeValue { get; set; }
    public int? DocTypeId { get; set; }
    public string? DocCode { get; set; }
    /// <summary>Grant on one Credential Group (sql\08); with DocTypeId null. v_user_rights_effective also fills it from the type.</summary>
    public string? GroupCode { get; set; }
    public bool GroupGrantYN { get; set; }
    public bool EditYN { get; set; }
    /// <summary>May verify (approve / reject) credentials of this type in this scope (05 / 06 column).</summary>
    public bool ApproveYN { get; set; }
    public bool FilesYN { get; set; } = true;
    public bool ActiveYN { get; set; } = true;
    // 06 security model
    /// <summary>STEWARD | VIEWER | ELIG | PRIVACY (ADMIN = Entra group; SELF / MANAGER automatic).</summary>
    public string RoleCode { get; set; } = "STEWARD";
    public string? RoleName { get; set; }
    /// <summary>May open C4 (health) files.</summary>
    public bool SensitiveYN { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public string? DelegatedFrom { get; set; }
    public string? GrantReason { get; set; }
    // effective (v_user_rights_effective: grant flag AND role permission); false on raw cfg_user_rights rows
    public bool CanEdit { get; set; }
    public bool CanApprove { get; set; }
    public bool CanViewFile { get; set; }
    public bool CanViewSensitive { get; set; }
    public bool CanEditCatalog { get; set; }
    /// <summary>v_user_rights_effective.can_admin_privacy (role permission PRIVACY_ADMIN).</summary>
    public bool CanAdminPrivacy { get; set; }
    public bool CanEditSiteReq { get; set; }
    public bool CanExport { get; set; }
    /// <summary>Role allows DELEGATE (v_user_rights_effective.can_delegate): may name a backup for this grant (Admin > Delegations).</summary>
    public bool CanDelegate { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
}

public sealed class AccessReviewRow
{
    public int RightsId { get; set; }
    public DateTime? LastActivityUtc { get; set; }
    public bool ReviewDueYN { get; set; }
    public bool ExpiredYN { get; set; }
}

public sealed class ShipmentRow
{
    public int ShipmentId { get; set; }
    public string ShipmentNo { get; set; } = "";
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? CountryCode { get; set; }
    public string? GeoRegion { get; set; }
    public DateTime ShipDate { get; set; }
    public int CategoryId { get; set; }
    public string? ModeName { get; set; }
    public string? FileNumber { get; set; }
    public string? UnNumber { get; set; }
    public string? ProperShippingName { get; set; }
    public string? Carrier { get; set; }
    public string? TrackingNo { get; set; }
    public string? Destination { get; set; }
    public string? Clients { get; set; }
    public int? ShipperEmployeeId { get; set; }
    public string? ShipperName { get; set; }
    public string? ShipperHrId { get; set; }
    public int? CheckerEmployeeId { get; set; }
    public string? CheckerName { get; set; }
    public string? CheckerHrId { get; set; }
    public string State { get; set; } = "DRAFT";
    public string? StateReason { get; set; }
    public string? CheckedBy { get; set; }
    public DateTime? CheckedOn { get; set; }
    public string? AttestedBy { get; set; }
    public DateTime? AttestedOn { get; set; }
    public int NoAnswers { get; set; }
    public int EvidenceFiles { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }

    public bool IsOpen => State is "DRAFT" or "AWAITING_CHECK" or "AWAITING_ATTESTATION";
    public bool IsLocked => State is "SHIPPED" or "REJECTED" or "CANCELLED";
}

public sealed class ChecklistItem
{
    public int ItemId { get; set; }
    public string GroupName { get; set; } = "";
    public int GroupSort { get; set; }
    public string ItemText { get; set; } = "";
    public string? DgrRef { get; set; }
}

public sealed class ShipmentAnswer
{
    public int ItemId { get; set; }
    public string? ShipperAnswer { get; set; }
    public string? CheckerAnswer { get; set; }
}

public sealed class EvidenceType
{
    public int EvidenceTypeId { get; set; }
    public string EvidenceName { get; set; } = "";
    public bool RequiredYN { get; set; }
    public int SortOrder { get; set; }
}

public sealed class EvidenceRow
{
    public int EvidenceId { get; set; }
    public int ShipmentId { get; set; }
    public int EvidenceTypeId { get; set; }
    public string SourceFileName { get; set; } = "";
    public string BlobAccount { get; set; } = "";
    public string BlobContainer { get; set; } = "";
    public string BlobPath { get; set; } = "";
    public string? ContentType { get; set; }
    public long? SizeBytes { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedOn { get; set; }
}

public sealed class SiteRequirement
{
    public int RequirementId { get; set; }
    public string SiteLevel { get; set; } = "TERMINAL";
    public string SiteValue { get; set; } = "";
    public string? SiteLabel { get; set; }
    public int DocTypeId { get; set; }
    public string? DocName { get; set; }
    public int? CategoryId { get; set; }
    public string? CategoryName { get; set; }
    public string Requirement { get; set; } = "MANDATORY";
    public string? Notes { get; set; }
    public bool ActiveYN { get; set; } = true;
}

public sealed class PrivacyRule
{
    public int RuleId { get; set; }
    public string RegionName { get; set; } = "";
    public string? CountryCodes { get; set; }
    public string? Law { get; set; }
    public string? HealthC4 { get; set; }
    public string? IdC3 { get; set; }
    public bool C3ImagesAllowedYN { get; set; } = true;
    public string? Retention { get; set; }
    public string? RequestDeadline { get; set; }
    public string? Transfer { get; set; }
    public string? NoticeVersion { get; set; }
    public string RuleStatus { get; set; } = "DRAFT";
    public string? ConfirmedBy { get; set; }
    public DateTime? ConfirmedOn { get; set; }
    public int SortOrder { get; set; }

    public bool Covers(string? countryCode) =>
        countryCode is not null && (CountryCodes ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Contains(countryCode, StringComparer.OrdinalIgnoreCase);
}

public sealed class RetentionPolicy
{
    public int PolicyId { get; set; }
    public int? DocTypeId { get; set; }
    public string? DocCode { get; set; }
    public string? CountryCode { get; set; }
    public int? ColdAfterDays { get; set; }
    public int? ArchiveAfterDays { get; set; }
    public int? PurgeAfterDaysNoncurrent { get; set; }
    public int? PurgeAfterDaysLeaving { get; set; }
    public string? LegalBasis { get; set; }
    public string PolicyStatus { get; set; } = "DRAFT";
}

public sealed class AuditRow
{
    public long AuditId { get; set; }
    public DateTime EventUtc { get; set; }
    public string Principal { get; set; } = "";
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public int? EmployeeId { get; set; }
    public string? Detail { get; set; }
    // item the event is about (credential, or the credential of a file), resolved when the log is read
    public int? ItemCredentialId { get; set; }
    public int? ItemSpId { get; set; }
    public string? ItemSource { get; set; }
    public string? EmployeeName { get; set; }
    public string? EmployeeHrId { get; set; }
    /// <summary>CR-000442 (credential or file events), else null.</summary>
    public string? ItemNo => ItemCredentialId is int id ? $"CR-{id:000000}" : null;
}

public sealed class SyncRun
{
    public int RunId { get; set; }
    public DateTime StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public string RunMode { get; set; } = "";
    public string? RunBy { get; set; }
    public string Status { get; set; } = "";
    public string? CountsJson { get; set; }
    public int Exceptions { get; set; }
}

public sealed class SyncException
{
    public int LogId { get; set; }
    public int RunId { get; set; }
    public string Entity { get; set; } = "";
    public int? SpItemId { get; set; }
    public string IssueCode { get; set; } = "";
    public string Severity { get; set; } = "";
    public string? Detail { get; set; }
}

public sealed class RolloutPlan
{
    public int PlanId { get; set; }
    public int Wave { get; set; }
    public string WaveName { get; set; } = "";
    public string PlanLevel { get; set; } = "";
    public string PlanValue { get; set; } = "";
    public string? DocScope { get; set; }
    public bool LoadTerminalsYN { get; set; }
    public DateTime? GoLive { get; set; }
    public string Status { get; set; } = "";
    public string? Notes { get; set; }
}

/// <summary>New credential typed in the app (Add credential / Mobile upload).</summary>
public sealed class NewCredential
{
    public int EmployeeId { get; set; }
    public int DocTypeId { get; set; }
    public int? CategoryId { get; set; }
    public int? CertBodyId { get; set; }
    public string? CertificateNumber { get; set; }
    public DateTime IssuedOn { get; set; } = DateTime.Today;
    public DateTime? ExpiresOn { get; set; }
    public string? ScopeValue { get; set; }
    public string? Remarks { get; set; }
}
