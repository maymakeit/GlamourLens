using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class FittingRoomTests
{
    [Theory]
    [InlineData(442, 10, 10, 20, true)]
    [InlineData(0, 10, 10, 20, false)]
    [InlineData(443, 10, 10, 20, false)]
    [InlineData(442, 10, 10, 10, false)]
    [InlineData(442, 10, 11, 20, false)]
    [InlineData(442, 0, 0, 20, false)]
    [InlineData(442, 10, 10, 0, false)]
    public void Only_the_separate_fitting_room_actor_passes(int slot, int table, int view, int player, bool expected)
        => Assert.Equal(expected, FittingRoom.Matches(slot, table, view, player));

    [Theory]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    [InlineData(-1.01, false)]
    [InlineData(1.01, false)]
    [InlineData(0.12, true)]
    public void Heel_height_is_finite_and_bounded(double height, bool expected)
        => Assert.Equal(expected, FittingRoom.ValidHeight(height));

    [Fact]
    public void Root_scale_is_absolute_and_independent_of_head_scale()
    {
        var scale = FittingRoom.RootScale("""{"Bones":{"n_root":{"Scaling":{"X":0.9975,"Y":1.13516,"Z":0.9975}},"j_kao":{"Scaling":{"X":0.8}}}}""");
        Assert.Equal(new System.Numerics.Vector3(0.9975f, 1.13516f, 0.9975f), scale);
        Assert.Null(FittingRoom.RootScale("""{"Bones":{"j_kao":{}}}"""));
        Assert.Throws<ArgumentException>(() => FittingRoom.RootScale("""{"Bones":{"n_root":{"Scaling":{"X":0}}}}"""));
    }

    [Fact]
    public void Rotation_is_signed_and_bounded()
    {
        Assert.Equal(MathF.PI, FittingRoom.RotationRadians(180));
        Assert.Equal(-MathF.PI / 2, FittingRoom.RotationRadians(-90));
        Assert.Throws<ArgumentException>(() => FittingRoom.RotationRadians(361));
        Assert.Throws<ArgumentException>(() => FittingRoom.RotationRadians(double.NaN));
    }
}
