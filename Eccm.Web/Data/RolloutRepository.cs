using Dapper;
using Eccm.Web.Services;

namespace Eccm.Web.Data;

/// <summary>Roll-out phases (sql\10_eccm_rollout_phases.sql): read for everyone, edited by admins (Rollout phases page).</summary>
public sealed class RolloutRepository(Db db, EccmRepository repo)
{
    private static bool Missing(Microsoft.Data.SqlClient.SqlException ex) => ex.Number is 208 or 207;

    /// <summary>Everything the app needs to decide what is live where. Before sql\10: <see cref="Rollout.Installed"/> = false.</summary>
    public async Task<Rollout> LoadAsync(IReadOnlyList<DocType> types, DateTime today)
    {
        try
        {
            using var cn = await db.OpenAsync();
            var phases = (await cn.QueryAsync<RolloutPhase>("SELECT * FROM eccm.inf_rollout_phases")).ToList();
            var items = (await cn.QueryAsync<PhaseItem>("SELECT item_id, phase_code, item_kind, group_code, doc_type_id, feature_code, include_YN, notes FROM eccm.cfg_phase_items")).ToList();
            var scopes = (await cn.QueryAsync<PhaseScope>("SELECT * FROM eccm.cfg_phase_scope")).ToList();
            var areas = (await cn.QueryAsync<AreaRow>("SELECT area_code, area_name, area_description, active_YN FROM eccm.inf_areas ORDER BY area_name")).ToList();
            var members = (await cn.QueryAsync<(string Area, string Loc)>("SELECT area_code, location_code FROM eccm.map_area_locations")).ToList();
            foreach (var a in areas) a.Locations = members.Where(m => string.Equals(m.Area, a.AreaCode, StringComparison.OrdinalIgnoreCase)).Select(m => m.Loc).ToList();
            var features = (await cn.QueryAsync<AppFeature>("SELECT * FROM eccm.inf_app_features")).ToList();
            var locations = await repo.LocationsAsync();
            return new Rollout(true, today, phases, items, scopes, areas, features, locations, types);
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (Missing(ex))
        {
            return new Rollout(false, today, [], [], [], [], [], [], types);
        }
    }

    // ------------------------------------------------------------------ phases
    public async Task SavePhaseAsync(RolloutPhase p, bool isNew, string upn)
    {
        using var cn = await db.OpenAsync();
        var args = new
        {
            PhaseCode = p.PhaseCode.Trim().ToUpperInvariant(), PhaseName = p.PhaseName.Trim(), PhaseDescription = Clean(p.PhaseDescription), p.SortOrder, p.Status,
            p.PlannedStart, p.PlannedGoLive, p.PlannedFinish, p.ActualGoLive, Notes = Clean(p.Notes), upn
        };
        if (isNew)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.inf_rollout_phases (phase_code, phase_name, phase_description, sort_order, status, planned_start, planned_go_live,
                         planned_finish, actual_go_live, notes, createdBy, createdOn)
                  VALUES (@PhaseCode, @PhaseName, @PhaseDescription, @SortOrder, @Status, @PlannedStart, @PlannedGoLive, @PlannedFinish, @ActualGoLive,
                          @Notes, @upn, SYSUTCDATETIME())", args);
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.inf_rollout_phases SET phase_name = @PhaseName, phase_description = @PhaseDescription, sort_order = @SortOrder, status = @Status,
                         planned_start = @PlannedStart, planned_go_live = @PlannedGoLive, planned_finish = @PlannedFinish, actual_go_live = @ActualGoLive,
                         notes = @Notes, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE phase_code = @PhaseCode", args);
    }

    /// <summary>Deletes the phase with its items and scope rules (cascade); catalog types pointing at it get no phase.</summary>
    public async Task DeletePhaseAsync(string phaseCode)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync("DELETE FROM eccm.inf_rollout_phases WHERE phase_code = @phaseCode", new { phaseCode });
    }

    /// <summary>Activates (catalog Active = 1) every type the phase covers; returns how many changed.</summary>
    public async Task<int> ActivatePhaseTypesAsync(string phaseCode)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteAsync(
            @"UPDATE d SET active_YN = 1, rmodifiedOnUTC = SYSUTCDATETIME()
              FROM eccm.inf_doc_types d JOIN eccm.v_rollout_phase_types pt ON pt.doc_type_id = d.doc_type_id
              WHERE pt.phase_code = @phaseCode AND d.active_YN = 0", new { phaseCode });
    }

