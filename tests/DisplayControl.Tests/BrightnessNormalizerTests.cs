using DisplayControl.Services;

namespace DisplayControl.Tests;

public class BrightnessNormalizerTests
{
    [Theory]
    [InlineData(40u, 100u, 40)]
    [InlineData(128u, 255u, 50)]
    [InlineData(50u, 0u, 0)]
    [InlineData(150u, 100u, 100)]
    public void ToPercent_HandlesScalingZeroMaxAndClamping(uint raw, uint max, int expected)
        => Assert.Equal(expected, BrightnessNormalizer.ToPercent(raw, max));

    [Theory]
    [InlineData(40, 100u, 40u)]
    [InlineData(50, 200u, 100u)]
    [InlineData(-5, 100u, 0u)]
    [InlineData(120, 100u, 100u)]
    [InlineData(60, 0u, 0u)]
    public void ToRaw_ClampsAndScalesWithRounding(int percent, uint max, uint expected)
        => Assert.Equal(expected, BrightnessNormalizer.ToRaw(percent, max));
}
