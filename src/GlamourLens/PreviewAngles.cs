using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Text.Json.Nodes;
using System.Numerics;
using GlamourLens.Core.Game;
using GlamourLens.Core.Mcp;
using static GlamourLens.Core.Mcp.Schema;

namespace GlamourLens;

internal sealed partial class PreviewCamera
{
    private readonly record struct CameraState(Vector3 Position, Vector3 Draw, float Fov)
    {
        public bool Matches(CameraState other) =>
            Vector3.DistanceSquared(Position, other.Position) < 0.000001f &&
            Vector3.DistanceSquared(Draw, other.Draw) < 0.000001f &&
            MathF.Abs(Fov - other.Fov) < 0.0001f;
    }

    private static unsafe CameraState FramingState()
    {
        var actor = FittingRoomEffects.Current();
        if (actor == null) throw new ToolRefusal("Try On is not ready.");
        var render = AgentTryon.Instance()->CharaView.Camera->RenderCamera;
        return new(actor->Position, actor->DrawObject->Position, render == null ? 0f : render->FoV);
    }

    private sealed record SavedView(nint Window, nint Actor, nint Camera, Rect Bounds,
        (int X, int Y) Anchor, float Scale, float Yaw, PreviewView[] Inputs, CameraState State)
    {
        public nint Model { get; init; }
        public Quaternion Original { get; init; }
        public Quaternion? ShotRotation { get; set; }
        public bool FramingChanged { get; set; }
        public float PendingDrag { get; set; }
        public PreviewView? OriginalFraming { get; set; }
    }

    private readonly FramingHistory history = new();
    private SavedView? batch;

    internal unsafe void ObserveWindow()
    {
        if (batch is { ShotRotation: { } rotation } saved && SameView(saved))
            SetOrientation(saved, rotation);
        if (!history.HasInputs) return;
        var agent = AgentTryon.Instance();
        if (agent == null || !agent->IsAgentActive()) history.Clear();
    }

    private static unsafe void SetOrientation(SavedView saved, Quaternion rotation)
    {
        var actor = FittingRoomEffects.Current();
        if (actor != null && (nint)actor->DrawObject == saved.Model)
            actor->DrawObject->Rotation = rotation;
    }

    private static void RestoreFraming(SavedView saved)
    {
        if (saved.PendingDrag != 0)
        {
            ApplyFraming(new PreviewView(0, -saved.PendingDrag, 0, false, null));
            saved.PendingDrag = 0;
            return;
        }
        if (saved.OriginalFraming is { } original)
        {
            ApplyFraming(original);
            return;
        }
        // Only used if the window closes or the plugin stops during calibration.
        ApplyFraming(new PreviewView(0, 0, 0, true, null));
        foreach (var input in saved.Inputs) ApplyFraming(input);
    }

