using Dapper;

namespace Eccm.Web.Data;

/// <summary>ECCM 0.2.0 (sql\app\11): sign-in log, release log and delegations (Admin group of the side rail).
/// Before sql\11 has run the reads return null (page shows "run sql\app\11") instead of failing.</summary>
public sealed class AdminLogRepository(Db db)
{
    private static bool Missing(Microsoft.Data.SqlClient.SqlException ex) => ex.Number is 208 or 207;

    // ------------------------------------------------------------------ sign-in log
    public async Task<List<SignInRow>?> SignInsAsync(int days, string? who, string? result, int top = 1000)
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<SignInRow>(
                @"SELECT TOP (@top) sign_in_id, event_utc, principal, display_name, result, auth_mode, client_ip, user_agent, detail
                  FROM eccm.log_sign_in
                  WHERE event_utc >= DATEADD(day, -@days, SYSUTCDATETIME())
                    AND (@who IS NULL OR principal LIKE '%' + @who + '%' OR display_name LIKE '%' + @who + '%')
                    AND (@result IS NULL OR result = @result)
                  ORDER BY sign_in_id DESC",
                new { top, days, who = string.IsNullOrWhiteSpace(who) ? null : who.Trim(), result = string.IsNullOrWhiteSpace(result) ? null : result })).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (Missing(ex)) { return null; }
    }

    // ------------------------------------------------------------------ release log
    public async Task<List<ReleaseRow>?> ReleasesAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            var rels = (await cn.QueryAsync<ReleaseRow>(
                @"SELECT release_id, version, status, notes, prepared_on, released_on, git_tag, git_commit FROM eccm.adm_app_release
                  ORDER BY CASE status WHEN N'Open' THEN 0 WHEN N'Prepared' THEN 1 ELSE 2 END, COALESCE(released_on, prepared_on, created_on) DESC")).ToList();
            var changes = (await cn.QueryAsync<ReleaseChange>(
                @"SELECT change_id, release_id, changed_on, change_type, area, title, details, db_script, source_ref
                  FROM eccm.adm_release_change ORDER BY changed_on DESC, change_id DESC")).ToList();
            foreach (var r in rels) r.Changes = changes.Where(c => c.ReleaseId == r.ReleaseId).ToList();
            return rels;
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (Missing(ex)) { return null; }
    }

    // ------------------------------------------------------------------ delegations (dated copies of one grant)
    /// <summary>Delegated grants (cfg_user_rights.delegated_from set); all for admins, else those given or received by <paramref name="principals"/>.</summary>
    public async Task<List<DelegationRow>> DelegationsAsync(IReadOnlyList<string>? principals)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<DelegationRow>(
            @"SELECT r.rights_id, r.principal AS backup_principal, r.delegated_from, r.role_code, r.scope_level, r.scope_value,
                     d.doc_code, r.group_code, r.edit_YN, r.approve_YN, r.files_YN, r.sensitive_YN, r.valid_from, r.valid_to,
                     r.grant_reason, r.active_YN, r.createdBy, r.createdOn, r.modifiedBy, r.modifiedOn
              FROM eccm.cfg_user_rights r LEFT JOIN eccm.inf_doc_types d ON d.doc_type_id = r.doc_type_id
              WHERE r.delegated_from IS NOT NULL
                AND (@all = 1 OR r.principal IN @principals OR r.delegated_from IN @principals)
              ORDER BY CASE WHEN r.active_YN = 1 AND (r.valid_to IS NULL OR r.valid_to >= CAST(SYSUTCDATETIME() AS date)) THEN 0 ELSE 1 END,
                       r.valid_from DESC, r.rights_id DESC",
            new { all = principals is null ? 1 : 0, principals = principals is { Count: > 0 } ? principals.ToList() : new List<string> { "-" } })).ToList();
    }

    /// <summary>Grants that may be delegated: active, not themselves a delegation, user grants (not Entra groups).
    /// <paramref name="principals"/> null = every grant (admins).</summary>
    public async Task<List<UserRight>> DelegableAsync(IReadOnlyList<string>? principals)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<UserRight>(
            @"SELECT r.*, d.doc_code FROM eccm.cfg_user_rights r LEFT JOIN eccm.inf_doc_types d ON d.doc_type_id = r.doc_type_id
              WHERE r.active_YN = 1 AND r.delegated_from IS NULL AND r.principal_type = 'USER'
                AND (r.valid_to IS NULL OR r.valid_to >= CAST(SYSUTCDATETIME() AS date))
                AND (@all = 1 OR r.principal IN @principals)
              ORDER BY r.principal, r.role_code, r.scope_level",
            new { all = principals is null ? 1 : 0, principals = principals is { Count: > 0 } ? principals.ToList() : new List<string> { "-" } })).ToList();
    }

    /// <summary>Copies grant <paramref name="rightsId"/> for <paramref name="backup"/> from .. to; returns the new rights_id (0 = source not delegable).</summary>
    public async Task<int> DelegateAsync(int rightsId, string backup, DateTime from, DateTime to, string reason, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int?>(
            @"INSERT INTO eccm.cfg_user_rights (principal, principal_type, role_code, scope_level, scope_value, doc_type_id, group_code,
                     edit_YN, approve_YN, files_YN, sensitive_YN, valid_from, valid_to, delegated_from, grant_reason, active_YN, createdBy, createdOn)
              OUTPUT inserted.rights_id
              SELECT @backup, 'USER', role_code, scope_level, scope_value, doc_type_id, group_code,
                     edit_YN, approve_YN, files_YN, sensitive_YN, @from, @to, principal, @reason, 1, @upn, SYSUTCDATETIME()
              FROM eccm.cfg_user_rights
              WHERE rights_id = @rightsId AND active_YN = 1 AND delegated_from IS NULL AND principal_type = 'USER'
                AND (valid_to IS NULL OR valid_to >= @to)",
            new { rightsId, backup = backup.Trim(), from = from.Date, to = to.Date, reason = reason.Trim(), upn }) ?? 0;
    }

    // ------------------------------------------------------------------ team delegations (manager access, sql\11)
    /// <summary>Real managers (eccm.map_manager_access, never delegated rows) and their team size;
    /// <paramref name="principals"/> null = every manager (admins).</summary>
    public async Task<List<(string Principal, int Team)>> TeamsAsync(IReadOnlyList<string>? principals)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<(string, int)>(
            @"SELECT manager_principal, COUNT(DISTINCT employee_id) FROM eccm.map_manager_access
              WHERE @all = 1 OR manager_principal IN @principals
              GROUP BY manager_principal ORDER BY manager_principal",
            new { all = principals is null ? 1 : 0, principals = principals is { Count: > 0 } ? principals.ToList() : new List<string> { "-" } })).ToList();
    }

    /// <summary>Team delegations; all for admins, else those given or received by <paramref name="principals"/>.</summary>
    public async Task<List<TeamDelegationRow>> TeamDelegationsAsync(IReadOnlyList<string>? principals)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<TeamDelegationRow>(
            @"SELECT d.delegation_id, d.manager_principal, d.backup_principal, d.valid_from, d.valid_to, d.reason, d.active_YN,
                     (SELECT COUNT(DISTINCT ma.employee_id) FROM eccm.map_manager_access ma WHERE ma.manager_principal = d.manager_principal) AS team,
                     d.createdBy, d.createdOn, d.modifiedBy, d.modifiedOn
              FROM eccm.cfg_manager_delegations d
              WHERE @all = 1 OR d.manager_principal IN @principals OR d.backup_principal IN @principals
              ORDER BY CASE WHEN d.active_YN = 1 AND d.valid_to >= CAST(SYSUTCDATETIME() AS date) THEN 0 ELSE 1 END,
                       d.valid_from DESC, d.delegation_id DESC",
            new { all = principals is null ? 1 : 0, principals = principals is { Count: > 0 } ? principals.ToList() : new List<string> { "-" } })).ToList();
    }

    /// <summary>Backup gets <paramref name="manager"/>'s team from .. to; returns the new delegation_id (0 = not a manager).</summary>
    public async Task<int> DelegateTeamAsync(string manager, string backup, DateTime from, DateTime to, string reason, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int?>(
            @"INSERT INTO eccm.cfg_manager_delegations (manager_principal, backup_principal, valid_from, valid_to, reason, active_YN, createdBy, createdOn)
              OUTPUT inserted.delegation_id
              SELECT TOP (1) ma.manager_principal, @backup, @from, @to, @reason, 1, @upn, SYSUTCDATETIME()
              FROM eccm.map_manager_access ma WHERE ma.manager_principal = @manager",
            new { manager, backup = backup.Trim(), from = from.Date, to = to.Date, reason = reason.Trim(), upn }) ?? 0;
    }

    public async Task EndTeamDelegationAsync(int delegationId, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.cfg_manager_delegations SET active_YN = 0, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE delegation_id = @delegationId",
            new { delegationId, upn });
    }

    /// <summary>Ends a delegation now (active_YN = 0; the row stays for the audit).</summary>
    public async Task EndDelegationAsync(int rightsId, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.cfg_user_rights SET active_YN = 0, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE rights_id = @rightsId AND delegated_from IS NOT NULL",
            new { rightsId, upn });
    }
}

