using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace FluentFlyout.Classes.Settings;

/// <summary>
/// Host-injected settings consumed by <see cref="FluentFlyout.Controls.TaskbarWidgetControl"/>
/// and the audio visualizer.
///
/// This is a hand-written replacement for the original FluentFlyout
/// <c>ViewModels.UserSettings</c> (CommunityToolkit.Mvvm partial properties + XML persistence).
/// Only the properties actually read by the extracted widget/visualizer are kept, plus a few
/// embedder-specific ones (<see cref="AccentColor"/>, <see cref="ForegroundColor"/>,
/// <see cref="ShowAlbumArt"/>, <see cref="AnimationDurationMs"/>).
///
/// All properties raise <see cref="PropertyChanged"/> so the widget XAML data bindings update.
/// The instance is exposed through <see cref="SettingsManager.Current"/>; assign it before
/// creating the control (or at any time, then recreate/refresh the widget).
/// </summary>
public class WidgetSettings : INotifyPropertyChanged
{
    private string _fontFamily = "Segoe UI Variable, Microsoft YaHei UI, Yu Gothic UI";
    private FlowDirection _flowDirection = FlowDirection.LeftToRight;

    private bool _taskbarWidgetAnimated = true;
    private bool _taskbarWidgetBackgroundBlur;
    private bool _taskbarWidgetControlsEnabled;
    private int _taskbarWidgetControlsPosition = 1;
    private bool _taskbarWidgetFixedWidth;
    private bool _taskbarWidgetHideCompletely;
    private int _taskbarWidgetScrollVolumeMode = 1;
    private bool _taskbarWidgetScrollingEnabled;
    private bool _taskbarWidgetScrollingTextLoopForever;
    private int _taskbarWidgetScrollingTextSpeed = 20;
    private bool _taskbarWidgetShowPauseOverlay = true;

    private int _taskbarVisualizerPosition = 1;
    private bool _taskbarVisualizerEnabled;
    private bool _taskbarVisualizerHasContent = true;
    private bool _taskbarVisualizerClickable = true;
    private int _taskbarVisualizerBarCount = 10;
    private bool _taskbarVisualizerBaseline;
    private bool _taskbarVisualizerBaselineAutoHide;
    private bool _taskbarVisualizerCenteredBars;
    private int _taskbarVisualizerAudioSensitivity = 2;
    private int _taskbarVisualizerAudioPeakLevel = 3;

    private bool _useAlbumArtAsAccentColor;
    private Color _accentColor = Color.FromRgb(0x4C, 0xC2, 0xFF);
    private Color? _foregroundColor;
    private bool _showAlbumArt = true;
    private int _animationDurationMs = 300;

    /// <inheritdoc />
    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>Font family used by title/artist text. Accepts a comma-separated fallback list.</summary>
    public string FontFamily
    {
        get => _fontFamily;
        set => Set(ref _fontFamily, value);
    }

    /// <summary>Text flow direction (RTL support).</summary>
    public FlowDirection FlowDirection
    {
        get => _flowDirection;
        set => Set(ref _flowDirection, value);
    }

    /// <summary>Animate title/artist entrance transitions.</summary>
    public bool TaskbarWidgetAnimated
    {
        get => _taskbarWidgetAnimated;
        set => Set(ref _taskbarWidgetAnimated, value);
    }

    /// <summary>Show the blurred album-art background of the widget bubble.</summary>
    public bool TaskbarWidgetBackgroundBlur
    {
        get => _taskbarWidgetBackgroundBlur;
        set => Set(ref _taskbarWidgetBackgroundBlur, value);
    }

    /// <summary>Show the previous/play-pause/next buttons inside the widget.</summary>
    public bool TaskbarWidgetControlsEnabled
    {
        get => _taskbarWidgetControlsEnabled;
        set => Set(ref _taskbarWidgetControlsEnabled, value);
    }

    /// <summary>0 = buttons before the text, 1 = buttons after the text.</summary>
    public int TaskbarWidgetControlsPosition
    {
        get => _taskbarWidgetControlsPosition;
        set => Set(ref _taskbarWidgetControlsPosition, value);
    }

    /// <summary>Keep a fixed width instead of sizing to the current title.</summary>
    public bool TaskbarWidgetFixedWidth
    {
        get => _taskbarWidgetFixedWidth;
        set => Set(ref _taskbarWidgetFixedWidth, value);
    }

    /// <summary>Hide the whole widget when no media is playing (instead of showing a placeholder).</summary>
    public bool TaskbarWidgetHideCompletely
    {
        get => _taskbarWidgetHideCompletely;
        set => Set(ref _taskbarWidgetHideCompletely, value);
    }

    /// <summary>0 = mouse wheel always scrolls volume, 1 = only when the widget has focus/hover.</summary>
    public int TaskbarWidgetScrollVolumeMode
    {
        get => _taskbarWidgetScrollVolumeMode;
        set => Set(ref _taskbarWidgetScrollVolumeMode, value);
    }

    /// <summary>Enable marquee scrolling for text that does not fit.</summary>
    public bool TaskbarWidgetScrollingEnabled
    {
        get => _taskbarWidgetScrollingEnabled;
        set => Set(ref _taskbarWidgetScrollingEnabled, value);
    }

