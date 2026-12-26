using Dalamud.Game;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;
using Lumina.Excel.Sheets;
using Race = GlamourLens.Core.Game.Race;

namespace GlamourLens;

internal sealed record ItemInfo(uint Id, string Name, string Slot, byte DyeCount, bool Glamourable, RaceLock Lock);

internal sealed record PlaceInfo(string Name, string Kind, string Zone, uint TerritoryId, uint MapId, float WorldX, float WorldZ);

/// <summary>Name indexes over the game's sheets, in English and the client language. Built lazily, thread-safe.</summary>
internal sealed class GameData
{
    private readonly Lazy<ItemIndex> items = new(BuildItems);
    private readonly Lazy<List<Candidate<uint>>> dyes = new(BuildDyes);
    private readonly Lazy<Dictionary<uint, uint>> cabinetByItem = new(BuildCabinet);
    private readonly Lazy<List<Candidate<PlaceInfo>>> places = new(BuildPlaces);
    private readonly Lazy<List<Candidate<PlaceInfo>>> zones = new(BuildZones);

    private sealed record ItemIndex(Dictionary<uint, ItemInfo> ById, List<Candidate<uint>> Names);

    private static IEnumerable<ClientLanguage> Languages()
    {
        yield return ClientLanguage.English;
        if (Svc.ClientState.ClientLanguage != ClientLanguage.English) yield return Svc.ClientState.ClientLanguage;
    }

    public ItemInfo? Item(uint id) => items.Value.ById.GetValueOrDefault(ItemIds.Base(id));

    public string ItemName(uint id) => Item(id)?.Name ?? (Svc.Data.GetExcelSheet<Item>(ClientLanguage.English).GetRowOrDefault(ItemIds.Base(id))?.Name.ExtractText() is { Length: > 0 } n ? n : $"item {id}");

    public string DyeName(byte id) => id == 0 ? "none" : Svc.Data.GetExcelSheet<Stain>(ClientLanguage.English).GetRowOrDefault(id)?.Name.ExtractText() ?? $"dye {id}";

    public uint? CabinetRow(uint itemId) => cabinetByItem.Value.TryGetValue(itemId, out var row) ? row : null;

    public IEnumerable<uint> CabinetItems() => cabinetByItem.Value.Keys;

    /// <summary>Resolves an equippable Item by id or name; ambiguity becomes a refusal listing candidates.</summary>
    public ItemInfo ResolveItem(string nameOrId)
    {
        if (uint.TryParse(nameOrId, out var id))
            return Item(id) ?? throw new ToolRefusal($"No equippable item with id {id}.");

        var r = NameMatch.Resolve(nameOrId, items.Value.Names, v => v);
        if (r.Match is { } m) return items.Value.ById[m.Value];
        throw new ToolRefusal(Ambiguous("item", r));
    }

    public byte ResolveDye(string nameOrId)
    {
        if (uint.TryParse(nameOrId, out var id))
        {
            if (id == 0) return 0;
            if (id > byte.MaxValue || Svc.Data.GetExcelSheet<Stain>().GetRowOrDefault(id) is not { } row || row.Name.ExtractText().Length == 0)
                throw new ToolRefusal($"No dye with id {id}.");
            return (byte)id;
        }

        var r = NameMatch.Resolve(nameOrId.Replace(" dye", "", StringComparison.OrdinalIgnoreCase), dyes.Value, v => v);
        if (r.Match is { } m) return (byte)m.Value;
        throw new ToolRefusal(Ambiguous("dye", r));
    }

    /// <summary>A place by name, optionally narrowed to a zone. One NPC with several spots in a zone counts once.</summary>
    public PlaceInfo ResolvePlace(string name, string? zone)
    {
        IEnumerable<Candidate<PlaceInfo>> pool = places.Value;
        if (zone is not null)
        {
            var z = NameMatch.Normalize(zone);
            pool = pool.Where(c => NameMatch.Normalize(c.Value.Zone).Contains(z, StringComparison.Ordinal));
        }

        var r = NameMatch.Resolve(name, pool, p => p.Kind == "NPC"
            ? (p.Name, p.Kind, p.TerritoryId, 0f, 0f)
            : (p.Name, p.Kind, p.TerritoryId, MathF.Round(p.WorldX), MathF.Round(p.WorldZ)));
        if (r.Match is { } m) return m.Value;
        throw new ToolRefusal(Ambiguous("place", r));
    }

    public PlaceInfo ResolveZone(string name)
    {
        var r = NameMatch.Resolve(name, zones.Value, p => p.TerritoryId);
        if (r.Match is { } m) return m.Value;
        throw new ToolRefusal(Ambiguous("zone", r));
    }

