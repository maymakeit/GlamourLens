using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using GlamourLens.Core.Mcp;
using Newtonsoft.Json.Linq;
using static GlamourLens.Core.Mcp.Schema;
using Profile = (System.Guid Id, string Name, string Path, System.Collections.Generic.List<(string, ushort, byte, ushort)> Characters, int Priority, bool Enabled);
using Bone = (string, System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3, bool, bool, bool, System.Numerics.Vector3, bool);

namespace GlamourLens;

internal static class PreviewMods
{
    public static IEnumerable<ToolDefinition> Tools()
    {
        yield return new("list_penumbra_mods", ToolKind.Read,
            "Search installed Penumbra mods by directory or name. Returns up to 100 matches.",
            Object(("query", Str("Optional substring"), false)),
            async (a, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
            {
                var query = a.GetString("query") ?? "";
                var matches = Mods().Where(m => m.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || m.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(m => m.Key).ToList();
                return new { total = matches.Count, mods = matches.Take(100).Select(m => new { directory = m.Key, name = m.Value }).ToArray() };
            })));

        yield return new("reload_penumbra_mod", ToolKind.ModReload,
            "Reload one installed mod from disk globally, affecting all collections using it. Does not redraw. Use redraw_try_on separately.",
            Object(("directory", Str("Exact directory from list_penumbra_mods"), true)),
            async (a, ct) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
            {
                Check(ct);
                var directory = a.GetString("directory") ?? "";
                if (directory.Length == 0 || !Mods().TryGetValue(directory, out var name))
                    throw new ToolRefusal("Use an exact installed directory from list_penumbra_mods.");
                var code = Call("Penumbra", () => Svc.PluginInterface.GetIpcSubscriber<string, string, int>("Penumbra.ReloadMod.V5").InvokeFunc(directory, ""));
                if (code != 0) throw new ToolRefusal($"Penumbra reload returned code {code}.");
                Plugin.Toast($"AI: Reloaded Penumbra mod → {name}");
                return new { directory, name, scope = "all collections using this mod" };
            })));

        yield return new("redraw_try_on", ToolKind.Display,
            "Reopen the current Try On outfit to refresh modded models. Resets camera and pins the preview. Never redraws the player.",
            Object(), async (_, ct) => ToolResult.Json(await Redraw(ct)));

        yield return new("list_customize_profiles", ToolKind.Read,
            "Read current Customize+ profiles, excluding character assignments.",
            Object(), async (_, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
                Call("Customize+", () => Svc.PluginInterface.GetIpcSubscriber<IList<Profile>>("CustomizePlus.Profile.GetList").InvokeFunc()
                    .Select(p => new { id = p.Id, name = p.Name, path = p.Path, enabled = p.Enabled, priority = p.Priority }).ToArray()))));

        yield return new("get_customize_templates", ToolKind.Read,
            "Fetch fresh Customize+ template names, enabled flags and bone counts for a profile. Omit profile for the open Try On actor.",
            Object(("profile", Str("Profile UUID from list_customize_profiles"), false)),
            async (a, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() => Templates(a.GetString("profile")))));

        yield return new("get_simple_heels", ToolKind.Read,
            "Read Simple Heels' local player offset and temporary override status. This is not a measurement of Try On.",
            Object(), async (_, _) => ToolResult.Json(await Svc.Framework.RunOnFrameworkThread(() =>
            {
                var (normal, current) = HeelOffsets();
                return new { defaultOffset = normal, temporary = current.HasValue, temporaryY = current };
            })));
    }

    internal static (float Normal, float? Temporary) HeelOffsets() => Call("Simple Heels", () =>
    {
        var raw = Svc.PluginInterface.GetIpcSubscriber<string>("SimpleHeels.GetLocalPlayer").InvokeFunc();
        if (string.IsNullOrWhiteSpace(raw)) throw new ToolRefusal("No Simple Heels player data.");
        var config = JObject.Parse(raw);
        return ((float?)config["DefaultOffset"] ?? 0, (float?)(config["TempOffset"] as JObject)?["Y"]);
    });

    private static Dictionary<string, string> Mods() => Call("Penumbra", () =>
        Svc.PluginInterface.GetIpcSubscriber<Dictionary<string, string>>("Penumbra.GetModList").InvokeFunc());

    private static T Call<T>(string plugin, Func<T> invoke)
    {
        try { return invoke(); }
        catch (ToolRefusal) { throw; }
        catch (Exception ex) { throw new ToolRefusal($"{plugin} IPC unavailable or failed ({ex.GetType().Name})."); }
    }

    private static unsafe object Templates(string? profile)
    {
        Guid id;
        if (profile == null)
        {
            if (FittingRoomEffects.Current() == null) throw new ToolRefusal("Try On actor is not ready.");
            const ushort index = GlamourLens.Core.Game.FittingRoom.PreviewIndex;
            var active = Call("Customize+", () => Svc.PluginInterface.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter").InvokeFunc((ushort)index));
            if (active.Item1 != 0 || active.Item2 is not Guid current) throw new ToolRefusal("No active Customize+ profile for Try On.");
            id = current;
        }
        else if (!Guid.TryParse(profile, out id)) throw new ToolRefusal("Expected a profile UUID.");
        var (code, list) = Call("Customize+", () => Svc.PluginInterface.GetIpcSubscriber<Guid, (int, List<(Guid, string, List<Bone>, bool)>?)>("CustomizePlus.Profile.GetTemplates").InvokeFunc(id));
        if (code != 0 || list == null) throw new ToolRefusal($"Customize+ could not read this profile (code {code}).");
        return new { profile = id, templates = list.Select(t => new { id = t.Item1, name = t.Item2, bones = t.Item3.Count, enabled = t.Item4 }).ToArray() };
    }

    private static void Check(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (GameReads.DisplayBlockedReason() is { } reason) throw new ToolRefusal(reason);
    }

    private static unsafe AgentTryon* Open()
    {
        var agent = AgentTryon.Instance();
        if (agent == null || !agent->IsAgentActive()) throw new ToolRefusal("Open Try On first.");
        return agent;
    }

    // Penumbra's redraw queue explicitly excludes screen actors. Recreate the UI actor instead.
    private static async Task<object> Redraw(CancellationToken ct)
    {
        var items = await Svc.Framework.RunOnFrameworkThread(() => CaptureAndClose(ct));
        await Svc.Framework.DelayTicks(3, ct);
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var first = i == 0;
            await Svc.Framework.RunOnFrameworkThread(() => Restore(item, first, ct));
            await Svc.Framework.DelayTicks(1, ct);
        }
        Plugin.Toast("AI: Refreshed Try On");
        return new { restored = items.Length };
    }

    private static unsafe AgentTryon.TryOnItem[] CaptureAndClose(CancellationToken ct)
    {
        Check(ct);
        var agent = Open();
        var items = agent->TryOnItems.ToArray().Where(i => i.Id != 0).ToArray();
        if (items.Length == 0) throw new ToolRefusal("Try On has no preview items to restore.");
        agent->Hide();
        return items;
    }

    private static unsafe void Restore(AgentTryon.TryOnItem item, bool first, CancellationToken ct)
    {
        Check(ct);
        if (!first) Open()->SaveDeleteOutfit = true;
        if (!AgentTryon.TryOn(0, item.Id, item.Stain0Id, item.Stain1Id, item.GlamourId, item.ApplyCompanyCrest))
            throw new ToolRefusal($"Try On rejected item {item.Id}. Preview may be incomplete.");
        AgentTryon.Instance()->SaveDeleteOutfit = true;
    }
}
