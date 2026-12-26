using Newtonsoft.Json.Linq;

namespace GlamourLens;

/// <summary>
/// The only calls GlamourLens makes into other plugins: a fixed allowlist of IPC
/// endpoints (ADR 0001). There is no generic IPC call. Actor writes are restricted to FittingRoomEffects.
/// </summary>
internal static class Integrations
{
    public static readonly IReadOnlyList<string> AllowedIpc =
    [
        "AllaganTools.IsInitialized",
        "AllaganTools.ItemCountOwned",
        "Glamourer.ApiVersion.V2",
        "Glamourer.GetDesignList.V2",
        "Glamourer.GetDesignJObject",
        "Penumbra.GetModList",
        "Penumbra.ReloadMod.V5",
        "CustomizePlus.Profile.GetList",
        "CustomizePlus.Profile.GetTemplates",
        "CustomizePlus.Profile.GetActiveProfileIdOnCharacter",
        "SimpleHeels.GetLocalPlayer",
        "Glamourer.ApplyState",
        "Glamourer.RevertState",
        "CustomizePlus.Profile.GetByUniqueId",
        "CustomizePlus.Profile.SetTemporaryProfileOnCharacter",
        "CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId",
    ];

    // Allagan Tools' own InventoryType values (CriticalCommonLib), not the game's.
    private const uint AllaganArmoire = 2500;
    private const uint AllaganGlamourChest = 2501;

    /// <summary>Whether Allagan Tools is loaded and has its inventories ready. Framework thread.</summary>
    public static bool AllaganReady()
    {
        try { return Svc.PluginInterface.GetIpcSubscriber<bool>("AllaganTools.IsInitialized").InvokeFunc(); }
        catch { return false; }
    }

    /// <summary>(inDresser, inArmoire) on the logged-in Character, or null if Allagan Tools can't answer.</summary>
    public static (bool Dresser, bool Armoire)? AllaganOwned(uint itemId)
    {
        try
        {
            var count = Svc.PluginInterface.GetIpcSubscriber<uint, bool, uint[], uint>("AllaganTools.ItemCountOwned");
            // Only the Dresser and Armoire types are asked for, so retainers and alts never count.
            var dresser = count.InvokeFunc(itemId, true, [AllaganGlamourChest]) + count.InvokeFunc(itemId + 1_000_000, true, [AllaganGlamourChest]);
            var armoire = count.InvokeFunc(itemId, true, [AllaganArmoire]);
            return (dresser > 0, armoire > 0);
        }
        catch { return null; }
    }

    public static bool GlamourerAvailable()
    {
        try { return Svc.PluginInterface.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2").InvokeFunc().Item1 >= 1; }
        catch { return false; }
    }

    public static Dictionary<Guid, string> GlamourerDesigns() =>
        Svc.PluginInterface.GetIpcSubscriber<Dictionary<Guid, string>>("Glamourer.GetDesignList.V2").InvokeFunc();

    public static JObject? GlamourerDesign(Guid id) =>
        Svc.PluginInterface.GetIpcSubscriber<Guid, JObject?>("Glamourer.GetDesignJObject").InvokeFunc(id);
}
