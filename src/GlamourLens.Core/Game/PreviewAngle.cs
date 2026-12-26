using System.Text.Json.Nodes;

namespace GlamourLens.Core.Game;

public readonly record struct PreviewAngle(string Label, float Yaw, PreviewView? Framing = null, float Tilt = 0)
{
    // Each PNG is kept in memory until the entire MCP response is serialized.
    public const int MaxCount = 12;

    public static PreviewAngle[] Parse(JsonObject args)
    {
        if (!args.TryGetPropertyValue("angles", out var input))
            return [new("Front", 0), new("Side", MathF.PI / 2), new("Back", MathF.PI)];

        if (input is not JsonArray angles || angles.Count is < 1 or > MaxCount)
            throw new ArgumentException($"Specify 1 to {MaxCount} angles.");
        var result = new PreviewAngle[angles.Count];
        for (var i = 0; i < angles.Count; i++)
        {
            var shot = angles[i] as JsonObject;
            if (shot != null && shot.Any(p => p.Key is not ("angle" or "zoom" or "panX" or "panY" or "tilt")))
                throw new ArgumentException($"Unknown property in angles[{i}]. Use angle, zoom, panX, panY or tilt.");
            var angle = shot == null ? angles[i] : shot["angle"];
            if (angle is not JsonValue value || !value.TryGetValue<double>(out var degrees) ||
                !(degrees is >= -360 and <= 360))
                throw new ArgumentException($"angles[{i}] needs a numeric angle from -360 to 360 degrees.");
            double Number(string key)
            {
                if (shot == null || !shot.TryGetPropertyValue(key, out var node)) return 0;
                if (node is JsonValue v && v.TryGetValue<double>(out var n)) return n;
                throw new ArgumentException($"angles[{i}].{key} must be a number.");
            }
            var label = FormattableString.Invariant($"{degrees}°");
            PreviewView? framing = null;
            var tilt = Number("tilt");
            if (!(tilt is >= -30 and <= 30))
                throw new ArgumentException($"angles[{i}].tilt must be between -30 and 30 degrees.");
            if (shot != null)
            {
                var view = PreviewView.Create(Number("zoom"), Number("panX"), Number("panY"), true, null);
                framing = view;
                label += FormattableString.Invariant($" (zoom {view.Zoom}, pan {view.PanX}, {view.PanY})");
            }
            if (tilt != 0) label += FormattableString.Invariant($" tilt {tilt}°");
            result[i] = new(label, FittingRoom.RotationRadians(degrees), framing, FittingRoom.RotationRadians(tilt));
        }
        return result;
    }
}
