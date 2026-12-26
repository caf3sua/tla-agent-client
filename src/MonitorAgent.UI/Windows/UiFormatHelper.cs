using System.Windows;
using System.Windows.Media;

namespace MonitorAgent.UI.Windows;

internal static class UiFormatHelper
{
    public static readonly FontFamily MainFont = new("Segoe UI");

    public static SolidColorBrush BrushFromHex(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    public static string FormatDurationVi(int totalSeconds)
    {
        int safe = Math.Max(0, totalSeconds);
        int hours = safe / 3600;
        int mins = (safe % 3600) / 60;
        if (hours > 0)
            return $"{hours} giờ {mins:D2} phút";
        return $"{mins} phút";
    }

    public static string FormatMinutesVi(int totalMinutes)
    {
        int safe = Math.Max(0, totalMinutes);
        int hours = safe / 60;
        int mins = safe % 60;
        if (hours > 0 && mins > 0)
            return $"{hours} giờ {mins} phút";
        if (hours > 0)
            return $"{hours} giờ";
        return $"{mins} phút";
    }

    public static string FormatCountdown(int remainingSeconds)
    {
        int safe = Math.Max(0, remainingSeconds);
        int mins = safe / 60;
        int secs = safe % 60;
        return $"{mins:D2}:{secs:D2}";
    }
}
