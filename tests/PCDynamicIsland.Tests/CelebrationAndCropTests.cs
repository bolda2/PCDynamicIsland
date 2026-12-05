using System.Linq;
using PCDynamicIsland.Core;
using Xunit;

namespace PCDynamicIsland.Tests;

public class CelebrationTests
{
    [Fact]
    public void EveryMajorLeagueHasItsOwnCelebration()
    {
        string[] majors = { "eng.1", "esp.1", "ita.1", "ger.1", "fra.1" };
        var kinds = majors.Select(Celebrations.For).ToList();
        Assert.Equal(majors.Length, kinds.Distinct().Count());
        Assert.DoesNotContain(Celebration.Confetti, kinds);
        Assert.Equal(Celebration.Starball, Celebrations.For("uefa.champions"));
        Assert.Equal(Celebration.Fireworks, Celebrations.For("fifa.world"));
        Assert.Equal(Celebration.Confetti, Celebrations.For("unknown.league"));
    }

    [Fact]
    public void GoalWordFollowsTheCompetitionLanguage()
    {
        Assert.Equal("GOAL!", Celebrations.Word("eng.1"));
        Assert.Equal("TOR!", Celebrations.Word("ger.1"));
        Assert.Equal("BUT!", Celebrations.Word("fra.1"));
        Assert.True(Celebrations.IsArabic(Celebrations.Word("caf.champions")));
        Assert.False(Celebrations.IsArabic(Celebrations.Word("esp.1")));
    }
}

public class ImageCropTests
{
    [Fact]
    public void FaceSquareCentresTheFaceAndStaysInside()
    {
        // a 400x600 portrait with the face near the top
        var (x, y, s) = ImageCrop.FaceSquare(400, 600, (170, 90, 60, 70));
        Assert.InRange(s, 150, 400);
        Assert.True(x >= 0 && y >= 0 && x + s <= 400 && y + s <= 600);
        double fx = 170 + 30, fy = 90 + 35;
        Assert.InRange(fx, x + s * 0.35, x + s * 0.65);
        Assert.InRange(fy, y + s * 0.2, y + s * 0.6);
    }

    [Fact]
    public void FaceAtTheEdgeIsClampedIntoTheImage()
    {
        var (x, y, s) = ImageCrop.FaceSquare(300, 300, (270, 0, 30, 30));
        Assert.True(x >= 0 && y >= 0 && x + s <= 300 && y + s <= 300);
    }

    [Fact]
    public void WithoutAFaceAPortraitIsCutFromTheTop()
    {
        var (x, y, s) = ImageCrop.FaceSquare(400, 800, null);
        Assert.Equal(400, s);
        Assert.Equal(0, x);
        Assert.InRange(y, 0, 40);
        var land = ImageCrop.FaceSquare(800, 400, null);
        Assert.Equal((200, 0, 400), land);
    }

    [Fact]
    public void OpaqueBoundsFindsTheCrest()
    {
        int w = 10, h = 8, stride = w * 4;
        var px = new byte[stride * h];
        for (int yy = 2; yy <= 5; yy++) for (int xx = 3; xx <= 7; xx++) px[yy * stride + xx * 4 + 3] = 255;
        Assert.Equal((3, 2, 5, 4), ImageCrop.OpaqueBounds(px, w, h, stride));
        Assert.Null(ImageCrop.OpaqueBounds(new byte[stride * h], w, h, stride));
    }

    [Fact]
    public void DarkShareTellsNavyFromWhite()
    {
        int w = 4, h = 1, stride = 16;
        var navy = new byte[] { 80, 20, 10, 255, 80, 20, 10, 255, 80, 20, 10, 255, 80, 20, 10, 255 };
        var white = Enumerable.Repeat((byte)255, 16).ToArray();
        Assert.True(ImageCrop.DarkShare(navy, w, h, stride) > 0.9);
        Assert.True(ImageCrop.DarkShare(white, w, h, stride) < 0.1);
    }
}
