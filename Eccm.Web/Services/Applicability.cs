using Eccm.Web.Data;

namespace Eccm.Web.Services;

/// <summary>
/// "Applies to" rules of a credential type (catalog): a type with no rules applies to everyone (not targeted);
/// with rules it applies when any rule matches: All employees, all functions / all job titles (*),
/// or the employee's function (census customArea3) / job title.
/// Matching ignores case and surrounding spaces.
/// </summary>
public static class Applicability
{
    private static string N(string? s) => (s ?? "").Trim().ToUpperInvariant();

    public static bool Targeted(IEnumerable<AppliesRule> rules, int docTypeId) => rules.Any(r => r.DocTypeId == docTypeId);

    /// <summary>The rule that makes the type apply to this person (REQUIRED wins over OPTIONAL), or null.</summary>
    public static AppliesRule? Match(IEnumerable<AppliesRule> rules, int docTypeId, EmpRow e) =>
        rules.Where(r => r.DocTypeId == docTypeId && Matches(r, e))
             .OrderBy(r => r.Requirement == "REQUIRED" ? 0 : 1)
             .FirstOrDefault();

    /// <summary>ALL = everyone; value * = anyone HR gives a function / job title; otherwise that exact value.</summary>
    public static bool Matches(AppliesRule r, EmpRow e)
    {
        if (r.AppliesBy == "ALL") return true;
        var mine = N(r.AppliesBy == "FUNCTION" ? e.FunctionCode : e.JobTitle);
        if (mine.Length == 0) return false;
        return r.IsAll || N(r.AppliesValue) == mine;
    }

    public static bool AppliesTo(IEnumerable<AppliesRule> rules, int docTypeId, EmpRow e) =>
        !Targeted(rules, docTypeId) || Match(rules, docTypeId, e) is not null;

    /// <summary>Types expected for this person's role (targeted types whose rule matches), with the matching rule.</summary>
    /// <param name="available">optional roll-out gate (sql\10): only types rolled out for the person are expected</param>
    public static List<(DocType Type, AppliesRule Rule)> ExpectedFor(EmpRow e, IEnumerable<DocType> types, IReadOnlyList<AppliesRule> rules,
                                                                    Func<DocType, bool>? available = null) =>
        types.Where(t => t.ActiveYN && (available?.Invoke(t) ?? true))
             .Select(t => (Type: t, Rule: Match(rules, t.DocTypeId, e)))
             .Where(x => x.Rule is not null)
             .Select(x => (x.Type, x.Rule!))
             .ToList();
}
