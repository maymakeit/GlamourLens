using System.Text.RegularExpressions;

namespace GlamourLens.Tests;

/// <summary>
/// ADR 0001 as a test: the plugin's source must not contain any way to change server-side
/// state, and may call other plugins only through the named allowlist.
/// This runs without the game, so it guards every future edit.
/// </summary>
public sealed partial class SourceAuditTests
{
    private static readonly string PluginDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/GlamourLens"));

    private static IEnumerable<(string File, string Text)> Sources() =>
        Directory.EnumerateFiles(PluginDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (Path.GetFileName(f), File.ReadAllText(f)));

    // Comments are searched too: stripping them correctly needs a C# tokenizer ("//" appears in
    // URLs inside strings), and a forbidden name in a comment is cheap to reword.

    public static TheoryData<string> Forbidden() => new()
    {
        // chat and commands
        "ProcessChatBox", "SendChat", "SendMessage", "ProcessCommand", "RaptureShellModule", "ExecuteCommand", "ChatBox",
        // actions, movement, targeting, teleport
        "ActionManager", "UseAction", "Telepo", "Teleport", "MoveTo", "SetTarget", "TargetSystem", "InputManager",
        // equipping, inventory and glamour changes
        "EquipGearset", "MoveItem", "RestorePrismBox", "StoreNewOutfit", "StoreExistingOutfit", "WithdrawCabinetItem", "StoreCabinetItem",
        "ApplyGlamourPlate",
        // other plugins' write side, generic IPC actions
        "InvokeAction", "ApplyDesign", "ApplyAll", "SetItem",
        // memory writes and hooks
        "WriteProcessMemory", "Marshal.Write", "SafeMemory.Write", "IGameInteropProvider", "Hook<", "FireCallback", "ReceiveEvent(",
        // network
        "HttpClient", "WebRequest", "IPAddress.Any", "IPv6Any",
    };

    [Theory]
    [MemberData(nameof(Forbidden))]
    public void Plugin_source_has_no_game_action(string needle)
    {
        var hits = Sources().Where(s => s.Text.Contains(needle, StringComparison.Ordinal)).Select(s => s.File).ToList();
        Assert.True(hits.Count == 0, $"'{needle}' found in {string.Join(", ", hits)} — see docs/adr/0001-local-only-display-only.md");
    }

    [Fact]
    public void Ipc_is_only_called_through_the_allowlist()
    {
        var all = string.Join("\n", Sources().Select(s => s.Text));
        var allow = AllowlistRegex().Match(all);
        Assert.True(allow.Success, "AllowedIpc list not found");
        var allowed = LabelRegex().Matches(allow.Value).Select(m => m.Groups[1].Value).ToHashSet();

        var used = SubscriberRegex().Matches(all).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(used);
        // Every GetIpcSubscriber call must have been captured with a literal label (nested generics included).
        Assert.Equal(Regex.Matches(all, "GetIpcSubscriber<").Count, used.Count);
        Assert.All(used, label => Assert.Contains(label, allowed));
        Assert.Equal(allowed.Order(), used.Distinct().Order());
        Assert.All(allowed, label => Assert.True(label is
            "AllaganTools.IsInitialized" or "AllaganTools.ItemCountOwned" or
            "Glamourer.ApiVersion.V2" or "Glamourer.GetDesignList.V2" or "Glamourer.GetDesignJObject" or
            "Glamourer.ApplyState" or "Glamourer.RevertState" or
            "CustomizePlus.Profile.GetByUniqueId" or "CustomizePlus.Profile.SetTemporaryProfileOnCharacter" or
            "CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId" or
            "Penumbra.GetModList" or "Penumbra.ReloadMod.V5" or
            "CustomizePlus.Profile.GetList" or "CustomizePlus.Profile.GetTemplates" or
            "CustomizePlus.Profile.GetActiveProfileIdOnCharacter" or "SimpleHeels.GetLocalPlayer", label));
    }

    [GeneratedRegex(@"AllowedIpc\s*=\s*\[(.*?)\];", RegexOptions.Singleline)]
    private static partial Regex AllowlistRegex();

    [GeneratedRegex("\"([A-Za-z]+\\.[A-Za-z0-9.]+)\"")]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"GetIpcSubscriber<[^\n;]*?>\(""([^""]+)""\)")]
    private static partial Regex SubscriberRegex();

    [Fact]
    public void Actor_writes_are_confined_to_the_fitting_room()
    {
        var calls = Sources().SelectMany(s => s.Text.Split('\n').Select(line => (s.File, line)))
            .Where(s => s.line.Contains("GetIpcSubscriber") && Regex.IsMatch(s.line, "ApplyState|RevertState|SetTemporaryProfileOnCharacter"))
            .ToList();
        Assert.Equal(3, calls.Count);
        Assert.All(calls, c =>
        {
            Assert.Equal("FittingRoomEffects.cs", c.File);
            Assert.Matches(@"InvokeFunc\((appearance, )?PreviewIndex,", c.line);
        });
        Assert.All(Sources().Where(s => s.Text.Contains("SetDrawOffset(")),
            s => Assert.Equal("FittingRoomEffects.cs", s.File));
    }

    [Fact]
    public void Listener_binds_loopback_only()
    {
        var core = File.ReadAllText(Path.Combine(PluginDir, "../GlamourLens.Core/Endpoint/LoopbackServer.cs"));
        Assert.Contains("new TcpListener(IPAddress.Loopback, port)", core);
        Assert.DoesNotContain("Access-Control", core);
        Assert.DoesNotMatch(@"IPAddress\.(Any|IPv6Any)", core);
    }

    [Fact]
    public void Endpoint_is_not_started_automatically()
    {
        var plugin = File.ReadAllText(Path.Combine(PluginDir, "Plugin.cs"));
        var ctor = plugin[plugin.IndexOf("public Plugin(", StringComparison.Ordinal)..plugin.IndexOf("internal bool Running", StringComparison.Ordinal)];
        Assert.DoesNotContain("Start()", ctor);
    }
}