    // ------------------------------------------------------------------ features
    /// <summary>The on / off switch of a credential-type feature (DG shipments). Admins only (page check).</summary>
    public async Task SetFeatureEnabledAsync(string featureCode, bool on, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            "UPDATE eccm.inf_app_features SET enabled_YN = @on, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME() WHERE feature_code = @featureCode",
            new { featureCode, on, upn });
    }

    // ------------------------------------------------------------------ WHAT
    public async Task AddItemAsync(PhaseItem i, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"IF NOT EXISTS (SELECT 1 FROM eccm.cfg_phase_items WHERE phase_code = @PhaseCode AND item_kind = @ItemKind
                             AND ISNULL(group_code, '') = ISNULL(@GroupCode, '') AND ISNULL(doc_type_id, -1) = ISNULL(@DocTypeId, -1)
                             AND ISNULL(feature_code, '') = ISNULL(@FeatureCode, ''))
                  INSERT INTO eccm.cfg_phase_items (phase_code, item_kind, group_code, doc_type_id, feature_code, include_YN, notes, createdBy, createdOn)
                  VALUES (@PhaseCode, @ItemKind, @GroupCode, @DocTypeId, @FeatureCode, @IncludeYN, @Notes, @upn, SYSUTCDATETIME())
              ELSE
                  UPDATE eccm.cfg_phase_items SET include_YN = @IncludeYN, notes = COALESCE(@Notes, notes), modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE phase_code = @PhaseCode AND item_kind = @ItemKind AND ISNULL(group_code, '') = ISNULL(@GroupCode, '')
                    AND ISNULL(doc_type_id, -1) = ISNULL(@DocTypeId, -1) AND ISNULL(feature_code, '') = ISNULL(@FeatureCode, '');",
            new
            {
                i.PhaseCode, i.ItemKind,
                GroupCode = i.ItemKind == "GROUP" ? i.GroupCode : null,
                DocTypeId = i.ItemKind == "TYPE" ? i.DocTypeId : null,
                FeatureCode = i.ItemKind == "FEATURE" ? i.FeatureCode : null,
                IncludeYN = i.ItemKind == "FEATURE" || i.IncludeYN, Notes = Clean(i.Notes), upn
            });
    }

    public async Task RemoveItemAsync(int itemId)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync("DELETE FROM eccm.cfg_phase_items WHERE item_id = @itemId", new { itemId });
    }

    // ------------------------------------------------------------------ WHERE
    public async Task SaveScopeAsync(PhaseScope s, string upn)
    {
        using var cn = await db.OpenAsync();
        // GLOBAL has no value; office and area codes are kept as typed, the rest (NAM, USA, GC, US-NJ) upper case
        var value = s.ScopeLevel == "GLOBAL" ? null
                  : s.ScopeLevel is "AREA" or "LOCATION" ? Clean(s.ScopeValue)
                  : Clean(s.ScopeValue)?.ToUpperInvariant();
        var args = new { s.ScopeId, s.PhaseCode, s.ScopeLevel, value, s.EnabledYN, s.GoLive, s.LoadTerminalsYN, Notes = Clean(s.Notes), upn };
        if (s.ScopeId == 0)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.cfg_phase_scope (phase_code, scope_level, scope_value, enabled_YN, go_live, load_terminals_YN, notes, createdBy, createdOn)
                  VALUES (@PhaseCode, @ScopeLevel, @value, @EnabledYN, @GoLive, @LoadTerminalsYN, @Notes, @upn, SYSUTCDATETIME())", args);
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.cfg_phase_scope SET scope_level = @ScopeLevel, scope_value = @value, enabled_YN = @EnabledYN, go_live = @GoLive,
                         load_terminals_YN = @LoadTerminalsYN, notes = @Notes, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
                  WHERE scope_id = @ScopeId", args);
    }

    public async Task DeleteScopeAsync(int scopeId)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync("DELETE FROM eccm.cfg_phase_scope WHERE scope_id = @scopeId", new { scopeId });
    }

    // ------------------------------------------------------------------ areas
    public async Task SaveAreaAsync(AreaRow a, bool isNew, string upn)
    {
        using var cn = await db.OpenAsync();
        using var tx = cn.BeginTransaction();
        var code = a.AreaCode.Trim().ToUpperInvariant();
        a.AreaCode = code;
        var args = new { code, AreaName = a.AreaName.Trim(), AreaDescription = Clean(a.AreaDescription), a.ActiveYN, upn };
        if (isNew)
            await cn.ExecuteAsync(
                @"INSERT INTO eccm.inf_areas (area_code, area_name, area_description, active_YN, createdBy, createdOn)
                  VALUES (@code, @AreaName, @AreaDescription, @ActiveYN, @upn, SYSUTCDATETIME())", args, tx);
        else
            await cn.ExecuteAsync(
                @"UPDATE eccm.inf_areas SET area_name = @AreaName, area_description = @AreaDescription, active_YN = @ActiveYN,
                         modifiedBy = @upn, modifiedOn = SYSUTCDATETIME() WHERE area_code = @code", args, tx);
        await cn.ExecuteAsync("DELETE FROM eccm.map_area_locations WHERE area_code = @code", new { code }, tx);
        foreach (var loc in a.Locations.Distinct(StringComparer.OrdinalIgnoreCase))
            await cn.ExecuteAsync("INSERT INTO eccm.map_area_locations (area_code, location_code, createdBy) VALUES (@code, @loc, @upn)", new { code, loc, upn }, tx);
        tx.Commit();
    }

    /// <summary>Deletes an area (its office list cascades) and the scope rules that use it.</summary>
    public async Task DeleteAreaAsync(string areaCode)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"DELETE FROM eccm.cfg_phase_scope WHERE scope_level = 'AREA' AND scope_value = @areaCode;
              DELETE FROM eccm.inf_areas WHERE area_code = @areaCode;", new { areaCode });
    }

    // ------------------------------------------------------------------ pickers
    public async Task<List<(string Code, string Name, string? Geo)>> CountriesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<(string, string, string?)>(
            @"SELECT c.country_code, c.country_name, c.geo_region FROM eccm.inf_countries c
              WHERE EXISTS (SELECT 1 FROM eccm.inf_locations l WHERE l.country_code = c.country_code AND l.active_YN = 1)
              ORDER BY c.country_name")).ToList();
    }

    public async Task<List<(string Key, string Name)>> StatesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<(string, string)>(
            "SELECT state_iso, state_name FROM eccm.inf_us_states WHERE state_iso IS NOT NULL ORDER BY state_name")).ToList();
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
