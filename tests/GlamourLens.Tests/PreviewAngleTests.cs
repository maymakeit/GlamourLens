using System.Text.Json.Nodes;
using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class PreviewAngleTests
{
    private static PreviewAngle[] Parse(string json) => PreviewAngle.Parse(JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void Omission_keeps_legacy_labels_and_angles() =>
        Assert.Equal([new PreviewAngle("Front", 0), new("Side", MathF.PI / 2), new("Back", MathF.PI)], Parse("{}"));

    [Fact]
    public void Ordered_custom_views_preserve_sign_fraction_and_repeats()
    {
        var views = Parse("""{"angles":[90,-90,315,22.5,90]}""");
        Assert.Equal(["90°", "-90°", "315°", "22.5°", "90°"], views.Select(v => v.Label));
        Assert.Equal(MathF.PI / 2, views[0].Yaw);
        Assert.Equal(-MathF.PI / 2, views[1].Yaw);
        Assert.Equal(MathF.PI / 8, views[3].Yaw);
    }

    [Fact]
    public void Mixed_shots_keep_independent_framing_and_order()
    {
        var views = Parse("""{"angles":[{"angle":0,"zoom":-7,"panX":20,"panY":-91},0,{"angle":0},{"angle":90,"panY":80}]}""");
        Assert.Equal(new PreviewView(-7, 20, -91, true, null), views[0].Framing);
        Assert.Null(views[1].Framing);
        Assert.Equal(new PreviewView(0, 0, 0, true, null), views[2].Framing);
        Assert.Equal(new PreviewView(0, 0, 80, true, null), views[3].Framing);
        Assert.Equal(MathF.PI / 2, views[3].Yaw);
    }

    [Fact]
    public void Tilt_is_signed_and_does_not_carry_to_the_next_shot()
    {
        var views = Parse("""{"angles":[{"angle":90,"tilt":30,"zoom":-3},{"angle":0,"tilt":-12.5},0,{"angle":30}]}""");
        Assert.Equal(MathF.PI / 6, views[0].Tilt, 6);
        Assert.Equal(-12.5f * MathF.PI / 180, views[1].Tilt, 6);
        Assert.Contains("tilt -12.5°", views[1].Label);
        Assert.Equal(0, views[2].Tilt);
        Assert.Equal(0, views[3].Tilt);
    }

    [Theory]
    [InlineData("""[{"angle":0,"tilt":null}]""")]
    [InlineData("""[{"angle":0,"tilt":"5"}]""")]
    [InlineData("""[{"angle":0,"tilt":-31}]""")]
    [InlineData("""[{"angle":0,"tilt":30.1}]""")]
    [InlineData("""[{"zoom":-2}]""")]
    [InlineData("""[{"angle":90,"zoom":-21}]""")]
    [InlineData("""[{"angle":0,"panX":null}]""")]
    [InlineData("""[{"angle":0,"panY":501}]""")]
    [InlineData("""[{"angle":0,"windowPercent":60}]""")]
    [InlineData("null")]
    [InlineData("90")]
    [InlineData("[]")]
    [InlineData("[0,null]")]
    [InlineData("[0,\"90\"]")]
    [InlineData("[-361]")]
    [InlineData("[361]")]
    [InlineData("[1,2,3,4,5,6,7,8,9,10,11,12,13]")]
    public void Rejects_bad_requests_before_capture(string angles) =>
        Assert.Throws<ArgumentException>(() => Parse("{\"angles\":" + angles + "}"));
}