    /// <summary>Loop the marquee forever instead of once.</summary>
    public bool TaskbarWidgetScrollingTextLoopForever
    {
        get => _taskbarWidgetScrollingTextLoopForever;
        set => Set(ref _taskbarWidgetScrollingTextLoopForever, value);
    }

    /// <summary>Marquee speed in pixels/second.</summary>
    public int TaskbarWidgetScrollingTextSpeed
    {
        get => _taskbarWidgetScrollingTextSpeed;
        set => Set(ref _taskbarWidgetScrollingTextSpeed, value);
    }

    /// <summary>Show a pause glyph overlay on the cover while paused.</summary>
    public bool TaskbarWidgetShowPauseOverlay
    {
        get => _taskbarWidgetShowPauseOverlay;
        set => Set(ref _taskbarWidgetShowPauseOverlay, value);
    }

    /// <summary>0 = visualizer left of the widget, 1 = right of the widget (FluentFlyout default).</summary>
    public int TaskbarVisualizerPosition
    {
        get => _taskbarVisualizerPosition;
        set => Set(ref _taskbarVisualizerPosition, value);
    }

    /// <summary>Enable the taskbar audio visualizer.</summary>
    public bool TaskbarVisualizerEnabled
    {
        get => _taskbarVisualizerEnabled;
        set => Set(ref _taskbarVisualizerEnabled, value);
    }

    /// <summary>
    /// Set by the visualizer itself: true while the capture device produced non-silent audio.
    /// Also used by the visualizer control's Visibility binding (hidden when false).
    /// </summary>
    public bool TaskbarVisualizerHasContent
    {
        get => _taskbarVisualizerHasContent;
        set => Set(ref _taskbarVisualizerHasContent, value);
    }

    /// <summary>Clicking the visualizer opens the visualizer settings page.</summary>
    public bool TaskbarVisualizerClickable
    {
        get => _taskbarVisualizerClickable;
        set => Set(ref _taskbarVisualizerClickable, value);
    }

    /// <summary>Number of frequency bars (10 is the FluentFlyout default).</summary>
    public int TaskbarVisualizerBarCount
    {
        get => _taskbarVisualizerBarCount;
        set => Set(ref _taskbarVisualizerBarCount, value);
    }

    /// <summary>Draw a baseline under the bars.</summary>
    public bool TaskbarVisualizerBaseline
    {
        get => _taskbarVisualizerBaseline;
        set => Set(ref _taskbarVisualizerBaseline, value);
    }

    /// <summary>Hide the baseline when no audio is playing.</summary>
    public bool TaskbarVisualizerBaselineAutoHide
    {
        get => _taskbarVisualizerBaselineAutoHide;
        set => Set(ref _taskbarVisualizerBaselineAutoHide, value);
    }

    /// <summary>Center bars horizontally instead of left-aligning them.</summary>
    public bool TaskbarVisualizerCenteredBars
    {
        get => _taskbarVisualizerCenteredBars;
        set => Set(ref _taskbarVisualizerCenteredBars, value);
    }

    /// <summary>Audio sensitivity multiplier used by the FFT scaling (original default 2).</summary>
    public int TaskbarVisualizerAudioSensitivity
    {
        get => _taskbarVisualizerAudioSensitivity;
        set => Set(ref _taskbarVisualizerAudioSensitivity, value);
    }

    /// <summary>Peak level / normalization divisor (original default 3).</summary>
    public int TaskbarVisualizerAudioPeakLevel
    {
        get => _taskbarVisualizerAudioPeakLevel;
        set => Set(ref _taskbarVisualizerAudioPeakLevel, value);
    }

    /// <summary>Use the dominant album-art color as visualizer/accent color.</summary>
    public bool UseAlbumArtAsAccentColor
    {
        get => _useAlbumArtAsAccentColor;
        set => Set(ref _useAlbumArtAsAccentColor, value);
    }

    /// <summary>
    /// Accent color used for the placeholder music note and the visualizer bars.
    /// Replaces FluentFlyout's <c>MicaWPF.Brushes.SystemAccentColorTertiary</c> dynamic resource.
    /// </summary>
    public Color AccentColor
    {
        get => _accentColor;
        set => Set(ref _accentColor, value);
    }

    /// <summary>
    /// Optional text/icon color override. When null the widget follows the current Windows
    /// light/dark theme (same behavior as the original control).
    /// </summary>
    public Color? ForegroundColor
    {
        get => _foregroundColor;
        set => Set(ref _foregroundColor, value);
    }

    /// <summary>
    /// Embedder extension: when false the album art <c>Image</c> is never shown even if the
    /// host supplied a <c>BitmapImage</c>. The original app had no such switch.
    /// </summary>
    public bool ShowAlbumArt
    {
        get => _showAlbumArt;
        set => Set(ref _showAlbumArt, value);
    }

    /// <summary>Entrance animation duration in milliseconds (host supplied).</summary>
    public int AnimationDurationMs
    {
        get => _animationDurationMs;
        set => Set(ref _animationDurationMs, value);
    }

    /// <summary>Create a settings instance with the FluentFlyout defaults.</summary>
    public WidgetSettings()
    {
    }

    /// <summary>Raise <see cref="PropertyChanged"/> for one property (used by the shim visualizer).</summary>
    public void OnPropertyChanged([CallerMemberName] string propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void Set<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (Equals(field, value))
            return;

        field = value;
        OnPropertyChanged(propertyName);
    }
}
