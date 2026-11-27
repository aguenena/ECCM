using Eccm.Web.Data;

namespace Eccm.Web.Services;

/// <summary>
/// Who is in a credential programme (DG, IFIA):
///   type with an employee flag (catalog "Employee flag", e.g. DG -> DG_SHIPPER "DG shipper")
///       = people with that flag on (set on the employee card; SharePoint flags load too, ECCM edits win);
///   type without a flag (IFIA)
///       = people a REQUIRED "Applies to" rule matches (function / job title / all employees)
///         plus everyone who holds one of that type.
/// </summary>
public sealed class Membership
{
    /// <summary>Phase 1 programmes that get a status (Eligible / At risk / Not eligible).</summary>
    public static readonly string[] Programmes = ["DG", "IFIA"];

    private readonly Dictionary<string, DocType> _types;
    private readonly IReadOnlyList<AppliesRule> _rules;
    private readonly Dictionary<(int, string), EmpFlag> _flags;

    public static readonly Membership Empty = new([], [], []);

    public Membership(IEnumerable<DocType> types, IReadOnlyList<AppliesRule> rules, IEnumerable<EmpFlag> flags)
    {
        _types = types.GroupBy(t => t.DocCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _rules = rules;
        _flags = flags.GroupBy(f => (f.EmployeeId, f.FlagCode.ToUpperInvariant())).ToDictionary(g => g.Key, g => g.First());
    }

    public DocType? Type(string docCode) => _types.GetValueOrDefault(docCode);

    /// <summary>Roll-out gate (sql\10, set by the Workspace): an "Applies to" rule only puts someone in a programme
    /// where the type is rolled out for them. Null = not gated. Holders and flagged people are always in.</summary>
    public Func<int, EmpRow, bool>? Available { get; set; }

    /// <summary>Programme name for screens: the flag label ("DG shipper") or the type code.</summary>
    public string Name(string docCode) => Type(docCode) is { HasFlag: true } t ? t.FlagLabel : docCode;

    public EmpFlag? Flag(int employeeId, string flagCode) => _flags.GetValueOrDefault((employeeId, flagCode.ToUpperInvariant()));
    public bool Flagged(int employeeId, string flagCode) => Flag(employeeId, flagCode)?.FlagYN == true;

    /// <summary>Flag-driven types (shown as switches on the employee card).</summary>
    public IEnumerable<DocType> FlagTypes => _types.Values.Where(t => t.HasFlag && t.ActiveYN).OrderBy(t => t.DocTypeId);

    public bool In(string docCode, EmpRow e, IReadOnlyList<CredRow> current) => Why(docCode, e, current) is not null;

    /// <summary>Why the person is in the programme (null = not in it).</summary>
    public string? Why(string docCode, EmpRow e, IReadOnlyList<CredRow> current)
    {
        var t = Type(docCode);
        if (t is { HasFlag: true })
            return Flagged(e.EmployeeId, t.EmployeeFlagCode!) ? $"Flag · {t.FlagLabel}" : null;

        if (t is not null)
        {
            var rule = _rules.Where(r => r.DocTypeId == t.DocTypeId && r.Requirement == "REQUIRED" && Applicability.Matches(r, e)).FirstOrDefault();
            if (rule is not null && Available?.Invoke(t.DocTypeId, e) != false) return $"Applies to · {rule.Label}";
        }
        return current.Any(c => string.Equals(c.DocCode, docCode, StringComparison.OrdinalIgnoreCase)) ? "Holds one" : null;
    }

    public List<string> Of(EmpRow e, IReadOnlyList<CredRow> current) => Programmes.Where(c => In(c, e, current)).ToList();
}