    public List<object> SearchItems(string query, int max)
    {
        var q = NameMatch.Normalize(query);
        return items.Value.Names.Where(c => NameMatch.Normalize(c.Name).Contains(q, StringComparison.Ordinal))
            .Select(c => c.Value).Distinct().Take(max)
            .Select(id => (object)Describe(items.Value.ById[id])).ToList();
    }

    public static object Describe(ItemInfo i) => new
    {
        id = i.Id, name = i.Name, slot = i.Slot, dyeChannels = i.DyeCount, glamourable = i.Glamourable,
        raceGenderLock = i.Lock.Describe(),
    };

    private static string Ambiguous<T>(string what, Resolution<T> r) =>
        r.Candidates.Count == 0
            ? $"No {what} matches \"{r.Query}\". Nothing was shown."
            : $"\"{r.Query}\" matches several {what}s, so nothing was shown. Ask the player which one, or retry with an exact name or id{(what == "place" ? " (and zone, for places)" : "")}. Candidates: " +
              string.Join("; ", r.Candidates.Select(c => c.Detail.Length > 0 ? $"{c.Name} ({c.Detail})" : c.Name));

    private static ItemIndex BuildItems()
    {
        var byId = new Dictionary<uint, ItemInfo>();
        var names = new List<Candidate<uint>>();
        var races = Svc.Data.GetExcelSheet<EquipRaceCategory>();
        foreach (var lang in Languages())
        {
            foreach (var row in Svc.Data.GetExcelSheet<Item>(lang))
            {
                var slot = SlotName(row.EquipSlotCategory.RowId == 0 ? null : row.EquipSlotCategory.ValueNullable);
                if (slot is null or "Soul Crystal") continue;
                var name = row.Name.ExtractText();
                if (name.Length == 0) continue;
                if (lang == ClientLanguage.English)
                {
                    var lockRow = races.GetRowOrDefault(row.EquipRestriction.RowId);
                    byId[row.RowId] = new ItemInfo(row.RowId, name, slot, row.DyeCount, row.IsGlamorous, ToLock(lockRow));
                }

                names.Add(new Candidate<uint>(name, row.RowId, $"id {row.RowId}, {slot}"));
            }
        }

        names.RemoveAll(c => !byId.ContainsKey(c.Value));
        return new ItemIndex(byId, names);
    }

    private static RaceLock ToLock(EquipRaceCategory? row)
    {
        if (row is not { } r || r.RowId == 0) return RaceLock.None;
        var set = new HashSet<Race>();
        if (r.Hyur) set.Add(Race.Hyur);
        if (r.Elezen) set.Add(Race.Elezen);
        if (r.Lalafell) set.Add(Race.Lalafell);
        if (r.Miqote) set.Add(Race.Miqote);
        if (r.Roegadyn) set.Add(Race.Roegadyn);
        if (r.AuRa) set.Add(Race.AuRa);
        if (r.Hrothgar) set.Add(Race.Hrothgar);
        if (r.Viera) set.Add(Race.Viera);
        return new RaceLock(set, r.Male, r.Female);
    }

    private static string? SlotName(EquipSlotCategory? c)
    {
        if (c is not { } s) return null;
        if (s.MainHand != 0) return "Main Hand";
        if (s.OffHand != 0) return "Off Hand";
        if (s.Head != 0) return "Head";
        if (s.Body != 0) return "Body";
        if (s.Gloves != 0) return "Hands";
        if (s.Legs != 0) return "Legs";
        if (s.Feet != 0) return "Feet";
        if (s.Ears != 0) return "Ears";
        if (s.Neck != 0) return "Neck";
        if (s.Wrists != 0) return "Wrists";
        if (s.FingerL != 0 || s.FingerR != 0) return "Ring";
        if (s.SoulCrystal != 0) return "Soul Crystal";
        return null;
    }

    private static List<Candidate<uint>> BuildDyes()
    {
        var list = new List<Candidate<uint>>();
        foreach (var lang in Languages())
            foreach (var row in Svc.Data.GetExcelSheet<Stain>(lang))
                if (row.RowId != 0 && row.Name.ExtractText() is { Length: > 0 } n)
                    list.Add(new Candidate<uint>(n.Replace(" Dye", "", StringComparison.OrdinalIgnoreCase), row.RowId, $"id {row.RowId}"));
        return list;
    }

    private static Dictionary<uint, uint> BuildCabinet()
    {
        var d = new Dictionary<uint, uint>();
        foreach (var row in Svc.Data.GetExcelSheet<Cabinet>())
            if (row.Item.RowId != 0) d.TryAdd(row.Item.RowId, row.RowId);
        return d;
    }

