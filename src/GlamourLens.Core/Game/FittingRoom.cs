namespace GlamourLens.Core.Game;

public static class FittingRoom
{
    // ScreenActor.FittingRoom in the inspected Penumbra.GameData builds.
    public const ushort PreviewIndex = 442;

    public static bool Matches(int slot, nint table, nint view, nint player) =>
        slot == PreviewIndex && table != 0 && table == view && player != 0 && player != table;

    public static System.Numerics.Vector3? RootScale(string profile)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(profile);
        if (!doc.RootElement.TryGetProperty("Bones", out var bones) ||
            !bones.TryGetProperty("n_root", out var root) ||
            !root.TryGetProperty("Scaling", out var scale)) return null;
        static float Axis(System.Text.Json.JsonElement scale, string name)
        {
            if (scale.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Number &&
                value.TryGetSingle(out var number) && number is > 0 and <= 512) return number;
            throw new ArgumentException("Invalid Customize+ root scale.");
        }
        return new(Axis(scale, "X"), Axis(scale, "Y"), Axis(scale, "Z"));
    }

    public static float RotationRadians(double degrees) => degrees is >= -360 and <= 360
        ? (float)(degrees * Math.PI / 180)
        : throw new ArgumentException("Rotation must be between -360 and 360 degrees.");

    public static bool ValidHeight(double height) => height is >= -1 and <= 1;
}