    public ToolDefinition Angles(Snapshot snapshot) => new("snapshot_try_on_angles", ToolKind.Display,
        "Take labeled PNGs of open Try On in requested order at 200% with automatic placement. Defaults to front, side (90°), back. " +
        "Numbers keep the starting framing. Objects start from default framing per shot. Restores the window, rotation, zoom and pan. Object shots accept tilt in degrees via a preview model rotation. Same HUD restrictions as snapshot_try_on.",
        Object(("angles", Schema.Array(new JsonObject
        {
            ["oneOf"] = new JsonArray(
                new JsonObject { ["type"] = "number", ["minimum"] = -360, ["maximum"] = 360 },
                Object(("angle", Num("Absolute degrees from front, -360 to 360"), true),
                    ("tilt", Num("Vertical tilt in degrees from -30 to 30, default 0"), false),
                    ("zoom", Num("From default, -20 to 20. Negative zooms in."), false),
                    ("panX", Num("From center, -500 to 500. Positive moves outfit right."), false),
                    ("panY", Num("From center, -500 to 500. Negative frames higher details."), false)))
        }, "Use numbers for the original framing or objects with angle and optional tilt, zoom, panX and panY. An object with only angle gives a full outfit.",
            PreviewAngle.MaxCount), false)), async (args, ct) =>
        {
            var angles = PreviewAngle.Parse(args);
            var images = new List<LabeledPng>(angles.Length);
            await Snapshot.WaitUntilLoaded(ct);
            var saved = await Svc.Framework.RunOnFrameworkThread(() => BeginBatch(ct));
            bool restored;
            try
            {
                var measured = false;
                foreach (var (label, yaw, framing, tilt) in angles)
                {
                    if (framing.HasValue && !measured)
                    {
                        await MeasureFraming(saved, ct);
                        measured = true;
                    }
                    await Svc.Framework.RunOnFrameworkThread(() => Frame(saved, framing, ct));
                    // A reset may not have reached the actor rotation until the following frame.
                    await Svc.Framework.DelayTicks(2, ct);
                    await Svc.Framework.RunOnFrameworkThread(() =>
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!ReferenceEquals(saved, batch) || !SameView(saved)) throw new ToolRefusal("Try On changed.");
                        Face(yaw);
                        // Native pitch has no visible effect in Try On. Apply screen-space
                        // pitch after yaw to the guarded preview model for this shot only.
                        var basis = framing.HasValue ? Quaternion.Identity :
                            saved.Original * Quaternion.CreateFromAxisAngle(Vector3.UnitY, -saved.Yaw);
                        saved.ShotRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, tilt)
                            * basis * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
                        SetOrientation(saved, saved.ShotRotation.Value);
                    });
                    var result = await snapshot.Take(ct, () => ValidFrame(saved, yaw, ct));
                    if (result.IsError || result.Png == null) throw new ToolRefusal($"{label}: {result.Text}");
                    images.Add(new(label, result.Png));
                }
            }
            finally
            {
                // Cancellation of the request must not cancel the camera cleanup.
                restored = await Svc.Framework.RunOnFrameworkThread(() => RestoreBatch(saved));
            }
            await Svc.Framework.DelayTicks(2, ct);
            if (restored && !await Svc.Framework.RunOnFrameworkThread(() => IsRestored(saved)))
            {
                await Svc.Framework.RunOnFrameworkThread(() =>
                {
                    if (!SameView(saved)) return;
                    Face(saved.Yaw);
                    SetOrientation(saved, saved.Original);
                });
                await Svc.Framework.DelayTicks(2, ct);
            }
            if (!restored || !await Svc.Framework.RunOnFrameworkThread(() => IsRestored(saved)))
                throw new ToolRefusal("Try On changed during capture. Could not restore the original view.");
            Plugin.Toast($"AI: Try On → {images.Count} screenshot(s)");
            return new ToolResult($"Try On at 200%: {string.Join(", ", images.Select(i => i.Label))}. Original view restored.", Images: images);
        });

    private static unsafe AtkUnitBase* Window()
    {
        var manager = RaptureAtkUnitManager.Instance();
        return manager == null ? null : manager->GetAddonByName("Tryon");
    }

    private unsafe SavedView BeginBatch(CancellationToken ct)
    {
        Adjust(default, default, ct);
        var window = Window();
        var actor = FittingRoomEffects.Current();
        if (window == null || actor == null || !float.IsFinite(actor->Rotation) ||
            !(((Quaternion)actor->DrawObject->Rotation).LengthSquared() is > 0.999f and < 1.001f))
            throw new ToolRefusal("Try On is not ready.");
        var bounds = Bounds(window);
        return batch = new((nint)window, (nint)actor, (nint)AgentTryon.Instance()->CharaView.Camera,
            bounds, placement.Anchor(bounds), window->Scale, actor->Rotation, history.Save((nint)AgentTryon.Instance()->CharaView.Camera), FramingState())
            { Model = (nint)actor->DrawObject, Original = actor->DrawObject->Rotation };
    }

    private static unsafe bool SameView(SavedView saved)
    {
        var window = Window();
        return (nint)window == saved.Window && window->IsVisible && window->RootNode != null
            && (nint)FittingRoomEffects.Current() == saved.Actor
            && (nint)FittingRoomEffects.Current()->DrawObject == saved.Model
            && (nint)AgentTryon.Instance()->CharaView.Camera == saved.Camera;
    }

    private static unsafe void Face(float yaw)
    {
        var actor = FittingRoomEffects.Current();
        if (actor == null) throw new ToolRefusal("Try On closed.");
        float delta = MathF.IEEERemainder(yaw - actor->Rotation, MathF.Tau);
        if (MathF.Abs(delta) > 0.00001f)
            AgentTryon.Instance()->CharaView.SetCameraYawAndPitch(delta * 100f, 0);
    }

    // The Fitting Room reports a constant field of view. Instead, measure how far a
    // short pan moves the model at the current zoom and at two known zoom settings.
    private async Task MeasureFraming(SavedView saved, CancellationToken ct)
    {
        void CheckView()
        {
            if (!ReferenceEquals(saved, batch) || !SameView(saved))
                throw new ToolRefusal("Try On changed during camera measurement.");
        }

        var position = new Vector2(saved.State.Position.X, saved.State.Position.Y);
        float drag = position.X > 0 ? -MeasuredFraming.Probe : MeasuredFraming.Probe;
        await Svc.Framework.RunOnFrameworkThread(() =>
        {
            ct.ThrowIfCancellationRequested();
            CheckView();
            saved.FramingChanged = true;
            saved.PendingDrag = drag;
            ApplyFraming(new PreviewView(0, drag, 0, false, null));
        });
        // Finish the measurement even if the request times out so cleanup has a restore point.
        await Svc.Framework.DelayTicks(2);
        var rate = await Svc.Framework.RunOnFrameworkThread(() =>
        {
            CheckView();
            var value = (FramingState().Position.X - position.X) / drag;
            if (!(value > 0 && float.IsFinite(value)))
                throw new ToolRefusal("Cannot determine the starting zoom. Camera adjustment cancelled.");
            saved.PendingDrag = 0;
            ApplyFraming(new PreviewView(0, MeasuredFraming.Probe, 0, true, null));
            return value;
        });
        await Svc.Framework.DelayTicks(2);
        var normal = await Svc.Framework.RunOnFrameworkThread(() =>
        {
            CheckView();
            var value = FramingState().Position.X / MeasuredFraming.Probe;
            ApplyFraming(new PreviewView(MeasuredFraming.ReferenceZoom, MeasuredFraming.Probe, 0, true, null));
            return value;
        });
        await Svc.Framework.DelayTicks(2);
        await Svc.Framework.RunOnFrameworkThread(() =>
        {
            CheckView();
            var closer = FramingState().Position.X / MeasuredFraming.Probe;
            saved.OriginalFraming = MeasuredFraming.Recover(position, rate, normal, closer);
        });
    }

    private void Frame(SavedView saved, PreviewView? framing, CancellationToken ct)
    {
        if (!ReferenceEquals(saved, batch) || !SameView(saved)) throw new ToolRefusal("Try On changed.");
        saved.ShotRotation = null;
        Adjust(new PreviewView(0, 0, 0, false, 2), new Move(null, null, true), ct);
        if (framing is { } view)
        {
            saved.FramingChanged = true;
            ApplyFraming(view);
        }
        else if (saved.FramingChanged)
        {
            RestoreFraming(saved);
            saved.FramingChanged = false;
        }
    }

    private unsafe bool ValidFrame(SavedView saved, float yaw, CancellationToken ct) =>
        !ct.IsCancellationRequested && ReferenceEquals(saved, batch) && SameView(saved)
        && GameReads.DisplayBlockedReason() == null && Window()->Scale == 2f
        && MathF.Abs(MathF.IEEERemainder(FittingRoomEffects.Current()->Rotation - yaw, MathF.Tau)) < 0.005f;

    private static unsafe bool IsRestored(SavedView saved) =>
        SameView(saved) && saved.State.Matches(FramingState()) && Bounds(Window()) == saved.Bounds && Window()->Scale == saved.Scale &&
        MathF.Abs(Quaternion.Dot(saved.Original, FittingRoomEffects.Current()->DrawObject->Rotation)) > 0.99999f &&
        MathF.Abs(MathF.IEEERemainder(FittingRoomEffects.Current()->Rotation - saved.Yaw, MathF.Tau)) < 0.005f;

    public void RestoreBatch()
    {
        if (batch is { } saved) RestoreBatch(saved);
    }

    private unsafe bool RestoreBatch(SavedView saved)
    {
        if (!ReferenceEquals(batch, saved)) return false;
        batch = null;
        if (!SameView(saved)) return false;
        var window = Window();
        if (window->Scale != saved.Scale) window->SetScale(saved.Scale, false);
        window->SetPosition((short)saved.Bounds.X, (short)saved.Bounds.Y);
        placement.Remember(Bounds(window), saved.Anchor);
        if (saved.FramingChanged) RestoreFraming(saved);
        Face(saved.Yaw);
        SetOrientation(saved, saved.Original);
        return true;
    }
}
