using Eccm.Web.Data;

namespace Eccm.Web.Services;

public sealed record EligibilityItem(string Requirement, string Level, bool Held, DateTime? ExpiresOn, int? DaysOnJobDate,
                                     Outcome Outcome, string Note, int? CredentialId);

public sealed record EligibilityResult(string Employee, string HrId, string Site, DateTime JobDate, Outcome Outcome,
                                       string Summary, bool RequirementsKnown, IReadOnlyList<EligibilityItem> Items);

/// <summary>A site the check can be run against.</summary>
public sealed record Site(string Level, string Value, string Label)
{
    public string Key => $"{Level}:{Value}";
    public static Site? Parse(string? key, IEnumerable<Site> known)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var k = key.Contains(':') ? key : $"TERMINAL:{key}";
        return known.FirstOrDefault(s => string.Equals(s.Key, k, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Eligibility = every MANDATORY requirement of the site held, verified and valid on the job date.
/// A requirement running out within 30 days of the job = At risk. A site without requirement rows is never "Eligible".
/// TERMINAL sites also inherit the LOCATION rows of the servicing office. PREFERRED rows never block.
/// </summary>
public sealed class EligibilityService
{
    public const int WarnDays = 30;

    public static List<Site> Sites(IEnumerable<SiteRequirement> reqs, IEnumerable<TerminalRow> terminals, IEnumerable<LocationRow> locations)
    {
        var withRows = reqs.Select(r => (r.SiteLevel, r.SiteValue)).ToHashSet();
        var sites = new List<Site>();
        foreach (var g in reqs.Where(r => r.SiteLevel == "ACTIVITY").GroupBy(r => r.SiteValue))
            sites.Add(new Site("ACTIVITY", g.Key, g.First().SiteLabel ?? g.Key));
        foreach (var l in locations.Where(l => withRows.Contains(("LOCATION", l.LocationCode))))
            sites.Add(new Site("LOCATION", l.LocationCode, $"{l.LocationName} (office {l.LocationCode})"));
        foreach (var t in terminals)
            sites.Add(new Site("TERMINAL", t.TerminalId.ToString(), $"{t.TerminalName}{(t.StateCode is null ? "" : ", " + t.StateCode)} · {t.CountryCode}"));
        return sites;
    }

    public EligibilityResult Check(EmpRow emp, IReadOnlyList<CredRow> current, Site site, DateTime jobDate,
                                   IEnumerable<SiteRequirement> allReqs, IEnumerable<TerminalRow> terminals)
    {
        var reqs = allReqs.Where(r => r.ActiveYN && r.SiteLevel == site.Level && r.SiteValue == site.Value).ToList();
        if (site.Level == "TERMINAL")
        {
            var loc = terminals.FirstOrDefault(t => t.TerminalId.ToString() == site.Value)?.LocationCode;
            if (loc is not null)
                reqs.AddRange(allReqs.Where(r => r.ActiveYN && r.SiteLevel == "LOCATION" && r.SiteValue == loc
                                                 && !reqs.Any(x => x.DocTypeId == r.DocTypeId && x.CategoryId == r.CategoryId)));
        }

        if (reqs.Count == 0)
            return new(emp.Name, emp.HrId, site.Label, jobDate, Outcome.Rst,
                "No requirements recorded for this site yet - it is never reported as Eligible until the business owner fills them in.",
                false, []);

        var items = new List<EligibilityItem>();
        foreach (var r in reqs.OrderBy(r => r.Requirement).ThenBy(r => r.DocName))
        {
            var label = r.CategoryName is null ? r.DocName ?? $"Type {r.DocTypeId}" : $"{r.DocName} · {r.CategoryName}";
            var held = current.Where(c => c.DocTypeId == r.DocTypeId && (r.CategoryId is null || c.CategoryId == r.CategoryId)
                                          && (c.ScopeLevel != "TERMINAL" || site.Level != "TERMINAL" || c.ScopeValue == site.Value))
                              .OrderByDescending(c => c.ApprovedYN).ThenByDescending(c => c.ExpiresOn ?? DateTime.MaxValue).FirstOrDefault();
            bool mandatory = r.Requirement == "MANDATORY";
            if (held is null)
            {
                items.Add(new(label, r.Requirement, false, null, null, mandatory ? Outcome.Dnu : Outcome.Ok, mandatory ? "Not held" : "Preferred · not held", null));
                continue;
            }
            int? d = held.ExpiresOn is null ? null : (int)(held.ExpiresOn.Value.Date - jobDate.Date).TotalDays;
            Outcome o; string note;
            if (d is < 0) { o = mandatory ? Outcome.Dnu : Outcome.Ok; note = "Expired by the job date"; }
            else if (!held.ApprovedYN && !(held.FromSharePoint && held.DocCode == "IFIA")) { o = mandatory ? Outcome.Rst : Outcome.Ok; note = "Awaiting verification"; }
            else if (d is not null && d <= WarnDays) { o = mandatory ? Outcome.Rst : Outcome.Ok; note = $"{d} d left on the job date"; }
            else { o = Outcome.Ok; note = "Valid"; }
            items.Add(new(label, r.Requirement, true, held.ExpiresOn, d, o, note, held.CredentialId));
        }

        var worst = items.Select(i => i.Outcome).Worst();
        var summary = worst switch
        {
            Outcome.Dnu => "Blocked: " + string.Join(" · ", items.Where(i => i.Outcome == Outcome.Dnu).Select(i => $"{i.Requirement} {i.Note.ToLowerInvariant()}")),
            Outcome.Rst => "Allowed; a required credential runs out within 30 days of the job or awaits verification",
            _ => "All required credentials valid on the job date"
        };
        return new(emp.Name, emp.HrId, site.Label, jobDate, worst, summary, true, items);
    }
}
