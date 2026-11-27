using System.Globalization;

namespace Eccm.Web.Services;

/// <summary>
/// The "Scope" picker in the top bar (Components/Shared/ScopePicker): narrows every list to a Geo region, a country,
/// a business region (GC, NE, ...) or an AmSpec location, inside what the user's rights already allow. One per circuit.
/// </summary>
public sealed class ViewScope
{
    public const string AllLabel = "All in my scope";

    public string Value { get; private set; } = "";          // "" | GEO:NAM | COUNTRY:USA | REGION:GC | LOCATION:110
    public string Label { get; private set; } = AllLabel;
    /// <summary>Full path of the pick (NAM › United States › Gulf Coast), for tooltips.</summary>
    public string Path { get; private set; } = AllLabel;
    public event Action? Changed;

    /// <summary>REGION: the offices of the region (eccm.inf_locations.region_code); rows match on their location.</summary>
    private HashSet<string>? _regionLocations;

    public string Level { get { var i = Value.IndexOf(':'); return i < 0 ? "" : Value[..i]; } }
    public string Code { get { var i = Value.IndexOf(':'); return i < 0 ? "" : Value[(i + 1)..]; } }
    public bool IsAll => Level.Length == 0;

    public void Set(string value, string label, IEnumerable<string>? regionLocations = null, string? path = null)
    {
        Value = value ?? "";
        if (Level.Length == 0) Value = "";
        Label = IsAll ? AllLabel : label;
        Path = IsAll ? AllLabel : path ?? label;
        _regionLocations = Level == "REGION" ? new HashSet<string>(regionLocations ?? [], StringComparer.OrdinalIgnoreCase) : null;
        Changed?.Invoke();
    }

    public bool Includes(string? geo, string? country, string? location)
    {
        if (IsAll) return true;
        var v = Code;
        return Level switch
        {
            "GEO" => string.Equals(geo, v, StringComparison.OrdinalIgnoreCase),
            "COUNTRY" => string.Equals(country, v, StringComparison.OrdinalIgnoreCase),
            "REGION" => location is not null && _regionLocations is not null && _regionLocations.Contains(location),
            "LOCATION" => string.Equals(location, v, StringComparison.OrdinalIgnoreCase),
            _ => true
        };
    }
}

public static class Fmt
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    public static string D(DateTime? d) => d is null ? "—" : d.Value.ToString("yyyy-MM-dd", En);

    /// <summary>Item number typed in a search box: "CR-000442", "CR000442", "cr 442" -> 442 (else null).</summary>
    public static int? ItemId(string? q)
    {
        var s = (q ?? "").Trim();
        if (s.Length < 3 || !s.StartsWith("CR", StringComparison.OrdinalIgnoreCase)) return null;
        s = s[2..].TrimStart('-', ' ', '#');
        return s.Length > 0 && s.All(char.IsDigit) && int.TryParse(s, out var id) ? id : null;
    }

    public static string Item(int credentialId) => $"CR-{credentialId:000000}";
    public static string Long(DateTime? d) => d is null ? "—" : d.Value.ToString("d MMM yyyy", En);
    public static string Dt(DateTime? d) => d is null ? "—" : d.Value.ToString("yyyy-MM-dd HH:mm", En);
    public static string N(int n) => n.ToString("N0", En);
    public static string Pct(int part, int whole) => whole == 0 ? "—" : (100.0 * part / whole).ToString("0.0", En) + " %";
    public static double Share(int part, int whole) => whole == 0 ? 0 : Math.Round(100.0 * part / whole, 1);
    public static string W(double pct) => pct.ToString("0.#", En) + "%";
    public static string Size(long? b) => b is null ? "—" : b < 1024 ? $"{b} B" : b < 1048576 ? $"{b / 1024.0:0} KB" : $"{b / 1048576.0:0.0} MB";
    public static string Dash(string? s) => string.IsNullOrWhiteSpace(s) ? "—" : s;

    /// <summary>C3 identifiers show the last 4 only.</summary>
    public static string Mask(string? number, string dataClass) =>
        string.IsNullOrEmpty(number) ? "—" : dataClass is "C3" or "C4" && number.Length > 4 ? "•••• " + number[^4..] : number;

    public static string ShipState(string s) => s switch
    {
        "DRAFT" => "Draft",
        "AWAITING_CHECK" => "Awaiting check",
        "AWAITING_ATTESTATION" => "Awaiting attestation",
        "SHIPPED" => "Shipped",
        "REJECTED" => "Rejected",
        "BLOCKED" => "Blocked",
        "CANCELLED" => "Cancelled",
        _ => s
    };

    public static string ShipChip(string s) => s switch
    {
        "SHIPPED" => "ok",
        "REJECTED" or "BLOCKED" => "bad",
        "CANCELLED" => "neutral",
        _ => "info"
    };

    public static string ClassChip(string? c) => c switch { "C4" => "bad", "C3" => "warn", _ => "neutral" };
}
