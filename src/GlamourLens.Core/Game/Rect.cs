namespace GlamourLens.Core.Game;

/// <summary>A screen rectangle in back-buffer pixels.</summary>
public readonly record struct Rect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Intersects(Rect o) => !IsEmpty && !o.IsEmpty && X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;

    public Rect ClampTo(int width, int height)
    {
        var x = Math.Clamp(X, 0, width);
        var y = Math.Clamp(Y, 0, height);
        return new Rect(x, y, Math.Clamp(Right, 0, width) - x, Math.Clamp(Bottom, 0, height) - y);
    }
}

/// <summary>A visible game window, for deciding whether a Snapshot would capture something else.</summary>
public sealed record ScreenWindow(string Name, Rect Bounds, int Layer, int Order);

public static class SnapshotPolicy
{
    /// <summary>
    /// Windows whose content may show through even when drawn underneath Try On (window
    /// transparency is a user setting), so they are refused whatever their depth.
    /// </summary>
    public static bool IsAlwaysSensitive(string name) =>
        name.StartsWith("ChatLog", StringComparison.Ordinal) ||
        (name.StartsWith("_TargetInfo", StringComparison.Ordinal) && !AllowedHud.Contains(name)) ||
        name.StartsWith("Inventory", StringComparison.Ordinal) ||
        name.StartsWith("Retainer", StringComparison.Ordinal) ||
        name.StartsWith("ItemSearch", StringComparison.Ordinal) ||
        name is "ChatBubble" or "_PartyList" or "_AllianceList1" or "_AllianceList2" or
            "SocialList" or "FriendList" or "BlackList" or "FreeCompany" or "LinkShell" or
            "CrossWorldLinkshell" or "LookingForGroup" or "LetterList" or "LetterViewer" or
            "_FocusTargetInfo" or "_EnemyList" or "_NaviMap" or "AreaMap" or "_AreaText" or
            "Character" or "_Money" or "InputString" or "SelectString" or "Talk";

    // These HUD elements may appear in the crop. Match exact addon names only.
    private static readonly HashSet<string> AllowedHud = new(StringComparer.Ordinal)
    {
        "_ToDoList", "_ScenarioTree",
        "_TargetInfoBuffDebuff", "_TargetInfoCastBar",
        "_Status", "_StatusCustom0", "_StatusCustom1", "_StatusCustom2", "_StatusCustom3",
        "_LimitBreak", "_ContentGauge", "_ParameterWidget", "_CastBar", "_Exp",
        "_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04",
        "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09",
        "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR", "_ActionBarEx", "_ActionContents",
        "JobHudACN0", "JobHudAST0", "JobHudBLM0", "JobHudBLM1", "JobHudBRD0",
        "JobHudDNC0", "JobHudDNC1", "JobHudDRG0", "JobHudDRK0", "JobHudDRK1",
        "JobHudGFF0", "JobHudGFF1", "JobHudGNB0", "JobHudMCH0", "JobHudMNK0",
        "JobHudMNK1", "JobHudNIN0", "JobHudNIN1", "JobHudPLD0", "JobHudRDB0",
        "JobHudRDB1", "JobHudRDM0", "JobHudRPM0", "JobHudRPM1", "JobHudRRP0",
        "JobHudRRP1", "JobHudSAM0", "JobHudSAM1", "JobHudSCH0", "JobHudSMN0",
        "JobHudSMN1", "JobHudWAR0", "JobHudWHM0", "JobHudXBM0",
    };

    /// <summary>Names of windows that would appear in a crop of <paramref name="target"/>.</summary>
    public static IReadOnlyList<string> Overlapping(ScreenWindow target, IEnumerable<ScreenWindow> others) =>
        others.Where(o => o.Name != target.Name && o.Bounds.Intersects(target.Bounds) && Blocks(target, o))
              .Select(o => o.Name).Distinct().ToList();

    internal static bool Blocks(ScreenWindow target, ScreenWindow other)
    {
        if (IsAlwaysSensitive(other.Name)) return true;
        if (AllowedHud.Contains(other.Name)) return false;
        return other.Layer > target.Layer || (other.Layer == target.Layer && other.Order > target.Order);
    }
}
