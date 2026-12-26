using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using GlamourLens.Core.Mcp;

namespace GlamourLens;

internal sealed class ConfigWindow(Plugin plugin) : Window("GlamourLens###GlamourLensConfig")
{
    private bool showToken;
    private int port = plugin.Config.Port;
    private int idle = plugin.Config.IdleMinutes;

    public override void PreDraw()
    {
        Size = new Vector2(560, 0);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var cfg = plugin.Config;
        ImGui.TextWrapped("Lets Claude Code or Codex CLI on this computer read your glamour state and show things on your screen. " +
                          "Nothing it does reaches the game server. It has no chat, action, movement, equip or purchase tools.");
        ImGui.Separator();

        if (plugin.Running)
        {
            ImGui.TextColored(new Vector4(0.4f, 0.9f, 0.4f, 1), $"Listening on http://127.0.0.1:{plugin.RunningPort}/mcp");
            if (ImGui.Button("Stop")) plugin.Stop("turned off");
        }
        else
        {
            ImGui.TextColored(new Vector4(0.9f, 0.6f, 0.3f, 1), "Off (starts off every launch)");
            if (ImGui.Button("Start")) plugin.Start();
        }

        ImGui.SameLine();
        ImGui.TextDisabled($"Turns itself off after {cfg.IdleMinutes} idle minutes.");

        ImGui.Separator();
        ImGui.TextUnformatted("Token (send as \"Authorization: Bearer <token>\"):");
        var shown = showToken ? cfg.Token : new string('•', 20);
        ImGui.SetNextItemWidth(360);
        ImGui.InputText("##token", ref shown, 128, ImGuiInputTextFlags.ReadOnly);
        ImGui.SameLine();
        if (ImGui.Button(showToken ? "Hide" : "Show")) showToken = !showToken;
        ImGui.SameLine();
        if (ImGui.Button("Copy")) ImGui.SetClipboardText(cfg.Token);
        if (ImGui.Button("Regenerate token")) plugin.RegenerateToken();
        ImGui.SameLine();
        ImGui.TextDisabled("Clients must then be registered again.");

        ImGui.Separator();
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Port", ref port) && port is >= 1024 and <= 65535 && port != cfg.Port)
        {
            cfg.Port = port;
            cfg.Save();
        }

        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("Idle minutes", ref idle) && idle is >= 1 and <= 240 && idle != cfg.IdleMinutes)
        {
            cfg.IdleMinutes = idle;
            cfg.Save();
        }

        if (plugin.Running && port != plugin.RunningPort) ImGui.TextDisabled("Port change applies on next Start.");

        ImGui.Separator();
        if (ImGui.CollapsingHeader("Tools"))
        {
            foreach (var t in plugin.ToolList.OrderBy(t => t.Kind).ThenBy(t => t.Name))
                ImGui.BulletText($"{t.Name}  [{t.Kind}]");
        }
    }
}
