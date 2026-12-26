using System.Buffers.Binary;
using GlamourLens.Core.Game;
using GlamourLens.Core.Imaging;

namespace GlamourLens.Tests;

public sealed class MapMathTests
{
    [Fact]
    public void World_origin_on_a_100_map_is_the_centre() =>
        Assert.Equal(21.5, MapMath.ToMap(0, 0, 100), 3);

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-120, 200)]
    [InlineData(380, 95)]
    public void Round_trips(short offset, ushort size)
    {
        foreach (var world in new[] { -500.0, -12.3, 0, 77.7, 640 })
            Assert.Equal(world, MapMath.ToWorld(MapMath.ToMap(world, offset, size), offset, size), 6);
    }

    [Fact]
    public void Pixel_centre_is_world_minus_offset() =>
        Assert.Equal(120, MapMath.PixelToWorld(1024, -120, 200), 6);

    [Fact]
    public void Pixel_and_map_agree()
    {
        // A marker at texture pixel p shows at the same map coordinate as its world position.
        const short offset = -48; const ushort size = 200;
        var world = MapMath.PixelToWorld(1536, offset, size);
        Assert.Equal(1 + 41.0 / 2 * 1536 / 2048, MapMath.ToMap(world, offset, size), 6);
    }
}

public sealed class NameMatchTests
{
    private static Candidate<uint> C(string n, uint id) => new(n, id, "");

    [Fact]
    public void Unique_exact_match_wins_over_partials()
    {
        var r = NameMatch.Resolve("Ironworks Coat", [C("Ironworks Coat", 1), C("Ironworks Coat of Fending", 2)], v => v);
        Assert.Equal(1u, r.Match!.Value);
    }

    [Fact]
    public void Several_exact_matches_return_candidates()
    {
        var r = NameMatch.Resolve("Mutamix", [C("Mutamix", 1), C("mutamix", 2)], v => v);
        Assert.False(r.IsUnique);
        Assert.Equal(2, r.Candidates.Count);
    }

    [Fact]
    public void Same_thing_in_two_languages_is_unique()
    {
        var r = NameMatch.Resolve("coat", [C("Augmented Credendum Coat", 7), C("Augmented Credendum Coat", 7)], v => v);
        Assert.Equal(7u, r.Match!.Value);
    }

    [Fact]
    public void Several_partials_return_candidates_and_no_match()
    {
        var r = NameMatch.Resolve("coat", [C("A Coat", 1), C("B Coat", 2)], v => v);
        Assert.Null(r.Match);
        Assert.Equal(2, r.Candidates.Count);
    }

    [Fact]
    public void Whitespace_case_and_apostrophes_are_normalised() =>
        Assert.Equal(3u, NameMatch.Resolve("  miqo\u2019te   HAT ", [C("Miqo'te Hat", 3)], v => v).Match!.Value);

    [Fact]
    public void Nothing_found_is_empty()
    {
        var r = NameMatch.Resolve("zzz", [C("A", 1)], v => v);
        Assert.Null(r.Match);
        Assert.Empty(r.Candidates);
    }
}

public sealed class AppearanceTests
{
    [Fact]
    public void Female_only_item_is_not_previewable_on_a_male()
    {
        var l = new RaceLock(Enum.GetValues<Race>().ToHashSet(), Male: false, Female: true);
        Assert.False(l.Allows(Race.Viera, Gender.Male));
        Assert.True(l.Allows(Race.Viera, Gender.Female));
        Assert.Equal("female only", l.Describe());
    }

    [Fact]
    public void Race_locked_item()
    {
        var l = new RaceLock(new HashSet<Race> { Race.Miqote }, true, true);
        Assert.False(l.Allows(Race.AuRa, Gender.Female));
        Assert.Equal("Miqote", l.Describe());
    }

    [Theory]
    [InlineData(1_040_000u, 40_000u)]
    [InlineData(540_000u, 40_000u)]
    [InlineData(40_000u, 40_000u)]
    public void Item_id_offsets_are_stripped(uint raw, uint expected) => Assert.Equal(expected, ItemIds.Base(raw));
}

public sealed class SnapshotPolicyTests
{
    private static readonly ScreenWindow TryOn = new("Tryon", new Rect(100, 100, 400, 500), Layer: 5, Order: 3);

