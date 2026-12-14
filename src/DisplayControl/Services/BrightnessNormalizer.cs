namespace DisplayControl.Services;

public static class BrightnessNormalizer
{
    public static int ClampPercent(int percent) => Math.Clamp(percent, 0, 100);

    public static int ToPercent(uint rawValue, uint maxValue)
    {
        if (maxValue == 0)
        {
            return 0;
        }

        var clampedRaw = Math.Min(rawValue, maxValue);
        var pct = (int)Math.Round(clampedRaw * 100.0 / maxValue, MidpointRounding.AwayFromZero);
        return ClampPercent(pct);
    }

    public static uint ToRaw(int percent, uint maxValue)
    {
        if (maxValue == 0)
        {
            return 0;
        }

        var clampedPct = ClampPercent(percent);
        var scaled = (long)Math.Round(clampedPct / 100.0 * maxValue, MidpointRounding.AwayFromZero);
        return (uint)Math.Clamp(scaled, 0L, maxValue);
    }
}
