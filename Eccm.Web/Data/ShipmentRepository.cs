using Dapper;
using Eccm.Web.Auth;

namespace Eccm.Web.Data;

/// <summary>DG shipments (form F 101 Rev 2): eccm.dg_shipments, dg_shipment_answers, dg_shipment_evidence.</summary>
public sealed class ShipmentRepository(Db db)
{
    /// <summary>Shipments are scoped by the shipping location: a DG (or all-types) grant in force covering it
    /// (ALL / GEO / COUNTRY / REGION / STATE / LOCATION incl. its main location; 06 v_user_rights_effective).</summary>
    private static string Scope(UserAccess ua) =>
        ua.IsAdmin ? "1=1" :
        ua.Rights.Count == 0 ? "1=0" :
        @"EXISTS (SELECT 1 FROM eccm.v_user_rights_effective s
                  LEFT JOIN eccm.v_location_scope ls ON ls.location_code = v.location_code
                  WHERE s.principal IN @principals
                    AND (s.doc_type_id IS NULL OR s.doc_type_id = 2)
                    AND (   s.scope_level = 'ALL'
                         OR (s.scope_level = 'GEO'      AND s.scope_value = v.geo_region)
                         OR (s.scope_level = 'COUNTRY'  AND s.scope_value = v.country_code)
                         OR (s.scope_level = 'REGION'   AND s.scope_value = ls.region_code)
                         OR (s.scope_level = 'STATE'    AND s.scope_value = ls.state_key)
                         OR (s.scope_level = 'LOCATION' AND (s.scope_value = v.location_code OR s.scope_value = ls.rollup_main_code))))";

    public async Task<List<ShipmentRow>> ListAsync(UserAccess ua, int top = 500)
    {
        try
        {
            using var cn = await db.OpenAsync();
            return (await cn.QueryAsync<ShipmentRow>(
                $"SELECT TOP (@top) v.* FROM eccm.v_dg_shipments v WHERE {Scope(ua)} ORDER BY v.ship_date DESC, v.shipment_id DESC",
                ua.Params(new { top }))).ToList();
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208) // invalid object: 05 script not run yet
        {
            return [];
        }
    }

    /// <summary>Shipments where the person is shipper or checker (Mobile page; their own work, not scope-limited).</summary>
    public async Task<List<ShipmentRow>> ListForEmployeeAsync(int employeeId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<ShipmentRow>(
            @"SELECT TOP 50 v.* FROM eccm.v_dg_shipments v
              WHERE v.shipper_employee_id = @employeeId OR v.checker_employee_id = @employeeId
              ORDER BY v.ship_date DESC", new { employeeId })).ToList();
    }

    public async Task<ShipmentRow?> GetAsync(UserAccess ua, int shipmentId)
    {
        using var cn = await db.OpenAsync();
        return await cn.QuerySingleOrDefaultAsync<ShipmentRow>(
            $"SELECT v.* FROM eccm.v_dg_shipments v WHERE v.shipment_id = @shipmentId AND {Scope(ua)}", ua.Params(new { shipmentId }));
    }

    public async Task<List<ChecklistItem>> ChecklistItemsAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<ChecklistItem>(
            "SELECT item_id, group_name, group_sort, item_text, dgr_ref FROM eccm.inf_dg_checklist_items WHERE active_YN = 1 ORDER BY group_sort, item_id")).ToList();
    }

    public async Task<List<EvidenceType>> EvidenceTypesAsync()
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<EvidenceType>("SELECT * FROM eccm.inf_dg_evidence_types ORDER BY sort_order")).ToList();
    }

    public async Task<List<ShipmentAnswer>> AnswersAsync(int shipmentId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<ShipmentAnswer>(
            "SELECT item_id, shipper_answer, checker_answer FROM eccm.dg_shipment_answers WHERE shipment_id = @shipmentId", new { shipmentId })).ToList();
    }

    public async Task<List<EvidenceRow>> EvidenceAsync(int shipmentId)
    {
        using var cn = await db.OpenAsync();
        return (await cn.QueryAsync<EvidenceRow>(
            "SELECT * FROM eccm.dg_shipment_evidence WHERE shipment_id = @shipmentId AND deleted_YN = 0 ORDER BY evidence_type_id, createdOn", new { shipmentId })).ToList();
    }

    public async Task<EvidenceRow?> EvidenceFileAsync(int evidenceId)
    {
        using var cn = await db.OpenAsync();
        return await cn.QuerySingleOrDefaultAsync<EvidenceRow>(
            "SELECT * FROM eccm.dg_shipment_evidence WHERE evidence_id = @evidenceId AND deleted_YN = 0", new { evidenceId });
    }

    /// <summary>New shipment with the next number for the ship year: DG-26-0001, DG-26-0002 ...</summary>
    public async Task<(int Id, string No)> CreateAsync(ShipmentRow s, string upn)
    {
        using var cn = await db.OpenAsync();
        using var tx = cn.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var prefix = $"DG-{s.ShipDate:yy}-";
        var last = await cn.ExecuteScalarAsync<string?>(
            "SELECT MAX(shipment_no) FROM eccm.dg_shipments WITH (UPDLOCK, HOLDLOCK) WHERE shipment_no LIKE @p", new { p = prefix + "%" }, tx);
        var next = 1;
        if (last is not null && int.TryParse(last[prefix.Length..], out var n)) next = n + 1;
        var no = $"{prefix}{next:0000}";
        var id = await cn.ExecuteScalarAsync<int>(
            @"INSERT INTO eccm.dg_shipments (shipment_no, location_code, ship_date, category_id, file_number, un_number, proper_shipping_name,
                     carrier, tracking_no, destination, clients, shipper_employee_id, checker_employee_id, state, createdBy, createdOn, modifiedBy, modifiedOn)
              OUTPUT INSERTED.shipment_id
              VALUES (@no, @LocationCode, @ShipDate, @CategoryId, @FileNumber, @UnNumber, @ProperShippingName,
                      @Carrier, @TrackingNo, @Destination, @Clients, @ShipperEmployeeId, @CheckerEmployeeId, 'DRAFT', @upn, SYSUTCDATETIME(), @upn, SYSUTCDATETIME())",
            new { no, s.LocationCode, s.ShipDate, s.CategoryId, s.FileNumber, s.UnNumber, s.ProperShippingName, s.Carrier, s.TrackingNo,
                  s.Destination, s.Clients, s.ShipperEmployeeId, s.CheckerEmployeeId, upn }, tx);
        tx.Commit();
        return (id, no);
    }

    public async Task UpdateDetailsAsync(ShipmentRow s, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.dg_shipments SET location_code = @LocationCode, ship_date = @ShipDate, category_id = @CategoryId,
                     file_number = @FileNumber, un_number = @UnNumber, proper_shipping_name = @ProperShippingName, carrier = @Carrier,
                     tracking_no = @TrackingNo, destination = @Destination, clients = @Clients,
                     shipper_employee_id = @ShipperEmployeeId, checker_employee_id = @CheckerEmployeeId,
                     modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE shipment_id = @ShipmentId AND state NOT IN ('SHIPPED','REJECTED','CANCELLED')",
            new { s.ShipmentId, s.LocationCode, s.ShipDate, s.CategoryId, s.FileNumber, s.UnNumber, s.ProperShippingName, s.Carrier,
                  s.TrackingNo, s.Destination, s.Clients, s.ShipperEmployeeId, s.CheckerEmployeeId, upn });
    }

    /// <summary>Stores one answer. <paramref name="role"/> = shipper | checker; <paramref name="value"/> = Y, N or null (cleared).</summary>
    public async Task SetAnswerAsync(int shipmentId, int itemId, string role, string? value, string upn)
    {
        var col = role == "checker" ? "checker_answer" : "shipper_answer";
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync($@"
            MERGE eccm.dg_shipment_answers AS t
            USING (SELECT @shipmentId AS shipment_id, @itemId AS item_id) AS s
               ON t.shipment_id = s.shipment_id AND t.item_id = s.item_id
            WHEN MATCHED THEN UPDATE SET {col} = @value, modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
            WHEN NOT MATCHED THEN INSERT (shipment_id, item_id, {col}, modifiedBy, modifiedOn)
                 VALUES (@shipmentId, @itemId, @value, @upn, SYSUTCDATETIME());", new { shipmentId, itemId, value, upn });
    }

    public async Task SetStateAsync(int shipmentId, string state, string? reason, string upn)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync(
            @"UPDATE eccm.dg_shipments SET state = @state, state_reason = @reason,
                     checked_by  = IIF(@state = 'AWAITING_ATTESTATION', @upn, checked_by),
                     checked_on  = IIF(@state = 'AWAITING_ATTESTATION', SYSUTCDATETIME(), checked_on),
                     attested_by = IIF(@state = 'SHIPPED', @upn, attested_by),
                     attested_on = IIF(@state = 'SHIPPED', SYSUTCDATETIME(), attested_on),
                     modifiedBy = @upn, modifiedOn = SYSUTCDATETIME()
              WHERE shipment_id = @shipmentId", new { shipmentId, state, reason, upn });
    }

    public async Task<int> AddEvidenceAsync(int shipmentId, int evidenceTypeId, string fileName, string account, string container,
                                            string path, string? contentType, long size, string sha256, string upn)
    {
        using var cn = await db.OpenAsync();
        return await cn.ExecuteScalarAsync<int>(
            @"INSERT INTO eccm.dg_shipment_evidence (shipment_id, evidence_type_id, source_file_name, blob_account, blob_container, blob_path,
                     content_type, size_bytes, sha256, createdBy)
              OUTPUT INSERTED.evidence_id
              VALUES (@shipmentId, @evidenceTypeId, @fileName, @account, @container, @path, @contentType, @size, @sha256, @upn)",
            new { shipmentId, evidenceTypeId, fileName, account, container, path, contentType, size, sha256, upn });
    }

    public async Task RemoveEvidenceAsync(int evidenceId)
    {
        using var cn = await db.OpenAsync();
        await cn.ExecuteAsync("UPDATE eccm.dg_shipment_evidence SET deleted_YN = 1, deletedOn = SYSUTCDATETIME() WHERE evidence_id = @evidenceId",
            new { evidenceId });
    }
}
