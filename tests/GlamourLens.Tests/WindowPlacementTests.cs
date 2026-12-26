using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class WindowPlacementTests
{
    private static readonly ScreenWindow Target = new("Tryon", new Rect(10, 10, 40, 40), 5, 1);

    [Fact]
    public void Clamped_resize_remembers_the_corner_but_respects_manual_moves()
    {
        var placement = new WindowPlacement();
        var original = new Rect(2016, 768, 544, 672);
        var resized = WindowPlacement.Fit(original with { Width = 680, Height = 840 }, 2560, 1440);
        Assert.Equal(new Rect(1880, 600, 680, 840), resized);
        placement.Remember(resized, placement.Anchor(original));
        Assert.Equal((2016, 768), placement.Anchor(resized));
        Assert.Equal((200, 600), placement.Anchor(resized with { X = 200 }));
    }

    [Fact]
    public void Finds_nearest_clear_corner_even_for_sensitive_windows_below_preview()
    {
        ScreenWindow[] obstacles = [new("ChatLog", new Rect(0, 0, 25, 100), 1, 0),
            new("_Notification", new Rect(0, 0, 100, 30), 6, 0)];
        Assert.Equal(new Rect(25, 30, 40, 40), WindowPlacement.FindClear(Target, obstacles, 100, 100));
    }

    [Fact]
    public void Avoids_allowed_foreground_when_possible()
    {
        var hud = new ScreenWindow("_CastBar", new Rect(0, 0, 25, 100), 6, 0);
        Assert.Equal(25, WindowPlacement.FindClear(Target, [hud], 100, 100)?.X);
        Assert.Equal(Target.Bounds, WindowPlacement.FindClear(Target, [hud], 50, 50));
    }

    [Fact]
    public void No_space_does_not_bypass_the_snapshot_policy()
    {
        Assert.Null(WindowPlacement.FindClear(Target, [new("_PartyList", new Rect(0, 0, 100, 100), 1, 1)], 100, 100));
        Assert.Throws<ArgumentException>(() => WindowPlacement.Fit(Target.Bounds, 39, 100));
    }
}