    [Fact]
    public void Chat_under_try_on_is_refused_because_it_can_show_through() =>
        Assert.Equal(["ChatLog"], SnapshotPolicy.Overlapping(TryOn, [new("ChatLog", new Rect(0, 400, 600, 300), 3, 0)]));

    [Theory]
    [InlineData("_TargetInfoBuffDebuff")]
    [InlineData("_TargetInfoCastBar")]
    [InlineData("_StatusCustom0")]
    [InlineData("_ToDoList")]
    [InlineData("_ScenarioTree")]
    [InlineData("_StatusCustom2")]
    [InlineData("_LimitBreak")]
    [InlineData("_ContentGauge")]
    [InlineData("_ActionContents")]
    [InlineData("_ActionBar09")]
    [InlineData("_ActionDoubleCrossL")]
    [InlineData("JobHudRPM1")]
    public void Allowed_hud_can_overlap_but_does_not_hide_other_blockers(string name) =>
        Assert.Equal(["_PartyList", "ChatLogPanel_1", "Inventory"], SnapshotPolicy.Overlapping(TryOn,
        [
            new(name, TryOn.Bounds, 9, 0),
            new("_PartyList", TryOn.Bounds, 1, 0),
            new("ChatLogPanel_1", TryOn.Bounds, 1, 0),
            new("Inventory", TryOn.Bounds, 5, 4),
        ]));

    [Theory]
    [InlineData("_StatusCustom0Extra")]
    [InlineData("_ActionBarSettings")]
    [InlineData("JobHudUnknown")]
    [InlineData("_Notification")]
    [InlineData("_ScenarioTreeDetail")]
    public void Unknown_foreground_hud_still_blocks(string name) =>
        Assert.Equal([name], SnapshotPolicy.Overlapping(TryOn, [new(name, TryOn.Bounds, 9, 0)]));

    [Theory]
    [InlineData("_TargetInfo")]
    [InlineData("_TargetInfoCastBarExtra")]
    [InlineData("_TargetInfoBuffDebuffExtra")]
    [InlineData("_TargetInfoMainTarget")]
    [InlineData("_FocusTargetInfo")]
    [InlineData("_EnemyList")]
    [InlineData("_Money")]
    [InlineData("_NaviMap")]
    [InlineData("FriendList")]
    [InlineData("LetterViewer")]
    [InlineData("InventoryLarge")]
    [InlineData("RetainerList")]
    [InlineData("ItemSearchResult")]
    public void Sensitive_windows_block_only_where_they_overlap_even_behind_try_on(string name)
    {
        Assert.Equal([name], SnapshotPolicy.Overlapping(TryOn, [new(name, TryOn.Bounds, 1, 0)]));
        Assert.Empty(SnapshotPolicy.Overlapping(TryOn, [new(name, new Rect(900, 0, 100, 100), 1, 0)]));
    }

    [Fact]
    public void Ordinary_window_below_is_fine() =>
        Assert.Empty(SnapshotPolicy.Overlapping(TryOn, [new("NamePlate", new Rect(0, 0, 3840, 2160), 0, 0)]));

    [Fact]
    public void Window_above_is_refused() =>
        Assert.Equal(["Inventory"], SnapshotPolicy.Overlapping(TryOn, [new("Inventory", new Rect(450, 150, 300, 300), 5, 4)]));

    [Fact]
    public void Window_above_but_elsewhere_is_fine() =>
        Assert.Empty(SnapshotPolicy.Overlapping(TryOn, [new("Inventory", new Rect(900, 150, 300, 300), 9, 0)]));
}

public sealed class PngTests
{
    [Fact]
    public void Writes_a_valid_png_structure()
    {
        var rgba = new byte[2 * 3 * 4];
        var png = Png.EncodeRgba(rgba, 2, 3);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        // IEND's CRC is a fixed, well-known value: proves the CRC implementation.
        Assert.Equal(0xAE426082u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(png.Length - 4)));
    }

    [Fact]
    public void Bgra_rows_are_swizzled_and_made_opaque()
    {
        byte[] src = [10, 20, 30, 0];
        var dst = new byte[4];
        Pixels.RowToRgba(BackBufferFormat.B8G8R8A8Unorm, src, dst, 1);
        Assert.Equal(new byte[] { 30, 20, 10, 255 }, dst);
    }
}
