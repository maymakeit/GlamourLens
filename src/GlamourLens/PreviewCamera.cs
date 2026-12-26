using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;
using static GlamourLens.Core.Mcp.Schema;

namespace GlamourLens;

internal sealed partial class PreviewCamera
{
    private readonly WindowPlacement placement = new();
    private readonly record struct Move(int? X, int? Y, bool Auto);


    public ToolDefinition Tool() => new("adjust_try_on_view", ToolKind.Display,
        "Inspect an outfit in the open Fitting Room. Reads window position, dimensions, screen size and scale with no arguments. " +
        "Applies camera reset, zoom, then pan. Window scale changes only when supplied. " +
        "Use snapshot_try_on to check framing. Record x, y and windowPercent before moving and pass them back to restore.",
        Object(("zoom", Num("Relative zoom, -20 to 20. Negative zooms in, positive zooms out. Try -6 for details."), false),
            ("panX", Num("Relative pan, -500 to 500. Positive moves the outfit right to inspect the left side."), false),
            ("panY", Num("Relative pan, -500 to 500. Positive frames lower details, negative frames higher. Start with 70."), false),
            ("reset", Bool("Reset the preview camera to its default position before adjustments"), false),
            ("x", Num("Absolute left edge in game pixels, clamped to screen"), false),
            ("y", Num("Absolute top edge in game pixels, clamped to screen"), false),
            ("autoPlace", Bool("Find a nearby screenshot-safe position after resizing, e.g. with windowPercent 200. Omit x and y."), false),
            ("windowPercent", Num("Absolute Fitting Room scale: 60, 80, 90, 100, 110, 120, 140, 160, 180 or 200"), false)),
        async (args, ct) =>
        {
            double? Number(string key) => !args.ContainsKey(key) ? null :
                args.GetNumber(key) ?? throw new ToolRefusal($"{key} must be a number.");
            var view = PreviewView.Create(Number("zoom") ?? 0, Number("panX") ?? 0, Number("panY") ?? 0,
                args.GetBool("reset", false), Number("windowPercent"));
            int? Coordinate(string key) => Number(key) switch
            {
                null => null,
                double v when v == Math.Truncate(v) && v is >= short.MinValue and <= short.MaxValue => (int)v,
                _ => throw new ToolRefusal($"{key} must be a whole pixel coordinate.")
            };
            var move = new Move(Coordinate("x"), Coordinate("y"), args.GetBool("autoPlace", false));
            if (move.Auto && (move.X.HasValue || move.Y.HasValue))
                throw new ToolRefusal("Use autoPlace or explicit coordinates separately.");
            var before = await Svc.Framework.RunOnFrameworkThread(() => Adjust(view, move, ct));
            if (view == default && move == default) return ToolResult.Json(before);
            Plugin.Toast("AI: Adjusted Try On view");
            await Svc.Framework.DelayTicks(3, ct);
            var after = await Svc.Framework.RunOnFrameworkThread(() => Adjust(default, default, ct));
            return ToolResult.Json(new { before, after });
        });

    private unsafe object Adjust(PreviewView view, Move move, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (GameReads.DisplayBlockedReason() is { } reason) throw new ToolRefusal(reason);
        var manager = RaptureAtkUnitManager.Instance();
        var window = manager == null ? null : manager->GetAddonByName("Tryon");
        var agent = AgentTryon.Instance();
        if (window == null || !window->IsVisible || window->RootNode == null || agent == null ||
            FittingRoomEffects.Current() == null || agent->CharaView.Camera == null)
            throw new ToolRefusal("Open Try On and wait for its camera to load.");

        var device = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device.Instance();
        if (device == null || device->Width is 0 or > 32767 || device->Height is 0 or > 32767)
            throw new ToolRefusal("Game viewport unavailable.");
        int screenWidth = (int)device->Width, screenHeight = (int)device->Height;
        var original = Bounds(window);
        float oldScale = window->Scale;
        var state = FramingState();
        var before = new { previewPosition = new[] { state.Position.X, state.Position.Y, state.Position.Z },
            drawPosition = new[] { state.Draw.X, state.Draw.Y, state.Draw.Z }, fov = state.Fov, x = original.X, y = original.Y, width = original.Width, height = original.Height,
            screenWidth, screenHeight, windowPercent = MathF.Round(oldScale * 100) };
        if (view.Scale != null || move != default)
        {
            var anchor = placement.Anchor(original);
            var requested = (X: move.X ?? anchor.X, Y: move.Y ?? anchor.Y);
            bool resize = view.Scale.HasValue && view.Scale.Value != oldScale;
            if (resize) window->SetScale(view.Scale!.Value, false);
            try
            {
                var bounds = Bounds(window) with { X = requested.X, Y = requested.Y };
                var destination = WindowPlacement.Fit(bounds, screenWidth, screenHeight);
                if (move.Auto)
                {
                    var windows = Snapshot.VisibleWindows();
                    var target = windows.FirstOrDefault(w => w.Name == "Tryon")
                        ?? throw new ToolRefusal("Try On is not visible.");
                    destination = WindowPlacement.FindClear(target with { Bounds = bounds }, windows, screenWidth, screenHeight)
                        ?? throw new ToolRefusal("No clear space at this size. Try a smaller windowPercent.");
                    requested = (destination.X, destination.Y);
                }
                window->SetPosition((short)destination.X, (short)destination.Y);
                placement.Remember(Bounds(window), requested);
            }
            catch
            {
                if (resize) window->SetScale(oldScale, false);
                window->SetPosition((short)original.X, (short)original.Y);
                throw;
            }
        }
        ApplyFraming(view);
        if (view.Reset || view.Zoom != 0 || view.PanX != 0 || view.PanY != 0)
            history.Record((nint)agent->CharaView.Camera, view);
        return before;
    }

    private static unsafe void ApplyFraming(PreviewView view)
    {
        var agent = AgentTryon.Instance();
        if (view.Reset) agent->CharaView.ResetPositions();
        if (view.Zoom != 0) agent->CharaView.SetCameraDistance(view.Zoom);
        if (view.PanX != 0 || view.PanY != 0) agent->CharaView.SetCameraXAndY(view.PanX, view.PanY);
    }

    private static unsafe Rect Bounds(AtkUnitBase* window)
    {
        ushort width = 0, height = 0;
        window->GetSize(&width, &height, true);
        return new Rect(window->X, window->Y, width, height);
    }
}
