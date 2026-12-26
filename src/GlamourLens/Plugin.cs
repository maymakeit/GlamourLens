using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using GlamourLens.Core.Endpoint;
using GlamourLens.Core.Mcp;

namespace GlamourLens;

public sealed class Plugin : IDalamudPlugin, IToolHost
{
    private const string Command = "/glens";

    internal readonly Configuration Config;
    private readonly FittingRoomEffects effects = new();
    private readonly GameData data = new();
    private readonly GameReads reads;
    private readonly Snapshot snapshot;
    private readonly PreviewCamera camera = new();
    private readonly McpProtocol protocol;
    private readonly WindowSystem windows = new("GlamourLens");
    private readonly ConfigWindow configWindow;

    private LoopbackServer? server;
    private long lastRequestTicks;
    private volatile string? displayBlocked = "not logged in";
    private DateTime lastSavedRefresh = DateTime.MinValue;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Svc>();
        Config = Svc.PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.Token.Length < 32)
        {
            Config.Token = EndpointGuard.NewToken();
            Config.Save();
        }

        reads = new GameReads(data, Config);
        snapshot = new Snapshot();
        protocol = new McpProtocol(Tools.All(data, reads, new DisplayActions(data, reads), snapshot).Concat(effects.Tools())
            .Append(camera.Tool()).Append(camera.Angles(snapshot)), this,
            typeof(Plugin).Assembly.GetName().Version?.ToString() ?? "0");

        configWindow = new ConfigWindow(this);
        windows.AddWindow(configWindow);
        Svc.PluginInterface.UiBuilder.Draw += windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        Svc.PluginInterface.UiBuilder.OpenMainUi += configWindow.Toggle;
        Svc.Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open GlamourLens. /glens on | off | status",
        });
        Svc.Framework.Update += OnUpdate;
        // Deliberately not started here: the endpoint starts off on every game launch.
    }

    internal bool Running => server is not null;
    internal int? RunningPort => server?.Port;
    internal IEnumerable<ToolDefinition> ToolList => protocol.Tools;

    internal void Start()
    {
        if (server is not null) return;
        try
        {
            var s = new LoopbackServer(new EndpointGuard(Config.Token, Config.Port), OnRequest, Audit);
            s.Start(Config.Port);
            server = s;
            Interlocked.Exchange(ref lastRequestTicks, DateTime.UtcNow.Ticks);
            Audit($"listening on http://127.0.0.1:{Config.Port}/mcp");
            Toast($"GlamourLens listening on 127.0.0.1:{Config.Port}. Turns off after {Config.IdleMinutes} idle minutes.");
        }
        catch (Exception ex)
        {
            Audit($"could not start: {ex.Message}");
            Toast($"GlamourLens could not start: {ex.Message}", NotificationType.Error);
        }
    }

    internal void Stop(string why)
    {
        var s = Interlocked.Exchange(ref server, null);
        if (s is null) return;
        camera.RestoreBatch();
        effects.Update(stopping: true);
        s.Dispose();
        Audit($"stopped ({why})");
        Toast($"GlamourLens stopped ({why}).");
    }

    internal void RegenerateToken()
    {
        var wasRunning = Running;
        Stop("token regenerated");
        Config.Token = EndpointGuard.NewToken();
        Config.Save();
        if (wasRunning) Start();
    }

    private Task<string?> OnRequest(string body, CancellationToken ct)
    {
        Interlocked.Exchange(ref lastRequestTicks, DateTime.UtcNow.Ticks);
        return protocol.Handle(body, ct);
    }

    private void OnUpdate(IFramework framework)
    {
        displayBlocked = GameReads.DisplayBlockedReason();
        effects.Update();
        camera.ObserveWindow();

        if (DateTime.UtcNow - lastSavedRefresh > TimeSpan.FromSeconds(5) && Svc.ClientState.IsLoggedIn)
        {
            lastSavedRefresh = DateTime.UtcNow;
            try { reads.RefreshSaved(); }
            catch (Exception ex) { Svc.Log.Warning(ex, "[GlamourLens] could not save Dresser/Armoire"); }
        }

        if (server is not null && DateTime.UtcNow.Ticks - Interlocked.Read(ref lastRequestTicks) > TimeSpan.FromMinutes(Config.IdleMinutes).Ticks)
            Stop($"{Config.IdleMinutes} minutes without requests");
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "on": Start(); break;
            case "off": Stop("turned off"); break;
            case "status":
                Toast(Running ? $"GlamourLens is listening on 127.0.0.1:{Config.Port}." : "GlamourLens is off.");
                break;
            default: configWindow.Toggle(); break;
        }
    }

    // ------------------------------------------------------------------ IToolHost

    string? IToolHost.DisplayBlockedReason() => displayBlocked;

    public void Audit(string line) => Svc.Log.Information($"[GlamourLens] {line}");

    void IToolHost.Notify(string message) => Toast(message);

    internal static void Toast(string message, NotificationType type = NotificationType.Info) =>
        Svc.Notifications.AddNotification(new Notification { Title = "GlamourLens", Content = message, Type = type });

    public void Dispose()
    {
        Svc.Framework.Update -= OnUpdate;
        camera.RestoreBatch();
        effects.Update(stopping: true);
        Stop("plugin unloaded");
        Svc.Commands.RemoveHandler(Command);
        Svc.PluginInterface.UiBuilder.Draw -= windows.Draw;
        Svc.PluginInterface.UiBuilder.OpenConfigUi -= configWindow.Toggle;
        Svc.PluginInterface.UiBuilder.OpenMainUi -= configWindow.Toggle;
        windows.RemoveAllWindows();
        snapshot.Dispose();
        Config.Save();
    }
}
