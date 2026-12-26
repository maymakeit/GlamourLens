using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;

namespace GlamourLens;

internal sealed record TryOnRequest(ItemInfo Item, byte Dye1, byte Dye2);

/// <summary>
/// The Display Actions: things shown only on the Owner's screen. Nothing here sends anything to
/// the game server. The source audit test forbids chat, action, movement, equip and IPC-apply calls.
/// </summary>
internal sealed class DisplayActions(GameData data, GameReads reads)
{
    public async Task<object> TryOn(IReadOnlyList<TryOnRequest> requests, bool addToCurrent, CancellationToken ct)
    {
        var (race, gender) = await Svc.Framework.RunOnFrameworkThread(GameReads.Body).ConfigureAwait(false);
        var shown = new List<object>();
        var skipped = new List<object>();
        var toShow = new List<TryOnRequest>();
        foreach (var r in requests)
        {
            if (!r.Item.Lock.Allows(race, gender))
            {
                skipped.Add(new { item = r.Item.Name, id = r.Item.Id, reason = $"not Previewable on a {gender} {race}: locked to {r.Item.Lock.Describe()}" });
                continue;
            }

            toShow.Add(r);
        }

        if (toShow.Count == 0)
            return new { shown, skipped, note = "Nothing could be shown." };

        var hid = !addToCurrent && await Svc.Framework.RunOnFrameworkThread(CloseTryOn).ConfigureAwait(false);
        if (hid) await Svc.Framework.DelayTicks(3, ct).ConfigureAwait(false);

        foreach (var r in toShow)
        {
            ct.ThrowIfCancellationRequested();
            await Svc.Framework.RunOnFrameworkThread(() =>
            {
                if (GameReads.DisplayBlockedReason() is { } reason) throw new ToolRefusal(reason);
                // The first item opens the window. Pin before replacing an existing preview.
                if (addToCurrent || shown.Count > 0) PinTryOn();
                var dyeNote = new List<string>();
                var d1 = r.Dye1;
                var d2 = r.Dye2;
                if (d1 != 0 && r.Item.DyeCount < 1) { dyeNote.Add("item can't be dyed"); d1 = 0; }
                if (d2 != 0 && r.Item.DyeCount < 2) { dyeNote.Add("item has no second dye channel"); d2 = 0; }

                if (AgentTryon.TryOn(0, r.Item.Id, d1, d2))
                {
                    PinTryOn();
                    shown.Add(new
                    {
                        item = r.Item.Name, id = r.Item.Id, slot = r.Item.Slot,
                        dye1 = data.DyeName(d1), dye2 = data.DyeName(d2),
                        dyeNote = dyeNote.Count > 0 ? string.Join("; ", dyeNote) : null,
                        glamourable = r.Item.Glamourable ? (bool?)null : false,
                        owned = reads.Owned(r.Item.Id),
                    });
                }
                else
                {
                    skipped.Add(new { item = r.Item.Name, id = r.Item.Id, reason = "the game's Try On refused it" });
                }
            }).ConfigureAwait(false);
            // Give the UI a frame to process the slot before adding another.
            await Svc.Framework.DelayTicks(1, ct).ConfigureAwait(false);
        }

        return new { shown, skipped, cleared = !addToCurrent };
    }

    public async Task<object> SetFlag(PlaceInfo target, double? mapX, double? mapY)
    {
        var info = GameData.MapInfo(target.MapId) ?? throw new ToolRefusal("That zone has no map.");
        var worldX = mapX is { } mx ? (float)MapMath.ToWorld(mx, info.OffsetX, info.Size) : target.WorldX;
        var worldZ = mapY is { } my ? (float)MapMath.ToWorld(my, info.OffsetY, info.Size) : target.WorldZ;

        return await Svc.Framework.RunOnFrameworkThread(() =>
        {
            var previous = GameReads.Flag();
            PlaceFlag(target, worldX, worldZ);
            return (object)new
            {
                flag = new
                {
                    place = target.Kind == "Zone" ? null : target.Name,
                    kind = target.Kind,
                    zone = target.Zone,
                    map = info.Name,
                    x = MapMath.Round(MapMath.ToMap(worldX, info.OffsetX, info.Size)),
                    y = MapMath.Round(MapMath.ToMap(worldZ, info.OffsetY, info.Size)),
                },
                previousFlag = previous,
                note = previous is null ? null : "Your previous Flag was replaced; its location is in previousFlag.",
            };
        }).ConfigureAwait(false);
    }

    // Only the fitting room's Save/Delete Outfit toggle, never the character's equipment.
    private static unsafe void PinTryOn()
    {
        var agent = AgentTryon.Instance();
        if (agent == null) throw new ToolRefusal("Try On is unavailable.");
        agent->SaveDeleteOutfit = true;
    }

    /// <summary>Closing Try On resets it, so the next items start from the Current Look.</summary>
    private static unsafe bool CloseTryOn()
    {
        var agent = AgentTryon.Instance();
        if (agent == null || !agent->IsAgentActive()) return false;
        agent->Hide();
        return true;
    }

    private static unsafe void PlaceFlag(PlaceInfo target, float worldX, float worldZ)
    {
        var agent = AgentMap.Instance();
        if (agent == null) throw new ToolRefusal("The map is not available.");
        agent->SetFlagMapMarker(target.TerritoryId, target.MapId, GameReads.FlagWorld(worldX, worldZ));
        agent->OpenMap(target.MapId, target.TerritoryId, target.Kind == "Zone" ? null : target.Name);
    }
}
