namespace GlamourLens.Core.Game;

public enum Race : byte { Hyur = 1, Elezen, Lalafell, Miqote, Roegadyn, AuRa, Hrothgar, Viera }

public enum Gender : byte { Male = 0, Female = 1 }

/// <summary>An Item's race and gender locks, from its EquipRaceCategory row.</summary>
public sealed record RaceLock(IReadOnlySet<Race> Races, bool Male, bool Female)
{
    public static readonly RaceLock None = new(Enum.GetValues<Race>().ToHashSet(), true, true);

    /// <summary>Previewable: Try On can show it on this Character. Job and level never matter for glamour.</summary>
    public bool Allows(Race race, Gender gender) =>
        Races.Contains(race) && (gender == Gender.Male ? Male : Female);

    public string Describe()
    {
        var parts = new List<string>();
        if (Races.Count < Enum.GetValues<Race>().Length) parts.Add(string.Join("/", Races.Order()));
        if (Male != Female) parts.Add(Male ? "male only" : "female only");
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }
}

public static class ItemIds
{
    /// <summary>Strips the HQ (1,000,000) and collectable (500,000) offsets the game adds to item ids.</summary>
    public static uint Base(uint id) => id switch
    {
        >= 2_000_000 => id, // event items and other non-gear ranges are left alone
        >= 1_000_000 => id - 1_000_000,
        >= 500_000 => id - 500_000,
        _ => id,
    };
}
