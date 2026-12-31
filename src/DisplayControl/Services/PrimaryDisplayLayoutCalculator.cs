namespace DisplayControl.Services;

public sealed record DesktopDisplaySource(
    string GdiDeviceName,
    int PositionX,
    int PositionY,
    bool IsPrimary);

public sealed record TranslatedDisplayPosition(
    string GdiDeviceName,
    int NewPositionX,
    int NewPositionY,
    bool SetAsPrimary);

public sealed record ActiveScreenTarget(
    string GdiDeviceName,
    string FriendlyName,
    bool IsInternal,
    bool IsPrimary);

public static class PrimaryDisplayLayoutCalculator
{
    private const uint DisplayDeviceAttachedToDesktop = 0x00000001;
    private const uint DisplayDeviceMirroringDriver = 0x00000008;

    public static bool IsEligibleDesktopDisplayFlags(uint stateFlags)
        => (stateFlags & DisplayDeviceAttachedToDesktop) != 0
           && (stateFlags & DisplayDeviceMirroringDriver) == 0;

    public static IReadOnlyList<TranslatedDisplayPosition> ComputeTranslation(
        IReadOnlyList<DesktopDisplaySource> sources,
        string targetGdiDeviceName)
    {
        if (sources is null || sources.Count < 2 || string.IsNullOrWhiteSpace(targetGdiDeviceName))
        {
            return [];
        }

        var target = sources.FirstOrDefault(s =>
            string.Equals(s.GdiDeviceName, targetGdiDeviceName, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return [];
        }

        if (target.IsPrimary && target.PositionX == 0 && target.PositionY == 0)
        {
            return [];
        }

        int dx = target.PositionX;
        int dy = target.PositionY;

        return sources
            .Select(s => new TranslatedDisplayPosition(
                s.GdiDeviceName,
                s.PositionX - dx,
                s.PositionY - dy,
                SetAsPrimary: string.Equals(s.GdiDeviceName, target.GdiDeviceName, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.SetAsPrimary)
            .ToArray();
    }

    public static bool TryApplyTransaction(
        IReadOnlyList<DesktopDisplaySource> sources,
        string targetGdiDeviceName,
        Func<TranslatedDisplayPosition, bool> stage,
        Func<bool> commit)
    {
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(commit);

        var translated = ComputeTranslation(sources, targetGdiDeviceName);
        if (translated.Count == 0)
        {
            return false;
        }

        foreach (var item in translated)
        {
            if (!stage(item))
            {
                RestoreOriginalStaging(sources, stage);
                return false;
            }
        }

        if (!commit())
        {
            RestoreOriginalStaging(sources, stage);
            return false;
        }

        return true;
    }

    private static void RestoreOriginalStaging(
        IReadOnlyList<DesktopDisplaySource> sources,
        Func<TranslatedDisplayPosition, bool> stage)
    {
        foreach (var orig in sources.OrderByDescending(s => s.IsPrimary))
        {
            stage(new TranslatedDisplayPosition(orig.GdiDeviceName, orig.PositionX, orig.PositionY, orig.IsPrimary));
        }
    }
}
