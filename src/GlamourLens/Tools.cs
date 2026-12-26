using System.Text.Json.Nodes;
using GlamourLens.Core.Mcp;
using static GlamourLens.Core.Mcp.Schema;

namespace GlamourLens;

/// <summary>The complete tool list. Reads, Display Actions and mod reload (ADR 0001).</summary>
internal static class Tools
{
    public static IEnumerable<ToolDefinition> All(GameData data, GameReads reads, DisplayActions display, Snapshot snapshot)
    {
        yield return new ToolDefinition("get_current_look", ToolKind.Read,
            "What the player's Character is wearing right now: each Slot's Item, its Glamour if any, and Dyes.",
            Object(), async (_, _) => ToolResult.Json(new { slots = await Svc.Framework.RunOnFrameworkThread(reads.CurrentLook) }));

        yield return new ToolDefinition("list_glamour_plates", ToolKind.Read,
            "Nonempty saved glamour plates by in-game number, with each occupied slot and both dyes. Never applies a plate.",
            Object(), async (_, _) => ToolResult.Json(new { plates = await Svc.Framework.RunOnFrameworkThread(reads.GlamourPlates) }));

        yield return new ToolDefinition("list_gearsets", ToolKind.Read,
            "The player's saved gearsets: number, name and job.",
            Object(), async (_, _) => ToolResult.Json(new { gearsets = await Svc.Framework.RunOnFrameworkThread(reads.Gearsets) }));

        yield return new ToolDefinition("get_gearset", ToolKind.Read,
            "One saved gearset's Items, Glamours and Dyes per Slot. Does not equip it.",
            Object(("gearset", NameOrId("Gearset number (from list_gearsets) or exact name"), true)),
            async (a, _) =>
            {
                var key = a.GetNameOrId("gearset") ?? throw new ArgumentException("gearset is required");
                return ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() => reads.Gearset(key)));
            });

        yield return new ToolDefinition("get_position", ToolKind.Read,
            "The player's zone, map and map coordinates, plus the current map Flag if one is set.",
            Object(), async (_, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(reads.Position)));

        yield return new ToolDefinition("find_items", ToolKind.Read,
            "Search equippable Items by name (English or the client language). Returns id, Slot, dye channels and race/gender lock.",
            Object(("query", Str("Part of an item name"), true)),
            (a, _) =>
            {
                var q = a.GetString("query") ?? throw new ArgumentException("query is required");
                if (q.Trim().Length < 3) throw new ToolRefusal("Use at least 3 characters.");
                var found = data.SearchItems(q, 25);
                return Task.FromResult(ToolResult.Json(new { results = found, truncated = found.Count == 25 }));
            });

        yield return new ToolDefinition("check_owned", ToolKind.Read,
            "Whether the logged-in Character Owns an Item (equipped, Glamour Dresser or Armoire; never retainers or alts), and which source answered.",
            Object(("item", NameOrId("Item name or id"), true)),
            async (a, _) =>
            {
                var item = data.ResolveItem(a.GetNameOrId("item") ?? throw new ArgumentException("item is required"));
                var owned = await Svc.Framework.RunOnFrameworkThread(() => reads.Owned(item.Id));
                return ToolResult.Json(new { item = GameData.Describe(item), owned });
            });

        yield return new ToolDefinition("list_glamourer_designs", ToolKind.Read,
            "The player's saved Glamourer Designs (names and ids). Use preview_try_on_effects for the fitting-room appearance.",
            Object(("query", Str("Optional filter on the design name"), false)),
            async (a, _) =>
            {
                var q = a.GetString("query");
                var designs = await Svc.Framework.RunOnFrameworkThread(() =>
                    Integrations.GlamourerAvailable() ? Integrations.GlamourerDesigns() : throw new ToolRefusal("Glamourer is not loaded."));
                var list = designs.Where(d => q is null || d.Value.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => d.Value).Take(100).Select(d => new { id = d.Key, name = d.Value }).ToList();
                return ToolResult.Json(new { designs = list });
            });

        foreach (var tool in PreviewMods.Tools()) yield return tool;

        var tryOnItem = Object(
            ("item", NameOrId("Item name or id"), true),
            ("dye1", NameOrId("Optional first dye, name (e.g. \"Jet Black\") or id"), false),
            ("dye2", NameOrId("Optional second dye"), false));

        yield return new ToolDefinition("try_on", ToolKind.Display,
            "Open the game's Try On window on the player's screen with these Items and Dyes. Pins the preview so pieces stay together. Clears Try On first unless add is true. " +
            "Reports per Item whether it is Previewable (race/gender locks; job and level never matter) and Owned.",
            Object(("items", Array(tryOnItem, "Items to show, e.g. a whole outfit", 14), true),
                   ("add", Bool("Add to what Try On already shows instead of clearing it (default false)"), false)),
            async (a, ct) =>
            {
                var requests = new List<TryOnRequest>();
                foreach (var node in a["items"] as JsonArray ?? throw new ArgumentException("items is required"))
                {
                    if (node is not JsonObject o) throw new ArgumentException("each item must be an object");
                    var item = data.ResolveItem(o.GetNameOrId("item") ?? throw new ArgumentException("item is required"));
                    requests.Add(new TryOnRequest(item,
                        o.GetNameOrId("dye1") is { } d1 ? data.ResolveDye(d1) : (byte)0,
                        o.GetNameOrId("dye2") is { } d2 ? data.ResolveDye(d2) : (byte)0));
                }

                var result = await display.TryOn(requests, a.GetBool("add", false), ct);
                Plugin.Toast($"AI: Try On → {string.Join(", ", requests.Select(r => r.Item.Name))}");
                return ToolResult.Json(result);
            });

        yield return new ToolDefinition("try_on_design", ToolKind.Display,
            "Show a saved Glamourer Design in the game's Try On window (not applied to the Character), and report which pieces are not Owned.",
            Object(("design", Str("Design name or id from list_glamourer_designs"), true)),
            async (a, ct) =>
            {
                var key = a.GetString("design") ?? throw new ArgumentException("design is required");
                var (name, requests, skipped) = await Svc.Framework.RunOnFrameworkThread(() => DesignToRequests(data, key));
                var result = await display.TryOn(requests, false, ct);
                Plugin.Toast($"AI: Try On → design \"{name}\"");
                return ToolResult.Json(new { design = name, result, notShown = skipped });
            });

        yield return new ToolDefinition("set_map_flag", ToolKind.Display,
            "Set the player's map Flag and open the map there. Give a place (Aetheryte, NPC or landmark name, optionally with zone to narrow it), or a zone with x and y map coordinates. " +
            "This replaces the player's existing Flag; the old one is returned. Nothing is posted to chat.",
            Object(("place", Str("Aetheryte, NPC or landmark name"), false),
                   ("zone", Str("Zone name: with x and y, or to narrow a place"), false),
                   ("x", Num("Map X coordinate as shown in game"), false),
                   ("y", Num("Map Y coordinate as shown in game"), false)),
            async (a, _) =>
            {
                var place = a.GetString("place");
                var zone = a.GetString("zone");
                double? x = a.GetNumber("x"), y = a.GetNumber("y");
                object result;
                if (place is not null && x is null && y is null)
                {
                    var target = data.ResolvePlace(place, zone);
                    result = await display.SetFlag(target, null, null);
                    Plugin.Toast($"AI: map Flag → {target.Name} ({target.Zone})");
                }
                else if (place is null && zone is not null && x is { } mx && y is { } my)
                {
                    if (mx is < 1 or > 45 || my is < 1 or > 45) throw new ToolRefusal("Map coordinates run from 1 to about 42.");
                    var target = data.ResolveZone(zone);
                    result = await display.SetFlag(target, mx, my);
                    Plugin.Toast($"AI: map Flag → {target.Name} ({mx:0.0}, {my:0.0})");
                }
                else
                {
                    throw new ArgumentException("Give either place, or zone with x and y.");
                }

                return ToolResult.Json(result);
            });

        yield return new ToolDefinition("snapshot_try_on", ToolKind.Display,
            "A PNG cropped to Try On. Target effects, the separate target cast bar, other allowed HUD elements and tracked quest text may appear. Target names block capture. Overlapping chat, party lists and other foreground windows block capture.",
            Object(), async (_, ct) =>
            {
                var r = await snapshot.Take(ct);
                if (!r.IsError) Plugin.Toast("AI: Snapshot of Try On");
                return r;
            });
    }

    private static (string Name, List<TryOnRequest> Requests, List<object> Skipped) DesignToRequests(GameData data, string key)
    {
        if (!Integrations.GlamourerAvailable()) throw new ToolRefusal("Glamourer is not loaded.");
        var designs = Integrations.GlamourerDesigns();
        var matches = Guid.TryParse(key, out var g)
            ? designs.Where(d => d.Key == g).ToList()
            : designs.Where(d => d.Value.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = designs.Where(d => d.Value.Contains(key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count != 1)
            throw new ToolRefusal(matches.Count == 0
                ? $"No Glamourer design matches \"{key}\"."
                : $"\"{key}\" matches several designs, so nothing was shown: {string.Join("; ", matches.Take(15).Select(m => $"{m.Value} ({m.Key})"))}");

        var (id, name) = matches[0];
        var json = Integrations.GlamourerDesign(id) ?? throw new ToolRefusal("Glamourer returned no data for that design.");
        var requests = new List<TryOnRequest>();
        var skipped = new List<object>();
        if (json["Equipment"] is Newtonsoft.Json.Linq.JObject equipment)
        {
            foreach (var (slot, token) in equipment)
            {
                if (token is not Newtonsoft.Json.Linq.JObject piece || piece["ItemId"] is null) continue;
                if ((bool?)piece["Apply"] == false) continue;
                var itemId = (ulong)piece["ItemId"]!;
                if (itemId == 0 || itemId > uint.MaxValue / 2) continue; // "nothing" / empty slot markers
                var item = data.Item((uint)itemId);
                if (item is null)
                {
                    skipped.Add(new { slot, itemId, reason = "not an equippable item (Glamourer-only appearance?)" });
                    continue;
                }

                var applyDye = (bool?)piece["ApplyStain"] != false;
                requests.Add(new TryOnRequest(item,
                    applyDye ? (byte)((int?)piece["Stain"] ?? 0) : (byte)0,
                    applyDye ? (byte)((int?)piece["Stain2"] ?? 0) : (byte)0));
            }
        }

        if (requests.Count == 0) throw new ToolRefusal($"Design \"{name}\" has no gear to show.");
        return (name, requests, skipped);
    }
}