public sealed class TeamDelegationRow
{
    public int DelegationId { get; set; }
    public string ManagerPrincipal { get; set; } = "";
    public string BackupPrincipal { get; set; } = "";
    public DateTime ValidFrom { get; set; }
    public DateTime ValidTo { get; set; }
    public string Reason { get; set; } = "";
    public bool ActiveYN { get; set; }
    /// <summary>People in the manager's team today (map_manager_access).</summary>
    public int Team { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
}

public sealed class SignInRow
{
    public long SignInId { get; set; }
    public DateTime EventUtc { get; set; }
    public string Principal { get; set; } = "";
    public string? DisplayName { get; set; }
    public string Result { get; set; } = "";
    public string AuthMode { get; set; } = "";
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public string? Detail { get; set; }
}

public sealed class ReleaseRow
{
    public int ReleaseId { get; set; }
    public string Version { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Notes { get; set; }
    public DateTime? PreparedOn { get; set; }
    public DateTime? ReleasedOn { get; set; }
    public string? GitTag { get; set; }
    public string? GitCommit { get; set; }
    public List<ReleaseChange> Changes { get; set; } = [];
}

public sealed class ReleaseChange
{
    public int ChangeId { get; set; }
    public int ReleaseId { get; set; }
    public DateTime ChangedOn { get; set; }
    public string ChangeType { get; set; } = "";
    public string Area { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Details { get; set; }
    public string? DbScript { get; set; }
    public string? SourceRef { get; set; }
}

public sealed class DelegationRow
{
    public int RightsId { get; set; }
    public string BackupPrincipal { get; set; } = "";
    public string DelegatedFrom { get; set; } = "";
    public string RoleCode { get; set; } = "";
    public string ScopeLevel { get; set; } = "";
    public string? ScopeValue { get; set; }
    public string? DocCode { get; set; }
    public string? GroupCode { get; set; }
    public bool EditYN { get; set; }
    public bool ApproveYN { get; set; }
    public bool FilesYN { get; set; }
    public bool SensitiveYN { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public string? GrantReason { get; set; }
    public bool ActiveYN { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? CreatedOn { get; set; }
    public string? ModifiedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
}
