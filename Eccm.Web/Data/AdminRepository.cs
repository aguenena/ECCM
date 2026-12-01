using Dapper;

namespace Eccm.Web.Data;

/// <summary>Configuration owned by ECCM: user rights, catalog, privacy rules, site requirements.</summary>
public sealed class AdminRepository(Db db)
{
    // ------------------------------------------------------------------ cfg_user_rights
    public async Task<List<UserRight>> RightsAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<UserRight>(
            @"SELECT r.*, d.doc_code FROM eccm.cfg_user_rights r LEFT JOIN eccm.inf_doc_types d ON d.doc_type_id = r.doc_type_id
              ORDER BY r.active_YN DESC, r.principal, r.scope_level")).ToList();
    }

    public async Task SaveRightAsync(UserRight r, string upn)
    {
        using var cn = await db.OpenAsync();
        var value = r.ScopeLevel == "ALL" ? null : r.ScopeValue?.Trim();
        var group = r.DocTypeId is null ? Clean(r.GroupCode) : null;      // WHAT = one type, one group (sql\08) or all
        if (r.RightsId == 0)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.cfg_user_rights (principal, principal_type, role_code, scope_level, scope_value, doc_type_id, group_code, edit_YN, approve_YN, files_YN,
                         sensitive_YN, valid_from, valid_to, grant_reason, active_YN, createdBy, createdOn)
                  VALUES (@Principal, @PrincipalType, @RoleCode, @ScopeLevel, @value, @DocTypeId, @group, @EditYN, @ApproveYN, @FilesYN,
                          @SensitiveYN, @ValidFrom, @ValidTo, @GrantReason, @ActiveYN, @upn, SYSUTCDATETIME())",
                new { Principal = r.Principal.Trim(), r.PrincipalType, r.RoleCode, r.ScopeLevel, value, r.DocTypeId, group, r.EditYN, r.ApproveYN, r.FilesYN,
                      r.SensitiveYN, r.ValidFrom, r.ValidTo, GrantReason = Clean(r.GrantReason), r.ActiveYN, upn });
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.cfg_user_rights SET principal = @Principal, principal_type = @PrincipalType, role_code = @RoleCode, scope_level = @ScopeLevel,
                         scope_value = @value, doc_type_id = @DocTypeId, group_code = @group, edit_YN = @EditYN, approve_YN = @ApproveYN, files_YN = @FilesYN,
                         sensitive_YN = @SensitiveYN, valid_from = @ValidFrom, valid_to = @ValidTo, grant_reason = @GrantReason, active_YN = @ActiveYN,
                         modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE rights_id = @RightsId",
                new { r.RightsId, Principal = r.Principal.Trim(), r.PrincipalType, r.RoleCode, r.ScopeLevel, value, r.DocTypeId, group, r.EditYN, r.ApproveYN, r.FilesYN,
                      r.SensitiveYN, r.ValidFrom, r.ValidTo, GrantReason = Clean(r.GrantReason), r.ActiveYN, upn });
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Who has which grants and when they were last used (06 eccm.v_access_review).</summary>
    public async Task<List<AccessReviewRow>> AccessReviewAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<AccessReviewRow>("SELECT rights_id, last_activity_utc, review_due_YN, expired_YN FROM eccm.v_access_review")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 207) { return []; }
    }

    /// <summary>Managers (automatic MANAGER role) and team sizes, from eccm.map_manager_access.</summary>
    /// <summary>Automatic managers (eccm.map_manager_access) with the manager's own HR record: job title, office, region, country.</summary>
    public async Task<List<ManagerRow>> ManagersAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<ManagerRow>(
                @"WITH t AS (SELECT manager_principal, access_via, COUNT(DISTINCT employee_id) AS team
                             FROM eccm.map_manager_access GROUP BY manager_principal, access_via),
                       me AS (SELECT work_email, employee_id, first_name, last_name, job_title, location_code, country_code,
                                     ROW_NUMBER() OVER (PARTITION BY work_email ORDER BY active_YN DESC, employee_id DESC) AS rn
                              FROM eccm.inf_employees WHERE work_email IS NOT NULL)
                  SELECT t.manager_principal AS Principal, t.access_via AS Via, t.team AS Team, me.employee_id AS EmployeeId,
                         NULLIF(LTRIM(CONCAT(me.first_name, ' ', me.last_name)), '') AS Name, me.job_title AS JobTitle,
                         me.location_code AS LocationCode, l.location_name AS LocationName, l.region_code AS RegionCode,
                         me.country_code AS CountryCode, co.geo_region AS GeoRegion
                  FROM t LEFT JOIN me ON me.work_email = t.manager_principal AND me.rn = 1
                  LEFT JOIN eccm.inf_locations l  ON l.location_code = me.location_code
                  LEFT JOIN eccm.inf_countries co ON co.country_code = me.country_code
                  ORDER BY t.team DESC, t.manager_principal")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 207) { return []; }
    }

    /// <summary>Offices under a manager (case-insensitive UPN): RLS_Office branch / area manager, census branch manager,
    /// the home offices of the active people in their HR team (eccm.map_manager_access), and the offices of their manager
    /// location grants (GEO / REGION / LOCATION from sql\app\12, grant reason = cfg MANAGER_GRANT_REASON). Empty = not a manager.</summary>
    public async Task<HashSet<string>> ManagerOfficesAsync(string principal)
    {
        if (string.IsNullOrWhiteSpace(principal)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<string>(
                @"SELECT location_code FROM eccm.map_location_managers WHERE active_YN = 1 AND manager_email = @p
                  UNION SELECT via_location_code FROM eccm.map_manager_access WHERE manager_principal = @p AND via_location_code IS NOT NULL
                  UNION SELECT e.location_code FROM eccm.map_manager_access m JOIN eccm.inf_employees e ON e.employee_id = m.employee_id
                        WHERE m.manager_principal = @p AND e.active_YN = 1 AND e.location_code IS NOT NULL
                  UNION SELECT ls.location_code FROM eccm.v_user_rights_effective g
                        JOIN eccm.v_location_scope ls ON ls.active_YN = 1 AND (
                                (g.scope_level = 'GEO'      AND ls.geo_region   = g.scope_value)
                             OR (g.scope_level = 'COUNTRY'  AND ls.country_code = g.scope_value)
                             OR (g.scope_level = 'REGION'   AND ls.region_code  = g.scope_value)
                             OR (g.scope_level = 'LOCATION' AND (ls.location_code = g.scope_value OR ls.rollup_main_code = g.scope_value)))
                        WHERE g.principal = @p AND g.delegated_from IS NULL
                          AND g.grant_reason LIKE ISNULL((SELECT MAX(cfg_value) FROM eccm.cfg WHERE cfg_key = 'MANAGER_GRANT_REASON'), N'NAM manager location access') + N'%'",
                new { p = principal.Trim() })).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 208 or 207) { return new(StringComparer.OrdinalIgnoreCase); }
    }

    // ------------------------------------------------------------------ catalog
    public async Task SaveDocTypeAsync(DocType d, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            // sql\08: group sets family (= group name) and the minimum data class (C1 < C2 < C3 < C4)
            @"UPDATE d SET validity_months = @ValidityMonths, scope_level = @ScopeLevel, default_scope_value = @DefaultScopeValue,
                     group_code = @GroupCode, allowed_scope_levels = NULLIF(LTRIM(RTRIM(@AllowedScopeLevels)), ''),
                     data_class = CASE WHEN g.data_class > @DataClass THEN g.data_class ELSE @DataClass END,
                     active_YN = @ActiveYN, family = COALESCE(g.group_name, @Family), renewal_lead_days = @RenewalLeadDays,
                     image_upload = @ImageUpload, verifier_role = @VerifierRole, phase = NULLIF(@Phase, ''), self_upload_YN = @SelfUploadYN,
                     employee_flag_code = @EmployeeFlagCode, employee_flag_label = @EmployeeFlagLabel,
                     eccm_owned_YN = 1, rmodifiedOnUTC = SYSUTCDATETIME()
              FROM eccm.inf_doc_types d LEFT JOIN eccm.inf_doc_groups g ON g.group_code = @GroupCode
              WHERE d.doc_type_id = @DocTypeId;
              /* sql\10: a catalog phase puts the type in that roll-out phase (unless a group item already covers it) */
              IF @DocTypeId IS NOT NULL AND NULLIF(@Phase, '') IS NOT NULL AND OBJECT_ID('eccm.cfg_phase_items') IS NOT NULL
              BEGIN
                  IF NOT EXISTS (SELECT 1 FROM eccm.v_rollout_phase_types WHERE phase_code = @Phase AND doc_type_id = @DocTypeId)
                     AND NOT EXISTS (SELECT 1 FROM eccm.cfg_phase_items WHERE phase_code = @Phase AND item_kind = 'TYPE' AND doc_type_id = @DocTypeId)
                      INSERT INTO eccm.cfg_phase_items (phase_code, item_kind, doc_type_id, notes) VALUES (@Phase, 'TYPE', @DocTypeId, N'catalog phase');
              END", d);
    }

    /// <summary>Access level of a role for a Credential Group (sql\08 eccm.cfg_group_access). Admins only (page check).</summary>
    public async Task SaveGroupAccessAsync(GroupAccess a, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.cfg_group_access SET access_level = @AccessLevel, upload_YN = @UploadYN, approve_YN = @ApproveYN,
                     modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE group_code = @GroupCode AND role_code = @RoleCode",
            new { a.AccessLevel, a.UploadYN, a.ApproveYN, upn, a.GroupCode, a.RoleCode });
    }

    /// <summary>New ECCM-owned variant (L3). Ids from 1000 up so they never collide with SharePoint inf_certificate_categories ids.</summary>
    public async Task<int> AddCategoryAsync(DocCategory c, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"DECLARE @id int = (SELECT ISNULL(MAX(category_id), 999) + 1 FROM eccm.inf_doc_categories WHERE category_id >= 1000);
              INSERT INTO eccm.inf_doc_categories (category_id, doc_type_id, category_name, scope_level, default_scope_value, validity_months,
                     active_YN, eccm_owned_YN, createdBy, createdOn)
              VALUES (@id, @DocTypeId, LTRIM(RTRIM(@CategoryName)), @ScopeLevel, @DefaultScopeValue, @ValidityMonths, 1, 1, @upn, SYSUTCDATETIME());
              UPDATE eccm.inf_doc_types SET has_categories_YN = 1, rmodifiedOnUTC = SYSUTCDATETIME() WHERE doc_type_id = @DocTypeId;
              SELECT @id;",
            new { c.DocTypeId, c.CategoryName, ScopeLevel = Clean(c.ScopeLevel), DefaultScopeValue = Clean(c.DefaultScopeValue), c.ValidityMonths, upn });
    }

    /// <summary>Link (or re-activate) an issuer for a credential type.</summary>
    public async Task LinkCertBodyAsync(int docTypeId, int certBodyId, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"MERGE eccm.cfg_doc_type_cert_bodies AS t
              USING (SELECT @docTypeId AS doc_type_id, @certBodyId AS cert_body_id) AS s
                 ON t.doc_type_id = s.doc_type_id AND t.cert_body_id = s.cert_body_id
              WHEN MATCHED THEN UPDATE SET active_YN = 1, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHEN NOT MATCHED THEN INSERT (doc_type_id, cert_body_id, link_source, createdBy) VALUES (@docTypeId, @certBodyId, 'ECCM', @upn);",
            new { docTypeId, certBodyId, upn });
    }

    /// <summary>Add (or re-activate) an "applies to" rule for a credential type.</summary>
    public async Task AddAppliesAsync(int docTypeId, string appliesBy, string value, string requirement, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"IF EXISTS (SELECT 1 FROM eccm.cfg_doc_type_applies_to WHERE doc_type_id = @docTypeId AND applies_by = @appliesBy
                         AND UPPER(LTRIM(RTRIM(applies_value))) = UPPER(LTRIM(RTRIM(@value))) AND active_YN = 1)
                  UPDATE eccm.cfg_doc_type_applies_to SET requirement = @requirement, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE doc_type_id = @docTypeId AND applies_by = @appliesBy AND UPPER(LTRIM(RTRIM(applies_value))) = UPPER(LTRIM(RTRIM(@value))) AND active_YN = 1
              ELSE
                  INSERT INTO eccm.cfg_doc_type_applies_to (doc_type_id, applies_by, applies_value, requirement, createdBy)
                  VALUES (@docTypeId, @appliesBy, LTRIM(RTRIM(@value)), @requirement, @upn);",
            new { docTypeId, appliesBy, value, requirement, upn });
    }

    public async Task RemoveAppliesAsync(int appliesId, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            "UPDATE eccm.cfg_doc_type_applies_to SET active_YN = 0, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME() WHERE applies_id = @appliesId",
            new { appliesId, upn });
    }

    /// <summary>Remove an issuer from a type (kept inactive so the 05 seed never re-adds it).</summary>
    public async Task UnlinkCertBodyAsync(int docTypeId, int certBodyId, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.cfg_doc_type_cert_bodies SET active_YN = 0, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE doc_type_id = @docTypeId AND cert_body_id = @certBodyId", new { docTypeId, certBodyId, upn });
    }

    /// <summary>New ECCM-owned type. Ids from 1000 up so they never collide with SharePoint inf_certificates ids.</summary>
    public async Task<int> AddDocTypeAsync(DocType d)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"DECLARE @id int = (SELECT ISNULL(MAX(doc_type_id), 999) + 1 FROM eccm.inf_doc_types WHERE doc_type_id >= 1000);
              DECLARE @gc char(2) = (SELECT data_class FROM eccm.inf_doc_groups WHERE group_code = @GroupCode);
              INSERT INTO eccm.inf_doc_types (doc_type_id, doc_code, doc_name, validity_months, has_categories_YN, scope_level, default_scope_value,
                     data_class, active_YN, family, renewal_lead_days, image_upload, verifier_role, phase,
                     group_code, allowed_scope_levels, eccm_owned_YN)
              VALUES (@id, @DocCode, @DocName, @ValidityMonths, 0, @ScopeLevel, @DefaultScopeValue,
                      CASE WHEN @gc > @DataClass THEN @gc ELSE @DataClass END, 1,
                      COALESCE((SELECT group_name FROM eccm.inf_doc_groups WHERE group_code = @GroupCode), @Family), @RenewalLeadDays,
                      @ImageUpload, @VerifierRole, NULLIF(@Phase, ''), @GroupCode, NULLIF(LTRIM(RTRIM(@AllowedScopeLevels)), ''), 1);
              /* sql\10: a catalog phase puts the type in that roll-out phase (unless a group item already covers it) */
              IF @id IS NOT NULL AND NULLIF(@Phase, '') IS NOT NULL AND OBJECT_ID('eccm.cfg_phase_items') IS NOT NULL
              BEGIN
                  IF NOT EXISTS (SELECT 1 FROM eccm.v_rollout_phase_types WHERE phase_code = @Phase AND doc_type_id = @id)
                     AND NOT EXISTS (SELECT 1 FROM eccm.cfg_phase_items WHERE phase_code = @Phase AND item_kind = 'TYPE' AND doc_type_id = @id)
                      INSERT INTO eccm.cfg_phase_items (phase_code, item_kind, doc_type_id, notes) VALUES (@Phase, 'TYPE', @id, N'catalog phase');
              END
              SELECT @id;", d);
    }

    public async Task SaveCategoryAsync(DocCategory c)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.inf_doc_categories SET scope_level = @ScopeLevel, default_scope_value = @DefaultScopeValue,
                     validity_months = @ValidityMonths, active_YN = @ActiveYN, rmodifiedOnUTC = SYSUTCDATETIME()
              WHERE category_id = @CategoryId", c);
    }

    // ------------------------------------------------------------------ privacy
    public async Task SavePrivacyRuleAsync(PrivacyRule p, string upn)
    {
        using var cn = await db.OpenAsync();
        if (p.RuleId == 0)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.cfg_privacy_rules (region_name, country_codes, law, health_c4, id_c3, c3_images_allowed_YN, retention,
                         request_deadline, transfer, notice_version, rule_status, sort_order, modifiedBy, modifiedOn)
                  VALUES (@RegionName, @CountryCodes, @Law, @HealthC4, @IdC3, @C3ImagesAllowedYN, @Retention, @RequestDeadline, @Transfer,
                          @NoticeVersion, 'DRAFT', @SortOrder, @upn, SYSUTCDATETIME())",
                new { p.RegionName, p.CountryCodes, p.Law, p.HealthC4, p.IdC3, p.C3ImagesAllowedYN, p.Retention, p.RequestDeadline, p.Transfer,
                      p.NoticeVersion, p.SortOrder, upn });
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.cfg_privacy_rules SET region_name = @RegionName, country_codes = @CountryCodes, law = @Law, health_c4 = @HealthC4,
                         id_c3 = @IdC3, c3_images_allowed_YN = @C3ImagesAllowedYN, retention = @Retention, request_deadline = @RequestDeadline,
                         transfer = @Transfer, notice_version = @NoticeVersion, rule_status = @RuleStatus,
                         confirmed_by = IIF(@RuleStatus = 'CONFIRMED' AND rule_status <> 'CONFIRMED', @upn, IIF(@RuleStatus = 'CONFIRMED', confirmed_by, NULL)),
                         confirmed_on = IIF(@RuleStatus = 'CONFIRMED' AND rule_status <> 'CONFIRMED', CAST(SYSUTCDATETIME() AS date), IIF(@RuleStatus = 'CONFIRMED', confirmed_on, NULL)),
                         sort_order = @SortOrder, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE rule_id = @RuleId",
                new { p.RuleId, p.RegionName, p.CountryCodes, p.Law, p.HealthC4, p.IdC3, p.C3ImagesAllowedYN, p.Retention, p.RequestDeadline,
                      p.Transfer, p.NoticeVersion, p.RuleStatus, p.SortOrder, upn });
    }

    // ------------------------------------------------------------------ site requirements
    public async Task<List<SiteRequirement>> SiteRequirementsAsync()
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<SiteRequirement>(
                @"SELECT r.*, d.doc_name, c.category_name
                  FROM eccm.cfg_site_requirements r
                  JOIN eccm.inf_doc_types d ON d.doc_type_id = r.doc_type_id
                  LEFT JOIN eccm.inf_doc_categories c ON c.category_id = r.category_id
                  WHERE r.active_YN = 1
                  ORDER BY r.site_level, r.site_label, r.site_value, d.doc_name")).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208) { return []; }
    }

    public async Task SaveSiteRequirementAsync(SiteRequirement r, string upn)
    {
        using var cn = await db.OpenAsync();
        if (r.RequirementId == 0)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.cfg_site_requirements (site_level, site_value, site_label, doc_type_id, category_id, requirement, notes, createdBy, createdOn)
                  VALUES (@SiteLevel, @SiteValue, @SiteLabel, @DocTypeId, @CategoryId, @Requirement, @Notes, @upn, SYSUTCDATETIME())",
                new { r.SiteLevel, r.SiteValue, r.SiteLabel, r.DocTypeId, r.CategoryId, r.Requirement, r.Notes, upn });
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.cfg_site_requirements SET requirement = @Requirement, notes = @Notes, active_YN = @ActiveYN,
                         modifiedBy = @upn, modifiedOn = SYSUTCDATETIME() WHERE requirement_id = @RequirementId",
                new { r.RequirementId, r.Requirement, r.Notes, r.ActiveYN, upn });
    }
}

public sealed class ManagerRow
{
    public string Principal { get; set; } = "";
    public string Via { get; set; } = "";
    public int Team { get; set; }
    public int? EmployeeId { get; set; }
    public string? Name { get; set; }
    public string? JobTitle { get; set; }
    public string? LocationCode { get; set; }
    public string? LocationName { get; set; }
    public string? RegionCode { get; set; }
    public string? CountryCode { get; set; }
    public string? GeoRegion { get; set; }
}
