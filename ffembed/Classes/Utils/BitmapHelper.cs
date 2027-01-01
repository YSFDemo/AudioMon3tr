using System.Collections.Generic;
using System.Windows.Media;

namespace FluentFlyout.Classes.Utils;

/// <summary>
/// Minimal stand-in for FluentFlyout's <c>BitmapHelper</c>.
///
/// The original helper extracted dominant colors from album art via
/// <c>Windows.Storage.Streams</c> + Wpf.Ui <c>ApplicationThemeManager</c>, which is out of
/// scope for the widget extraction. The widget and visualizer only read
/// <see cref="SavedDominantColors"/> (the placeholder note / bar color); the embedder can push
/// colors into this list manually (oldest first, newest last - the last entry wins).
/// </summary>
public static class BitmapHelper
{
    /// <summary>
    /// Colors extracted from album art, most recently added last. Consumed by the widget
    /// placeholder icon and the visualizer bars.
    /// </summary>
    public static List<SolidColorBrush> SavedDominantColors { get; } = new();

    /// <summary>Append a dominant color (keeps at most 8 entries, newest last).</summary>
    public static void AddDominantColor(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        SavedDominantColors.Add(brush);
        while (SavedDominantColors.Count > 8)
            SavedDominantColors.RemoveAt(0);
    }

    /// <summary>Clear the stored dominant colors.</summary>
    public static void ClearDominantColors() => SavedDominantColors.Clear();

    /// <summary>Most recent dominant color, or null.</summary>
    public static SolidColorBrush LatestDominantColor =>
        SavedDominantColors.Count == 0 ? null : SavedDominantColors[^1];
}