    private static string ZoneName(uint territoryId) =>
        Svc.Data.GetExcelSheet<TerritoryType>(ClientLanguage.English).GetRowOrDefault(territoryId)?.PlaceName.ValueNullable?.Name.ExtractText() ?? $"territory {territoryId}";

    private static List<Candidate<PlaceInfo>> BuildPlaces()
    {
        var list = new List<Candidate<PlaceInfo>>();
        var markers = Svc.Data.GetSubrowExcelSheet<MapMarker>();

        foreach (var lang in Languages())
        {
            var placeNames = Svc.Data.GetExcelSheet<PlaceName>(lang);
            foreach (var map in Svc.Data.GetExcelSheet<Map>())
            {
                if (map.MapMarkerRange == 0 || map.TerritoryType.RowId == 0) continue;
                if (!markers.TryGetRow(map.MapMarkerRange, out var subrows)) continue;
                var zone = ZoneName(map.TerritoryType.RowId);
                foreach (var m in subrows)
                {
                    if (m.PlaceNameSubtext.RowId == 0) continue;
                    var name = placeNames.GetRowOrDefault(m.PlaceNameSubtext.RowId)?.Name.ExtractText();
                    if (string.IsNullOrEmpty(name)) continue;
                    var kind = m.DataType switch { 3 => "Aetheryte", 4 => "Aethernet shard", _ => "Landmark" };
                    var p = new PlaceInfo(name, kind, zone, map.TerritoryType.RowId, map.RowId,
                        (float)MapMath.PixelToWorld(m.X, map.OffsetX, map.SizeFactor),
                        (float)MapMath.PixelToWorld(m.Y, map.OffsetY, map.SizeFactor));
                    list.Add(new Candidate<PlaceInfo>(name, p, $"{kind}, {zone} ({MapMath.Round(MapMath.ToMap(p.WorldX, map.OffsetX, map.SizeFactor))}, {MapMath.Round(MapMath.ToMap(p.WorldZ, map.OffsetY, map.SizeFactor))})"));
                }
            }

            var npcs = Svc.Data.GetExcelSheet<ENpcResident>(lang);
            foreach (var level in Svc.Data.GetExcelSheet<Level>())
            {
                if (level.Type != 8 || level.Territory.RowId == 0 || level.Map.RowId == 0) continue;
                var npc = npcs.GetRowOrDefault(level.Object.RowId);
                var name = npc?.Singular.ExtractText();
                if (string.IsNullOrEmpty(name)) continue;
                name = char.ToUpperInvariant(name[0]) + name[1..];
                var zone = ZoneName(level.Territory.RowId);
                var p = new PlaceInfo(name, "NPC", zone, level.Territory.RowId, level.Map.RowId, level.X, level.Z);
                list.Add(new Candidate<PlaceInfo>(name, p, $"NPC, {zone}"));
            }
        }

        return list;
    }

    private static List<Candidate<PlaceInfo>> BuildZones()
    {
        var list = new List<Candidate<PlaceInfo>>();
        foreach (var lang in Languages())
        {
            var seen = new HashSet<string>();
            // Prefer towns and open-world zones when several territories share a name.
            foreach (var t in Svc.Data.GetExcelSheet<TerritoryType>(lang).OrderBy(t => t.TerritoryIntendedUse.RowId is 0 or 1 ? 0 : 1).ThenBy(t => t.RowId))
            {
                if (t.Map.RowId == 0) continue;
                var name = t.PlaceName.ValueNullable?.Name.ExtractText();
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                list.Add(new Candidate<PlaceInfo>(name, new PlaceInfo(name, "Zone", ZoneName(t.RowId), t.RowId, t.Map.RowId, 0, 0), $"territory {t.RowId}"));
            }
        }

        return list;
    }

    public static (short OffsetX, short OffsetY, ushort Size, string Name)? MapInfo(uint mapId)
    {
        var map = Svc.Data.GetExcelSheet<Map>(ClientLanguage.English).GetRowOrDefault(mapId);
        if (map is not { } m) return null;
        var name = m.PlaceNameSub.ValueNullable?.Name.ExtractText() is { Length: > 0 } sub
            ? $"{m.PlaceName.ValueNullable?.Name.ExtractText()} - {sub}"
            : m.PlaceName.ValueNullable?.Name.ExtractText() ?? $"map {mapId}";
        return (m.OffsetX, m.OffsetY, m.SizeFactor, name);
    }

    public static string Zone(uint territoryId) => ZoneName(territoryId);
}
