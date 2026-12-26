using Dalamud.Configuration;

namespace GlamourLens;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Loopback port. 18777 is DalamudMCP's; keep clear of it.</summary>
    public int Port { get; set; } = 18790;

    /// <summary>Bearer token, generated on first run. There is no token-less mode.</summary>
    public string Token { get; set; } = "";

    public int IdleMinutes { get; set; } = 30;

    /// <summary>Last-seen Glamour Dresser and Armoire contents per Character (content id).</summary>
    public Dictionary<ulong, SavedOwned> Owned { get; set; } = new();

    public void Save() => Svc.PluginInterface.SavePluginConfig(this);
}

[Serializable]
public sealed class SavedOwned
{
    public DateTime? DresserSeenUtc { get; set; }
    public HashSet<uint> Dresser { get; set; } = new();
    public DateTime? ArmoireSeenUtc { get; set; }
    public HashSet<uint> Armoire { get; set; } = new();
}
