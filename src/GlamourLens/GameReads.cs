using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;
using ClassJob = Lumina.Excel.Sheets.ClassJob;
using Race = GlamourLens.Core.Game.Race;

namespace GlamourLens;

internal sealed record SlotLook(string Slot, uint ItemId, string Item, uint? GlamourId, string? Glamour, string Dye1, string Dye2);

/// <summary>Everything GlamourLens reads from the game. Every method here must run on the framework thread.</summary>
internal sealed unsafe class GameReads(GameData data, Configuration config)
{
    private static readonly string[] SlotNames =
        ["Main Hand", "Off Hand", "Head", "Body", "Hands", "Waist", "Legs", "Feet", "Ears", "Neck", "Wrists", "Right Ring", "Left Ring", "Soul Crystal"];

    /// <summary>Null when Display Actions are allowed, otherwise why not.</summary>
    public static string? DisplayBlockedReason()
    {
        if (!Svc.ClientState.IsLoggedIn || Svc.Objects.LocalPlayer is null) return "not logged in";
        var c = Svc.Condition;
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51] || c[ConditionFlag.LoggingOut]) return "loading screen";
        if (c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.WatchingCutscene78] || c[ConditionFlag.OccupiedInCutSceneEvent]) return "in a cutscene";
        if (c[ConditionFlag.InCombat]) return "in combat";
        return null;
    }

    public static (Race Race, Gender Gender) Body()
    {
        var p = Svc.Objects.LocalPlayer ?? throw new ToolRefusal("Not logged in.");
        return ((Race)p.Customize[(int)CustomizeIndex.Race], (Gender)p.Customize[(int)CustomizeIndex.Gender]);
    }

    public List<SlotLook> CurrentLook()
    {
        var container = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        if (container == null || !container->IsLoaded) throw new ToolRefusal("Equipped items are not loaded yet.");
        var list = new List<SlotLook>();
        for (var i = 0; i < Math.Min(container->Size, SlotNames.Length); i++)
        {
            var it = container->GetInventorySlot(i);
            if (it == null || it->ItemId == 0 || SlotNames[i] is "Soul Crystal" or "Waist") continue;
            var id = ItemIds.Base(it->GetItemId());
            var glam = it->GetGlamourId();
            list.Add(Look(SlotNames[i], id, glam, it->GetStain(0), it->GetStain(1)));
        }

        return list;
    }

    public List<object> GlamourPlates()
    {
        if (!Svc.ClientState.IsLoggedIn || Svc.Objects.LocalPlayer is null) throw new ToolRefusal("Not logged in.");
        var manager = MirageManager.Instance();
        if (manager == null || !manager->GlamourPlatesLoaded)
            throw new ToolRefusal("Saved plates are not loaded. Open Glamour Plates in game and retry.");

        var plates = new List<object>();
        for (var i = 0; i < manager->GlamourPlates.Length; i++)
        {
            ref var plate = ref manager->GlamourPlates[i];
            var slots = new List<SlotLook>();
            for (var s = 0; s < plate.ItemIds.Length; s++)
            {
                var id = ItemIds.Base(plate.ItemIds[s]);
                if (id == 0) continue;
                // Plate slots omit the waist between hands and legs.
                slots.Add(Look(SlotNames[s < 5 ? s : s + 1], id, 0, plate.Stain0Ids[s], plate.Stain1Ids[s]));
            }
            if (slots.Count > 0) plates.Add(new { number = i + 1, slots });
        }
        return plates;
    }

    public List<object> Gearsets()
    {
        var module = RaptureGearsetModule.Instance();
        var jobs = Svc.Data.GetExcelSheet<ClassJob>();
        var list = new List<object>();
        for (var i = 0; i < module->Entries.Length; i++)
        {
            ref var e = ref module->Entries[i];
            if (!e.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists)) continue;
            list.Add(new { id = i + 1, name = e.NameString, job = jobs.GetRowOrDefault(e.ClassJob)?.Abbreviation.ExtractText() });
        }

        return list;
    }

    public object Gearset(string nameOrNumber)
    {
        var module = RaptureGearsetModule.Instance();
        var matches = new List<int>();
        for (var i = 0; i < module->Entries.Length; i++)
        {
            ref var e = ref module->Entries[i];
            if (!e.Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists)) continue;
            if (int.TryParse(nameOrNumber, out var n) ? n == i + 1 : NameMatch.Normalize(e.NameString) == NameMatch.Normalize(nameOrNumber))
                matches.Add(i);
        }

        if (matches.Count != 1)
            throw new ToolRefusal(matches.Count == 0
                ? $"No gearset \"{nameOrNumber}\". Use list_gearsets for the numbers."
                : $"Several gearsets are called \"{nameOrNumber}\" ({string.Join(", ", matches.Select(m => $"#{m + 1}"))}); use the number.");

        ref var g = ref module->Entries[matches[0]];
        var slots = new List<SlotLook>();
        for (var s = 0; s < Math.Min(g.Items.Length, SlotNames.Length); s++)
        {
            var item = g.Items[s];
            if (item.ItemId == 0 || SlotNames[s] is "Soul Crystal" or "Waist") continue;
            slots.Add(Look(SlotNames[s], ItemIds.Base(item.ItemId), item.GlamourId, item.Stain0Id, item.Stain1Id));
        }

        var job = Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault(g.ClassJob)?.Abbreviation.ExtractText();
        return new { id = matches[0] + 1, name = g.NameString, job, slots };
    }

    private SlotLook Look(string slot, uint itemId, uint glamourId, byte dye1, byte dye2) => new(
        slot, itemId, data.ItemName(itemId),
        glamourId == 0 ? null : ItemIds.Base(glamourId),
        glamourId == 0 ? null : data.ItemName(ItemIds.Base(glamourId)),
        data.DyeName(dye1), data.DyeName(dye2));

    public object Position()
    {
        var p = Svc.Objects.LocalPlayer ?? throw new ToolRefusal("Not logged in.");
        var territory = Svc.ClientState.TerritoryType;
        var mapId = Svc.ClientState.MapId;
        var info = GameData.MapInfo(mapId);
        return new
        {
            zone = GameData.Zone(territory),
            map = info?.Name,
            territoryId = territory,
            mapId,
            x = info is { } a ? MapMath.Round(MapMath.ToMap(p.Position.X, a.OffsetX, a.Size)) : (double?)null,
            y = info is { } b ? MapMath.Round(MapMath.ToMap(p.Position.Z, b.OffsetY, b.Size)) : (double?)null,
            flag = Flag(),
        };
    }

    public static object? Flag()
    {
        var agent = AgentMap.Instance();
        if (agent == null || agent->FlagMarkerCount == 0) return null;
        var f = agent->FlagMapMarkers[0];
        var info = GameData.MapInfo(f.MapId);
        return new
        {
            zone = GameData.Zone(f.TerritoryId),
            territoryId = f.TerritoryId,
            mapId = f.MapId,
            x = info is { } a ? MapMath.Round(MapMath.ToMap(f.XFloat, a.OffsetX, a.Size)) : (double?)null,
            y = info is { } b ? MapMath.Round(MapMath.ToMap(f.YFloat, b.OffsetY, b.Size)) : (double?)null,
        };
    }

    // ------------------------------------------------------------------ Owned

    /// <summary>
    /// Owned on the logged-in Character only: equipped, Glamour Dresser or Armoire.
    /// Sources, in order: Allagan Tools, then live data (saved as it is seen), then the saved copy, then unknown.
    /// </summary>
    public object Owned(uint itemId)
    {
        var where = new List<string>();
        if (IsEquipped(itemId)) where.Add("Equipped");

        RefreshSaved();
        var saved = config.Owned.GetValueOrDefault(Svc.PlayerState.ContentId);
        var dresserKnown = saved?.DresserSeenUtc is not null;
        var armoireKnown = saved?.ArmoireSeenUtc is not null;
        var savedWhere = new List<string>();
        if (dresserKnown && saved!.Dresser.Contains(itemId)) savedWhere.Add("Glamour Dresser");
        if (armoireKnown && saved!.Armoire.Contains(itemId)) savedWhere.Add("Armoire");
        var savedParts = new List<string>();
        if (dresserKnown) savedParts.Add($"Dresser as of {saved!.DresserSeenUtc!.Value.ToLocalTime():MMM d, HH:mm}");
        if (armoireKnown) savedParts.Add($"Armoire as of {saved!.ArmoireSeenUtc!.Value.ToLocalTime():MMM d, HH:mm}");
        var savedKnown = dresserKnown && (armoireKnown || data.CabinetRow(itemId) is null);
        var savedSource = savedParts.Count == 0 ? null : "GlamourLens saved " + string.Join("; ", savedParts);

        string source;
        bool known;
        if (Integrations.AllaganReady() && Integrations.AllaganOwned(itemId) is { } allagan && (allagan.Dresser || allagan.Armoire))
        {
            if (allagan.Dresser) where.Add("Glamour Dresser");
            if (allagan.Armoire) where.Add("Armoire");
            source = "Allagan Tools";
            known = true;
        }
        else if (savedWhere.Count > 0 || savedKnown)
        {
            // Allagan reporting 0 only means it hasn't seen it; it may never have seen the Dresser.
            where.AddRange(savedWhere);
            source = savedSource!;
            known = savedKnown;
        }
        else if (Integrations.AllaganReady())
        {
            source = "Allagan Tools found none, but GlamourLens has no saved Dresser/Armoire to confirm: open them once";
            return new { owned = where.Count > 0 ? true : (bool?)null, where, source };
        }
        else
        {
            source = savedSource ?? "unknown: open your Glamour Dresser and Armoire once";
            known = false;
        }

        return new { owned = where.Count > 0 ? true : known ? false : (bool?)null, where, source };
    }

    private static bool IsEquipped(uint itemId)
    {
        var c = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        if (c == null) return false;
        for (var i = 0; i < c->Size; i++)
        {
            var it = c->GetInventorySlot(i);
            if (it != null && it->ItemId != 0 && ItemIds.Base(it->GetItemId()) == itemId) return true;
        }

        return false;
    }

    private DateTime lastArmoireScan = DateTime.MinValue;

    /// <summary>Saves Dresser/Armoire contents whenever the game has them loaded. Framework thread.</summary>
    public void RefreshSaved()
    {
        var contentId = Svc.PlayerState.ContentId;
        if (contentId == 0) return;
        var saved = config.Owned.TryGetValue(contentId, out var s) ? s : config.Owned[contentId] = new SavedOwned();
        var changed = false;

        var mirage = MirageManager.Instance();
        if (mirage != null && mirage->PrismBoxLoaded)
        {
            var now = new HashSet<uint>();
            foreach (var id in mirage->PrismBoxItemIds)
                if (id != 0) now.Add(ItemIds.Base(id));
            if (!now.SetEquals(saved.Dresser) || saved.DresserSeenUtc is null) changed = true;
            saved.Dresser = now;
            saved.DresserSeenUtc = DateTime.UtcNow;
        }

        var cabinet = &UIState.Instance()->Cabinet;
        if (cabinet->IsCabinetLoaded() && DateTime.UtcNow - lastArmoireScan > TimeSpan.FromSeconds(30))
        {
            lastArmoireScan = DateTime.UtcNow;
            var now = new HashSet<uint>();
            foreach (var itemId in data.CabinetItems())
                if (data.CabinetRow(itemId) is { } row && cabinet->IsItemInCabinet(row)) now.Add(itemId);
            if (!now.SetEquals(saved.Armoire) || saved.ArmoireSeenUtc is null) changed = true;
            saved.Armoire = now;
            saved.ArmoireSeenUtc = DateTime.UtcNow;
        }

        if (changed) config.Save();
    }

    public static Vector3 FlagWorld(float x, float z) => new(x, 0, z);
}
