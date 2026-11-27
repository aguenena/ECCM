using Eccm.Web.Data;

namespace Eccm.Web.Services;

/// <summary>The 3-state outcome used on every screen (mockup badges): Eligible / At risk / Not eligible.</summary>
public enum Outcome { Dnu = 0, Rst = 1, Ok = 2 }

public static class OutcomeText
{
    public static string Css(this Outcome o) => o switch { Outcome.Ok => "ok", Outcome.Rst => "rst", _ => "dnu" };
    public static string Text(this Outcome o) => o switch { Outcome.Ok => "Eligible", Outcome.Rst => "At risk", _ => "Not eligible" };
    public static Outcome Worst(this IEnumerable<Outcome> list) => list.DefaultIfEmpty(Outcome.Ok).Min();
}

/// <summary>Local calendar day for expiry decisions (credential expires at 00:00 local time).</summary>
public sealed class EccmClock
{
    private readonly TimeZoneInfo _tz;

    public EccmClock(IConfiguration config)
    {
        var id = config["Eccm:TimeZone"] ?? "America/Chicago";
        _tz = TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz) ? tz
            : TimeZoneInfo.TryFindSystemTimeZoneById("Central Standard Time", out var win) ? win
            : TimeZoneInfo.Utc;
    }

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _tz);
    public DateTime Today => Now.Date;
    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _tz);
}

public sealed record ProgrammeStatus(Outcome Outcome, string Reason, CredRow? Cred, int? Days);

/// <summary>
/// Programme rules (Phase 1):
///   DG shipper  - flagged DG_SHIPPER: no certificate / expired = Not eligible; inside the renewal window (60 d) or not yet verified = At risk.
///   IFIA        - expected by "Applies to" (or holding one): no certificate / expired = Not eligible; inside 90 d = At risk
///                 (an IFIA record typed in ECCM and not yet verified is also At risk; the PowerApp never maintained the approval flag).
/// </summary>
public sealed class StatusRules
{
    public int DgWindow { get; }
    public int IfiaWindow { get; }
    public DateTime Today { get; }

    public StatusRules(DateTime today, IReadOnlyDictionary<string, string> cfg)
    {
        Today = today;
        DgWindow = int.TryParse(cfg.GetValueOrDefault("DG_RENEWAL_WINDOW_DAYS"), out var d) ? d : 60;
        IfiaWindow = int.TryParse(cfg.GetValueOrDefault("IFIA_RENEWAL_WINDOW_DAYS"), out var i) ? i : 90;
    }

    public ProgrammeStatus Programme(string docCode, IEnumerable<CredRow> creds)
    {
        var isDg = docCode == "DG";
        var window = isDg ? DgWindow : IfiaWindow;
        var mine = creds.Where(c => c.DocCode == docCode).ToList();
        if (mine.Count == 0)
            return new(Outcome.Dnu, isDg ? "Flagged DG shipper, no certificate on file" : "Expected for the role, no certificate on file", null, null);

        var valid = mine.Where(c => c.ExpiresOn is null || c.ExpiresOn.Value.Date >= Today)
                        .OrderByDescending(c => c.ExpiresOn ?? DateTime.MaxValue).ToList();
        if (valid.Count == 0)
        {
            var last = mine.OrderByDescending(c => c.ExpiresOn).First();
            return new(Outcome.Dnu, $"Certificate expired {last.ExpiresOn:d MMM yyyy}", last, last.DaysLeft(Today));
        }

        var best = valid.FirstOrDefault(c => c.ApprovedYN) ?? valid[0];
        var days = best.DaysLeft(Today);
        bool unverified = !best.ApprovedYN && (isDg || !best.FromSharePoint);
        if (unverified) return new(Outcome.Rst, "Uploaded, awaiting verification", best, days);
        if (days is not null && days <= window) return new(Outcome.Rst, $"Renewal window ({window} d)", best, days);
        return new(Outcome.Ok, "", best, days);
    }

    /// <summary>Overall status of a person = worst of the programmes they are in (null = in no programme).
    /// <paramref name="programmes"/> = doc codes the person belongs to (Workspace.ProgrammesOf: flag or "Applies to").</summary>
    public (Outcome? Outcome, string Reason, int? NextDays, string? NextWhat) Employee(EmpRow e, IReadOnlyList<CredRow> current, IEnumerable<string> programmes)
    {
        var parts = programmes.Select(code => (Code: code, S: Programme(code, current))).ToList();

        // next expiry: the soonest one still ahead, else the most recent one that lapsed (Not eligible shows the lapse)
        var ahead = current.Where(c => c.ExpiresOn >= Today).OrderBy(c => c.ExpiresOn).FirstOrDefault();
        var lapsed = current.Where(c => c.ExpiresOn < Today).OrderByDescending(c => c.ExpiresOn).FirstOrDefault();
        var pick = parts.Count > 0 && parts.Min(p => p.S.Outcome) == Outcome.Dnu ? (lapsed ?? ahead) : (ahead ?? lapsed);

        if (parts.Count == 0) return (null, "", pick?.DaysLeft(Today), pick?.DocCode);
        var worst = parts.Min(p => p.S.Outcome);
        var reason = string.Join("; ", parts.Where(p => p.S.Outcome == worst && p.S.Reason.Length > 0).Select(p => $"{p.Code}: {p.S.Reason}"));
        return (worst, reason, pick?.DaysLeft(Today), pick is null ? null : pick.Label);
    }

    public static string ExpiryText(int? d) =>
        d is null ? "none on file" : d < 0 ? $"expired {-d} d ago" : d == 0 ? "expires today" : $"in {d} d";
}
