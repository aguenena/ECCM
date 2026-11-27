using Dapper;
using Eccm.Web.Auth;
using Eccm.Web.Services;

namespace Eccm.Web.Data;

/// <summary>Employees, credentials, files and reference data (schema eccm in AmSpecApps).</summary>
public sealed class EccmRepository(Db db)
{
    private const string CredSelect = @"
        SELECT r.credential_id, r.sp_item_id, r.doc_type_id, r.doc_code, r.doc_name, r.category_id, r.category_name,
               c.cert_body_id, r.cert_body_name, r.certificate_number, r.issued_on, r.expires_on,
               r.approved_YN, c.approved_by, c.approved_on, r.no_follow_up_YN, c.remarks,
               r.expiry_status, r.days_to_expiry,
               r.employee_id, r.hr_id, r.mdm_employee_id, r.first_name, r.last_name, r.work_email, r.employee_active_YN,
               r.geo_region, r.country_code, r.country_name, r.state_code, r.state_name, r.state_key,
               r.location_code, r.location_name, r.scope_level, r.scope_value, r.scope_label, r.file_count,
               c.source_system, r.createdBy, r.createdOn, r.modifiedBy, r.modifiedOn,
               c.edited_in_eccm_YN, c.edited_by, c.edited_on";

    // ------------------------------------------------------------------ credentials
    /// <summary>What counts today: latest credential per employee / type / category / scope (v_employee_current_credential).</summary>
    public async Task<List<CredRow>> CurrentCredentialsAsync(UserAccess ua, string? docCode = null)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"{CredSelect}
            FROM eccm.v_employee_current_credential r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE {ua.ScopeSql("r")} {(docCode is null ? "" : "AND r.doc_code = @docCode")}";
        return (await cn.QueryAsync<CredRow>(sql, ua.Params(new { docCode }))).ToList();
    }

    /// <summary>Every credential (current and history) of one employee.</summary>
    public async Task<List<CredRow>> EmployeeCredentialsAsync(UserAccess ua, int employeeId)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"{CredSelect}
            FROM eccm.v_credential_register r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE r.employee_id = @employeeId AND {ua.ScopeSql("r")}
            ORDER BY r.issued_on DESC, r.expires_on DESC, r.credential_id DESC";
        return (await cn.QueryAsync<CredRow>(sql, ua.Params(new { employeeId }))).ToList();
    }

    public async Task<CredRow?> CredentialAsync(UserAccess ua, int credentialId)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"{CredSelect}
            FROM eccm.v_credential_register r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE r.credential_id = @credentialId AND {ua.ScopeSql("r")}";
        return await cn.QuerySingleOrDefaultAsync<CredRow>(sql, ua.Params(new { credentialId }));
    }

    /// <summary>Verification queue: not approved, not rejected; SharePoint rows only while still in date
    /// (hundreds of old IFIA rows were never approved in the PowerApp and are long expired).</summary>
    public async Task<List<CredRow>> PendingCredentialsAsync(UserAccess ua)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"{CredSelect}
            FROM eccm.v_credential_register r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE r.approved_YN = 0
              AND (c.source_system <> 'SP' OR r.expires_on IS NULL OR r.expires_on >= CAST(SYSUTCDATETIME() AS date))
              AND {ua.ScopeSql("r")}
            ORDER BY COALESCE(c.createdOn, c.rcreatedOnUTC)";
        return (await cn.QueryAsync<CredRow>(sql, ua.Params())).ToList();
    }

    public async Task<List<(DateTime? RejectedOn, string? RejectedBy, string? Reason, string Label)>> RejectedForEmployeeAsync(int employeeId)
    {
        using var cn = await db.OpenAsync();
        var rows = await cn.QueryAsync<(DateTime?, string?, string?, string)>(
            @"SELECT c.rejected_on, c.rejected_by, c.reject_reason,
                     CONCAT(d.doc_name, IIF(cat.category_name IS NULL, '', CONCAT(' · ', cat.category_name))) AS label
              FROM eccm.employee_credentials c
              JOIN eccm.inf_doc_types d ON d.doc_type_id = c.doc_type_id
              LEFT JOIN eccm.inf_doc_categories cat ON cat.category_id = c.category_id
              WHERE c.employee_id = @employeeId AND c.rejected_on IS NOT NULL
              ORDER BY c.rejected_on DESC", new { employeeId });
        return rows.ToList();
    }

    public async Task<int> InsertCredentialAsync(NewCredential n, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"INSERT INTO eccm.employee_credentials
                 (sp_item_id, employee_id, doc_type_id, category_id, cert_body_id, certificate_number, issued_on, expires_on,
                  approved_YN, no_follow_up_YN, remarks, scope_value, deleted_YN, source_system,
                  createdBy, createdOn, modifiedBy, modifiedOn)
              OUTPUT INSERTED.credential_id
              VALUES (NULL, @EmployeeId, @DocTypeId, @CategoryId, @CertBodyId, @CertificateNumber, @IssuedOn, @ExpiresOn,
                      0, 0, @Remarks, @ScopeValue, 0, 'ECCM',
                      @upn, SYSUTCDATETIME(), @upn, SYSUTCDATETIME())",
            new { n.EmployeeId, n.DocTypeId, n.CategoryId, n.CertBodyId, n.CertificateNumber, n.IssuedOn, n.ExpiresOn,
                  n.Remarks, n.ScopeValue, upn });
    }

    public async Task<int> ApproveAsync(int credentialId, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteAsync(
            @"UPDATE eccm.employee_credentials
              SET approved_YN = 1, approved_by = @upn, approved_on = CAST(SYSUTCDATETIME() AS date), reviewed_in_eccm_YN = 1,
                  modifiedBy = IIF(source_system = 'SP', modifiedBy, @upn),
                  modifiedOn = IIF(source_system = 'SP', modifiedOn, SYSUTCDATETIME()),
                  rmodifiedOnUTC = SYSUTCDATETIME()
              WHERE credential_id = @credentialId AND approved_YN = 0 AND deleted_YN = 0", new { credentialId, upn });
    }

    /// <summary>Correction of a credential's details by an admin or a steward in scope (any source, pending or verified). Marks the row
    /// edited_in_eccm_YN so the SharePoint loader keeps these values. <paramref name="reverify"/> = true puts a verified record
    /// back in the Verification queue (reviewed_in_eccm_YN = 1, so the loader keeps it unverified). Returns rows changed (0 = deleted / gone).</summary>
    public async Task<int> UpdateCredentialDetailsAsync(int credentialId, int? categoryId, int? certBodyId, string? certificateNumber,
                                                        DateTime issuedOn, DateTime? expiresOn, string? remarks, string upn, bool reverify = false)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteAsync(
            @"UPDATE eccm.employee_credentials
              SET category_id = @categoryId, cert_body_id = @certBodyId, certificate_number = @certificateNumber,
                  issued_on = @issuedOn, expires_on = @expiresOn, remarks = @remarks,
                  edited_in_eccm_YN = 1, edited_by = @upn, edited_on = SYSUTCDATETIME(),
                  approved_YN = IIF(@reverify = 1, 0, approved_YN), approved_by = IIF(@reverify = 1, NULL, approved_by),
                  approved_on = IIF(@reverify = 1, NULL, approved_on), reviewed_in_eccm_YN = IIF(@reverify = 1, 1, reviewed_in_eccm_YN),
                  modifiedBy = IIF(source_system = 'SP', modifiedBy, @upn),
                  modifiedOn = IIF(source_system = 'SP', modifiedOn, SYSUTCDATETIME()),
                  rmodifiedOnUTC = SYSUTCDATETIME()
              WHERE credential_id = @credentialId AND deleted_YN = 0",
            new { credentialId, categoryId, certBodyId, certificateNumber, issuedOn = issuedOn.Date, expiresOn = expiresOn?.Date, remarks, upn, reverify });
    }

    /// <summary>Reject: kept for history, never counts as current (deleted_YN = 1 + reason).</summary>
    public async Task<int> RejectAsync(int credentialId, string upn, string reason)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteAsync(
            @"UPDATE eccm.employee_credentials
              SET deleted_YN = 1, deletedOn = SYSUTCDATETIME(), rejected_by = @upn, rejected_on = SYSUTCDATETIME(),
                  reject_reason = @reason, reviewed_in_eccm_YN = 1, rmodifiedOnUTC = SYSUTCDATETIME()
              WHERE credential_id = @credentialId AND approved_YN = 0 AND deleted_YN = 0", new { credentialId, upn, reason });
    }

    /// <summary>Regions for grants (eccm.inf_regions, 06): code, name, type.</summary>
    public async Task<List<(string Code, string Name, string? Type)>> RegionsAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<(string, string, string?)>(
                "SELECT region_code, ISNULL(region_name, region_code), region_type FROM eccm.inf_regions ORDER BY region_code")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 207) { return []; }
    }

    // ------------------------------------------------------------------ employees
    public async Task<List<EmpRow>> EmployeesAsync(UserAccess ua, bool includeInactive = false)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"SELECT e.* FROM eccm.v_employee_register e
                     WHERE {ua.ScopeSql("e", byDocType: false)} {(includeInactive ? "" : "AND e.active_YN = 1")}
                     ORDER BY e.last_name, e.first_name";
        return (await cn.QueryAsync<EmpRow>(sql, ua.Params())).ToList();
    }

    public async Task<EmpRow?> EmployeeAsync(UserAccess ua, int employeeId)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"SELECT e.* FROM eccm.v_employee_register e WHERE e.employee_id = @employeeId AND {ua.ScopeSql("e", byDocType: false)}";
        return await cn.QuerySingleOrDefaultAsync<EmpRow>(sql, ua.Params(new { employeeId }));
    }

    /// <summary>The signed-in person's own employee record (Mobile "My credentials"), by work e-mail. Not scope-limited.</summary>
    public async Task<EmpRow?> EmployeeByEmailAsync(string email)
    {
        using var cn = await db.OpenAsync();
        return await cn.QueryFirstOrDefaultAsync<EmpRow>(
            "SELECT TOP 1 e.* FROM eccm.v_employee_register e WHERE e.work_email = @email ORDER BY e.active_YN DESC, e.employee_id DESC",
            new { email });
    }

    /// <summary>System lookup (eligibility API): by ECCM employee id, HR id, census id or Workday worker id. Not scope-limited.</summary>
    public async Task<EmpRow?> EmployeeByKeyAsync(string key)
    {
        using var cn = await db.OpenAsync();
        int.TryParse(key, out var id);
        return await cn.QueryFirstOrDefaultAsync<EmpRow>(
            @"SELECT TOP 1 e.* FROM eccm.v_employee_register e
              WHERE e.hr_id = @key OR e.mdm_employee_id = @key OR e.workday_worker_id = @key OR (@id > 0 AND e.employee_id = @id)
              ORDER BY e.active_YN DESC, e.employee_id DESC", new { key, id });
    }

    /// <summary>Own credentials (Mobile) - the person always sees their own records.</summary>
    public async Task<List<CredRow>> OwnCredentialsAsync(int employeeId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<CredRow>($@"{CredSelect}
            FROM eccm.v_employee_current_credential r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE r.employee_id = @employeeId", new { employeeId })).ToList();
    }

    /// <summary>All own credentials, current and history, newest first (self-service). Not scope-limited.</summary>
    public async Task<List<CredRow>> OwnAllCredentialsAsync(int employeeId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<CredRow>($@"{CredSelect}
            FROM eccm.v_credential_register r
            JOIN eccm.employee_credentials c ON c.credential_id = r.credential_id
            WHERE r.employee_id = @employeeId
            ORDER BY r.issued_on DESC, r.expires_on DESC, r.credential_id DESC", new { employeeId })).ToList();
    }

    public async Task<List<EmpRow>> SearchEmployeesAsync(UserAccess ua, string q, int top = 50)
    {
        using var cn = await db.OpenAsync();
        var sql = $@"SELECT TOP (@top) e.* FROM eccm.v_employee_register e
                     WHERE {ua.ScopeSql("e", byDocType: false)}
                       AND (e.hr_id LIKE @like OR e.mdm_employee_id LIKE @like OR e.work_email LIKE @like
                            OR CONCAT(e.first_name, ' ', e.last_name) LIKE @like OR CONCAT(e.last_name, ' ', e.first_name) LIKE @like
                            OR EXISTS (SELECT 1 FROM eccm.employee_credentials c WHERE c.employee_id = e.employee_id
                                       AND c.deleted_YN = 0 AND c.certificate_number = @q)
                            OR EXISTS (SELECT 1 FROM eccm.employee_credentials c WHERE c.employee_id = e.employee_id
                                       AND c.credential_id = @item))       -- item number CR-000442 (also replaced / rejected ones)
                     ORDER BY e.active_YN DESC, e.last_name, e.first_name";
        var item = Fmt.ItemId(q) ?? -1;
        return (await cn.QueryAsync<EmpRow>(sql, ua.Params(new { top, q, like = $"%{q}%", item }))).ToList();
    }

    // ------------------------------------------------------------------ files
    private const string FileSelect = @"
        SELECT f.file_id, f.credential_id, f.source_file_name, f.blob_account, f.blob_container, f.blob_path, f.content_type,
               f.size_bytes, f.data_class, f.lifecycle_status, f.tier_target, f.blob_tier, f.legal_hold_YN, f.createdBy, f.createdOn,
               c.employee_id, c.doc_type_id, d.doc_code, cat.category_name, c.certificate_number, c.approved_YN,
               e.geo_region, e.country_code, e.state_key, e.location_code
        FROM eccm.employee_credential_files f
        JOIN eccm.employee_credentials c ON c.credential_id = f.credential_id
        JOIN eccm.inf_doc_types d        ON d.doc_type_id = c.doc_type_id
        LEFT JOIN eccm.inf_doc_categories cat ON cat.category_id = c.category_id
        JOIN eccm.v_employee_register e  ON e.employee_id = c.employee_id";

    public async Task<List<FileRow>> EmployeeFilesAsync(int employeeId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<FileRow>($"{FileSelect} WHERE f.deleted_YN = 0 AND c.employee_id = @employeeId ORDER BY f.createdOn DESC",
            new { employeeId })).ToList();
    }

    /// <summary>Files of several credentials (Verification queue preview links).</summary>
    public async Task<List<FileRow>> CredentialFilesAsync(IEnumerable<int> credentialIds)
    {
        var ids = credentialIds.Distinct().ToList();
        if (ids.Count == 0) return [];
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<FileRow>($"{FileSelect} WHERE f.deleted_YN = 0 AND f.credential_id IN @ids ORDER BY f.credential_id, f.createdOn",
            new { ids })).ToList();
    }

    public async Task<FileRow?> FileAsync(int fileId)
    {
        using var cn = await db.OpenAsync();
        return await cn.QuerySingleOrDefaultAsync<FileRow>($"{FileSelect} WHERE f.deleted_YN = 0 AND f.file_id = @fileId", new { fileId });
    }

    public async Task<int> InsertFileAsync(int credentialId, string fileName, string account, string container, string path,
                                           string? contentType, long size, string sha256, string dataClass, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"INSERT INTO eccm.employee_credential_files
                 (credential_id, source_file_name, blob_account, blob_container, blob_path, content_type, size_bytes, sha256,
                  data_class, lifecycle_status, tier_target, blob_tier, createdBy, createdOn, modifiedBy, modifiedOn)
              OUTPUT INSERTED.file_id
              VALUES (@credentialId, @fileName, @account, @container, @path, @contentType, @size, @sha256,
                      @dataClass, 'CURRENT', 'hot', 'Hot', @upn, SYSUTCDATETIME(), @upn, SYSUTCDATETIME())",
            new { credentialId, fileName, account, container, path, contentType, size, sha256, dataClass, upn });
    }

    // ------------------------------------------------------------------ reference
    public async Task<List<DocType>> DocTypesAsync()
    {
        using var cn = await db.OpenAsync();
        try
        {
            // sql\08: ordered Group > phase > type
            return (await cn.QueryAsync<DocType>(
                @"SELECT d.*, g.group_name, g.sort_order AS group_sort,
                         (SELECT COUNT(*) FROM eccm.employee_credentials c WHERE c.doc_type_id = d.doc_type_id AND c.deleted_YN = 0) AS credentials
                  FROM eccm.inf_doc_types d LEFT JOIN eccm.inf_doc_groups g ON g.group_code = d.group_code
                  ORDER BY ISNULL(g.sort_order, 999), ISNULL(d.phase, 'P9'), d.doc_type_id")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 207 or 208)   // 08 not run yet
        {
            return (await cn.QueryAsync<DocType>(
                @"SELECT d.*, (SELECT COUNT(*) FROM eccm.employee_credentials c WHERE c.doc_type_id = d.doc_type_id AND c.deleted_YN = 0) AS credentials
                  FROM eccm.inf_doc_types d ORDER BY IIF(d.phase = 'P1', 0, 1), d.doc_type_id")).ToList();
        }
    }

    /// <summary>L1 Credential Groups (sql\08); empty before 08 has run.</summary>
    public async Task<List<DocGroup>> GroupsAsync()
    {
        using var cn = await db.OpenAsync();
        try { return (await cn.QueryAsync<DocGroup>("SELECT * FROM eccm.inf_doc_groups ORDER BY sort_order, group_code")).ToList(); }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208) { return []; }
    }

    public async Task<List<GroupAccess>> GroupAccessAsync()
    {
        using var cn = await db.OpenAsync();
        try { return (await cn.QueryAsync<GroupAccess>("SELECT * FROM eccm.cfg_group_access")).ToList(); }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208) { return []; }
    }

    public async Task<List<DocCategory>> CategoriesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<DocCategory>(
            @"SELECT c.*, (SELECT COUNT(*) FROM eccm.employee_credentials x WHERE x.category_id = c.category_id AND x.deleted_YN = 0) AS credentials
              FROM eccm.inf_doc_categories c ORDER BY c.doc_type_id, c.category_id")).ToList();
    }

    /// <summary>"Issued by" choices: one row per active (type, issuer) link in eccm.cfg_doc_type_cert_bodies.
    /// A type with no links offers no issuers (never the whole list).</summary>
    public async Task<List<CertBody>> CertBodiesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<CertBody>(
            @"SELECT b.cert_body_id, b.cert_body_name, b.country_code, b.active_YN, m.doc_type_id, m.link_source
              FROM eccm.cfg_doc_type_cert_bodies m
              JOIN eccm.inf_certifying_bodies b ON b.cert_body_id = m.cert_body_id
              WHERE m.active_YN = 1 AND b.active_YN = 1
              ORDER BY b.cert_body_name")).ToList();
    }

    /// <summary>Employee flags (all, or one person's).</summary>
    public async Task<List<EmpFlag>> EmployeeFlagsAsync(int? employeeId = null)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<EmpFlag>(
            @"SELECT employee_id, flag_code, flag_YN, flag_date, source_system, modifiedBy, modifiedOn
              FROM eccm.employee_flags WHERE @employeeId IS NULL OR employee_id = @employeeId", new { employeeId })).ToList();
    }

    /// <summary>Set or clear an employee flag from ECCM. The row becomes source_system 'ECCM', so the SharePoint loader never overwrites it.</summary>
    public async Task SetFlagAsync(int employeeId, string flagCode, bool on, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"MERGE eccm.employee_flags AS t
              USING (SELECT @employeeId AS employee_id, @flagCode AS flag_code) AS s
                 ON t.employee_id = s.employee_id AND t.flag_code = s.flag_code
              WHEN MATCHED THEN UPDATE SET flag_YN = @on, source_system = 'ECCM', modifiedBy = @upn, modifiedOn = SYSUTCDATETIME(),
                                           rmodifiedOnUTC = SYSUTCDATETIME()
              WHEN NOT MATCHED THEN INSERT (employee_id, flag_code, flag_YN, source_system, createdBy, createdOn, modifiedBy, modifiedOn)
                                    VALUES (@employeeId, @flagCode, @on, 'ECCM', @upn, SYSUTCDATETIME(), @upn, SYSUTCDATETIME());",
            new { employeeId, flagCode, on, upn });
        await AuditAsync(upn, on ? "FLAG_ON" : "FLAG_OFF", "employee_flags", flagCode, employeeId, flagCode);
    }

    /// <summary>Everything needed to tell who is in which programme.</summary>
    public async Task<Membership> MembershipAsync(int? employeeId = null) =>
        new(await DocTypesAsync(), await AppliesRulesAsync(), await EmployeeFlagsAsync(employeeId));

    /// <summary>Active "applies to" rules of all credential types (eccm.cfg_doc_type_applies_to).</summary>
    public async Task<List<AppliesRule>> AppliesRulesAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<AppliesRule>(
                "SELECT * FROM eccm.cfg_doc_type_applies_to WHERE active_YN = 1 ORDER BY doc_type_id, applies_by, applies_value")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208) { return []; }
    }

    /// <summary>Functions and job titles of active employees, with head count (catalog pickers).</summary>
    public async Task<(List<(string Value, int N)> Functions, List<(string Value, int N)> JobTitles)> RoleValuesAsync()
    {
        using var cn = await db.OpenAsync();
        var f = await cn.QueryAsync<(string, int)>(
            @"SELECT UPPER(LTRIM(RTRIM(function_code))) AS v, COUNT(*) AS n FROM eccm.inf_employees
              WHERE active_YN = 1 AND NULLIF(LTRIM(RTRIM(function_code)), '') IS NOT NULL
              GROUP BY UPPER(LTRIM(RTRIM(function_code))) ORDER BY n DESC");
        var t = await cn.QueryAsync<(string, int)>(
            @"SELECT MIN(LTRIM(RTRIM(job_title))) AS v, COUNT(*) AS n FROM eccm.inf_employees
              WHERE active_YN = 1 AND NULLIF(LTRIM(RTRIM(job_title)), '') IS NOT NULL
              GROUP BY UPPER(LTRIM(RTRIM(job_title))) ORDER BY v");
        return (f.ToList(), t.ToList());
    }

    /// <summary>Every certifying body (catalog: link issuers to a type).</summary>
    public async Task<List<CertBody>> AllCertBodiesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<CertBody>(
            "SELECT cert_body_id, cert_body_name, country_code, active_YN FROM eccm.inf_certifying_bodies WHERE active_YN = 1 ORDER BY cert_body_name")).ToList();
    }

    /// <summary>Same person, type, category and issue date already on file (not deleted)? Returns its label and state.</summary>
    public sealed class Duplicate { public int CredentialId { get; set; } public bool ApprovedYN { get; set; } public string SourceSystem { get; set; } = ""; }

    public async Task<Duplicate?> FindDuplicateAsync(int employeeId, int docTypeId, int? categoryId, DateTime issuedOn, int? exceptCredentialId = null)
    {
        using var cn = await db.OpenAsync();
        var r = await cn.QueryFirstOrDefaultAsync<Duplicate>(
            @"SELECT TOP 1 credential_id, approved_YN, source_system FROM eccm.employee_credentials
              WHERE employee_id = @employeeId AND doc_type_id = @docTypeId AND ISNULL(category_id, 0) = ISNULL(@categoryId, 0)
                AND issued_on = @issuedOn AND deleted_YN = 0 AND credential_id <> ISNULL(@exceptCredentialId, 0)
              ORDER BY approved_YN DESC, credential_id DESC", new { employeeId, docTypeId, categoryId, issuedOn = issuedOn.Date, exceptCredentialId });
        return r;
    }

    /// <summary>Has this exact file (SHA-256) already been uploaded for this person?</summary>
    public async Task<bool> FileHashExistsAsync(int employeeId, string sha256)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"SELECT COUNT(*) FROM eccm.employee_credential_files f JOIN eccm.employee_credentials c ON c.credential_id = f.credential_id
              WHERE c.employee_id = @employeeId AND c.deleted_YN = 0 AND f.deleted_YN = 0 AND f.sha256 = @sha256", new { employeeId, sha256 }) > 0;
    }

    /// <summary>Employee withdraws their own, not yet verified, ECCM upload: soft delete of the credential and its files.</summary>
    public async Task<int> WithdrawOwnAsync(int credentialId, int employeeId, string upn)
    {
        using var cn = await db.OpenAsync();
        using var tx = cn.BeginTransaction();
        var n = await cn.ExecuteAsync(
            @"UPDATE eccm.employee_credentials
              SET deleted_YN = 1, deletedOn = SYSUTCDATETIME(), withdrawn_by = @upn, withdrawn_on = SYSUTCDATETIME(), rmodifiedOnUTC = SYSUTCDATETIME()
              WHERE credential_id = @credentialId AND employee_id = @employeeId
                AND approved_YN = 0 AND deleted_YN = 0 AND source_system = 'ECCM'", new { credentialId, employeeId, upn }, tx);
        if (n > 0)
            await cn.ExecuteAsync(
                @"UPDATE eccm.employee_credential_files SET deleted_YN = 1, deletedOn = SYSUTCDATETIME(), delete_reason = 'WITHDRAWN',
                         rmodifiedOnUTC = SYSUTCDATETIME()
                  WHERE credential_id = @credentialId AND deleted_YN = 0", new { credentialId }, tx);
        tx.Commit();
        return n;
    }

    public async Task<List<LocationRow>> LocationsAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<LocationRow>(
            @"SELECT l.location_code, l.location_name, l.location_class, l.country_code, co.geo_region, l.region_code, l.rollup_main_code,
                     st.state_iso AS state_key, l.active_YN
              FROM eccm.inf_locations l LEFT JOIN eccm.inf_countries co ON co.country_code = l.country_code
              LEFT JOIN eccm.inf_us_states st ON st.state_id = l.state_id
              WHERE l.active_YN = 1 ORDER BY l.location_name")).ToList();
    }

    public async Task<List<TerminalRow>> TerminalsAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<TerminalRow>(
            @"SELECT t.terminal_id, t.terminal_name, t.port_name, t.country_code, s.state_code, t.location_code, l.location_name
              FROM eccm.inf_terminals t
              LEFT JOIN eccm.inf_us_states s ON s.state_id = t.state_id
              LEFT JOIN eccm.inf_locations l ON l.location_code = t.location_code
              WHERE t.active_YN = 1 ORDER BY t.country_code, s.state_code, t.terminal_name")).ToList();
    }

    public async Task<Dictionary<string, string>> CfgAsync()
    {
        using var cn = await db.OpenAsync();
        var rows = await cn.QueryAsync<(string Key, string? Value)>("SELECT cfg_key, cfg_value FROM eccm.cfg");
        return rows.ToDictionary(r => r.Key, r => r.Value ?? "", StringComparer.OrdinalIgnoreCase);
    }

    public async Task<List<PrivacyRule>> PrivacyRulesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<PrivacyRule>("SELECT * FROM eccm.cfg_privacy_rules ORDER BY sort_order, region_name")).ToList();
    }

    public async Task<List<RetentionPolicy>> RetentionPoliciesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<RetentionPolicy>(
            @"SELECT p.*, d.doc_code FROM eccm.cfg_retention_policy p LEFT JOIN eccm.inf_doc_types d ON d.doc_type_id = p.doc_type_id
              WHERE p.active_YN = 1 ORDER BY IIF(p.doc_type_id IS NULL, 0, 1), d.doc_code, p.country_code")).ToList();
    }

    // ------------------------------------------------------------------ sync / audit
    public async Task<List<SyncRun>> SyncRunsAsync(int top = 15)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<SyncRun>(
            @"SELECT TOP (@top) r.run_id, r.started_utc, r.finished_utc, r.run_mode, r.run_by, r.status, r.counts_json,
                     (SELECT COUNT(*) FROM eccm.log_sync_exceptions x WHERE x.run_id = r.run_id) AS exceptions
              FROM eccm.log_sync_runs r ORDER BY r.run_id DESC", new { top })).ToList();
    }

    public async Task<List<SyncException>> SyncExceptionsAsync(int runId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<SyncException>(
            "SELECT * FROM eccm.log_sync_exceptions WHERE run_id = @runId ORDER BY severity DESC, entity, issue_code", new { runId })).ToList();
    }

    public async Task<List<RolloutPlan>> RolloutPlanAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<RolloutPlan>("SELECT * FROM eccm.cfg_rollout_plan ORDER BY wave, plan_level, plan_value")).ToList();
    }

    public async Task AuditAsync(string principal, string action, string entity, string? entityId, int? employeeId = null, string? detail = null)
    {
        try
        {
            using var cn = await db.OpenAsync();
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.log_app_audit (principal, action, entity, entity_id, employee_id, detail)
                  VALUES (@principal, @action, @entity, @entityId, @employeeId, @detail)",
                new { principal, action, entity, entityId, employeeId, detail = detail is { Length: > 1000 } ? detail[..1000] : detail });
        }
        catch
        {
            // the audit table comes with 05_eccm_app_schema.sql; never fail the user's action because of it
        }
    }

    /// <summary>Audit rows with the item they are about: credential number (CR-…), SharePoint item id and employee.</summary>
    private const string AuditSelect = @"
        SELECT TOP (@top) a.*,
               COALESCE(c.credential_id, fc.credential_id) AS item_credential_id,
               COALESCE(c.sp_item_id, fc.sp_item_id)       AS item_sp_id,
               COALESCE(c.source_system, fc.source_system) AS item_source,
               NULLIF(CONCAT(e.first_name, ' ', e.last_name), ' ') AS employee_name, e.hr_id AS employee_hr_id
        FROM eccm.log_app_audit a
        LEFT JOIN eccm.employee_credentials c       ON a.entity = 'credential' AND c.credential_id = TRY_CAST(a.entity_id AS int)
        LEFT JOIN eccm.employee_credential_files f  ON a.entity = 'file' AND f.file_id = TRY_CAST(a.entity_id AS int)
        LEFT JOIN eccm.employee_credentials fc      ON fc.credential_id = f.credential_id
        LEFT JOIN eccm.inf_employees e              ON e.employee_id = COALESCE(a.employee_id, c.employee_id, fc.employee_id)";

    public async Task<List<AuditRow>> AuditForEmployeeAsync(int employeeId, int top = 50)
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<AuditRow>(
                AuditSelect + " WHERE a.employee_id = @employeeId ORDER BY a.audit_id DESC", new { employeeId, top })).ToList();
        }
        catch { return []; }
    }

    public async Task<List<AuditRow>> AuditAsync(int top = 200)
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<AuditRow>(AuditSelect + " ORDER BY a.audit_id DESC", new { top })).ToList();
        }
        catch { return []; }
    }
}
