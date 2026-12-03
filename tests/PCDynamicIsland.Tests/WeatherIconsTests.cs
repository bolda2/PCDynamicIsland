using PCDynamicIsland.Core;
using PCDynamicIsland.Views;
using Xunit;

namespace PCDynamicIsland.Tests;

/// <summary>Windows-only (WPF drawing types): not part of tools/logic-check, runs with `dotnet test` on Windows.</summary>
public class WeatherIconsTests
{
    [Fact]
    public void EveryKeyTheCodeMapperCanReturnHasAnIcon()
    {
        for (int code = 0; code <= 99; code++)
            foreach (bool day in new[] { true, false })
                Assert.NotNull(WeatherIcons.Get(WeatherCodes.IconKey(code, day)));
    }

    [Fact]
    public void IconsAreFrozenCachedAndUnknownKeysAreRejected()
    {
        var a = WeatherIcons.Get("wx:rain"); var b = WeatherIcons.Get("wx:rain");
        Assert.Same(a, b);
        Assert.True(a!.IsFrozen);
        Assert.Null(WeatherIcons.Get("wx:nope"));
        Assert.Null(WeatherIcons.Get(""));
    }
}
