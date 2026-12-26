namespace GlamourLens.Core.Game;

public sealed record Candidate<T>(string Name, T Value, string Detail);

/// <summary>Outcome of resolving a user-supplied name: exactly one match, or a list to choose from.</summary>
public sealed record Resolution<T>(Candidate<T>? Match, IReadOnlyList<Candidate<T>> Candidates, string Query)
{
    public bool IsUnique => Match is not null;
}

/// <summary>
/// Resolves names without guessing: a unique exact (case-insensitive) match wins; otherwise a
/// unique substring match wins; anything else returns the candidates and no match.
/// </summary>
public static class NameMatch
{
    public const int MaxCandidates = 15;

    public static Resolution<T> Resolve<T>(string query, IEnumerable<Candidate<T>> all, Func<T, object> identity)
    {
        var q = Normalize(query);
        var exact = new List<Candidate<T>>();
        var partial = new List<Candidate<T>>();
        foreach (var c in all)
        {
            var n = Normalize(c.Name);
            if (n.Length == 0) continue;
            if (n == q) exact.Add(c);
            else if (n.Contains(q, StringComparison.Ordinal)) partial.Add(c);
        }

        // The same thing can appear under two languages' names; one thing is still unique.
        exact = Distinct(exact, identity);
        if (exact.Count == 1) return new(exact[0], exact, query);
        if (exact.Count > 1) return new(null, exact.Take(MaxCandidates).ToList(), query);

        partial = Distinct(partial, identity);
        if (partial.Count == 1) return new(partial[0], partial, query);
        return new(null, partial.OrderBy(c => c.Name.Length).Take(MaxCandidates).ToList(), query);
    }

    private static List<Candidate<T>> Distinct<T>(List<Candidate<T>> list, Func<T, object> identity) =>
        list.GroupBy(c => identity(c.Value)).Select(g => g.First()).ToList();

    public static string Normalize(string s) =>
        string.Join(' ', s.Trim().ToLowerInvariant()
                .Replace('\u2019', '\'')
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
