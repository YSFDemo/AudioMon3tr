using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;
using FluentFlyout.Classes.Utils;
using FluentFlyout.Controls;
using FluentFlyout.Models;

namespace FluentFlyout.Interaction;

/// <summary>Event args for <see cref="WidgetHost.SettingsRequested"/>.</summary>
public class WidgetSettingsRequestedEventArgs : EventArgs
{
    /// <summary>Logical settings page name, e.g. "TaskbarWidgetPage" or "TaskbarVisualizerPage".</summary>
    public string Page { get; }

    /// <summary>Create the args.</summary>
    public WidgetSettingsRequestedEventArgs(string page) => Page = page;
}

/// <summary>
/// The embeddable host element: a <see cref="Grid"/> that contains the FluentFlyout taskbar
/// media widget and (optionally) the audio visualizer, wired to plain .NET events so a
/// WinForms application can host it through <c>ElementHost</c> (or a <c>HwndSource</c>).
///
/// Typical WinForms usage:
/// <code>
/// var host = new WidgetHost { DpiScale = elementHost1.DeviceDpi / 96.0 };
/// host.MediaFlyoutRequested += (_, _) =&gt; ShowMediaFlyout();
/// host.NextRequested        += async (_, _) =&gt; await NextTrackAsync();
/// elementHost1.Child = host;
/// host.SetMediaInfo(title, artist, cover, WidgetPlaybackStatus.Playing, WidgetPlaybackControls.All);
/// </code>
///
/// The class implements <see cref="IWidgetActions"/> itself: every call the widget would have
/// made on FluentFlyout's MainWindow is re-raised as an event / delegated to
/// <see cref="AppVolumeProvider"/>. Assign a custom <see cref="IWidgetActions"/> instead only
/// if you want to bypass the event surface.
/// </summary>
public class WidgetHost : Grid, IWidgetActions
{
    /// <summary>FluentFlyout's widget content is designed at 90% of its logical width.</summary>
    public const double WidgetVisualScale = 0.9;

    /// <summary>Gap between the visualizer and the widget in DIPs.</summary>
    public const double VisualizerGap = 4;

    private bool _smallTaskbarMode;
    private bool _verticalMode;

    /// <summary>The injected settings instance (also exposed via <see cref="SettingsManager.Current"/>).</summary>
    public WidgetSettings Settings { get; }

    /// <summary>The media widget control itself (title/artist/cover/transport).</summary>
    public TaskbarWidgetControl Widget { get; }

    /// <summary>The audio visualizer control (WASAPI loopback + FFT).</summary>
    public TaskbarVisualizerControl Visualizer { get; }

    /// <summary>
    /// DPI scale of the host surface (1.0 = 96 DPI). Used only for width calculations;
    /// WPF already renders in device-independent units.
    /// </summary>
    public double DpiScale { get; set; } = 1.0;

    /// <summary>Use the compact 28px high taskbar variant.</summary>
    public bool SmallTaskbarMode
    {
        get => _smallTaskbarMode;
        set
        {
            _smallTaskbarMode = value;
            Widget.SetSmallTaskbarMode(value);
            Visualizer.SetSmallTaskbarMode(value);
            RefreshSize();
        }
    }

    /// <summary>Lay the widget out for a vertical (left/right) taskbar.</summary>
    public bool VerticalMode
    {
        get => _verticalMode;
        set
        {
            _verticalMode = value;
            Widget.SetVerticalMode(value);
            RefreshSize();
        }
    }

    // ---------------------------------------------------------------------
    // IWidgetActions implementation (event based)
    // ---------------------------------------------------------------------

    /// <summary>Widget body / context menu requested the host's media flyout.</summary>
    public event EventHandler MediaFlyoutRequested;

    /// <summary>Mouse wheel over the widget requested a volume delta (usually ±0.02).</summary>
    public event EventHandler<float> VolumeScrollRequested;

    /// <summary>Previous button pressed.</summary>
    public event EventHandler PreviousRequested;

    /// <summary>Play/pause button pressed.</summary>
    public event EventHandler PlayPauseRequested;

    /// <summary>Next button pressed.</summary>
    public event EventHandler NextRequested;

    /// <summary>Context menu asked to open the media player.</summary>
    public event EventHandler OpenMediaPlayerRequested;

    /// <summary>A settings page was requested ("TaskbarWidgetPage" / "TaskbarVisualizerPage").</summary>
    public event EventHandler<WidgetSettingsRequestedEventArgs> SettingsRequested;

    /// <summary>
    /// Optional callback returning the active media app's volume (0..1) for the tooltip.
    /// When null the tooltip simply omits the percentage.
    /// </summary>
    public Func<float?> AppVolumeProvider { get; set; }

    /// <summary>Duration of the widget entrance animation in milliseconds.</summary>
    public int AnimationDurationMs { get; set; } = 300;

    // ---------------------------------------------------------------------
    // Construction
    // ---------------------------------------------------------------------

    /// <summary>Create a host using a fresh <see cref="WidgetSettings"/> (FluentFlyout defaults).</summary>
    public WidgetHost() : this(null)
    {
    }

    /// <summary>
    /// Create a host bound to <paramref name="settings"/>. The instance becomes
    /// <see cref="SettingsManager.Current"/> so the copied controls' data bindings work.
    /// </summary>
    public WidgetHost(WidgetSettings settings)
    {
        Settings = settings ?? new WidgetSettings();
        SettingsManager.Current = Settings;
        AnimationDurationMs = Settings.AnimationDurationMs;

        // Best effort: merge WPF-UI theme + converters + accent brush into Application.Resources.
        // If there is no WPF Application (pure HwndSource host) this is a no-op and the controls
        // still load because the visualizer merges its own converters dictionary.
        WidgetTheme.EnsureApplicationTheme();

        Widget = new TaskbarWidgetControl();
        Widget.SetActions(this);

        Visualizer = new TaskbarVisualizerControl
        {
            Actions = this
        };

        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        ApplyLayout();
        RefreshSize();
    }

    /// <summary>
    /// Create a <see cref="System.Windows.Application"/> if the hosting process does not have
    /// one yet (e.g. the widget is embedded in a pure WinForms app with only an HwndSource).
    /// Call this before creating the first WPF control, on the UI thread; keep the returned
    /// instance alive for the process lifetime.
    /// </summary>
    public static Application EnsureWpfApplication()
    {
        if (Application.Current != null)
            return Application.Current;

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        return app;
    }

    // ---------------------------------------------------------------------
    // Public widget API
    // ---------------------------------------------------------------------

    /// <summary>
    /// Feed the currently playing media to the widget and resize the host.
    /// Pass <c>"-"</c>/<c>"-"</c> (or use <see cref="SetMediaStopped"/>) when nothing plays.
    /// </summary>
    public void SetMediaInfo(
        string title,
        string artist,
        BitmapImage cover = null,
        WidgetPlaybackStatus? playbackStatus = null,
        WidgetPlaybackControls playbackControls = null)
    {
        Widget.UpdateUi(title ?? "-", artist ?? "-", cover, playbackStatus, playbackControls);
        RefreshSize();
    }

    /// <summary>Tell the widget that no media session is active.</summary>
    public void SetMediaStopped()
    {
        Widget.UpdateUi("-", "-", null, WidgetPlaybackStatus.Closed, WidgetPlaybackControls.None);
        RefreshSize();
    }

    /// <summary>Refresh the volume percentage shown in the song-info tooltip.</summary>
    public void RefreshAppVolumeTooltip() => Widget.RefreshAppVolumeTooltip();

    /// <summary>
    /// Enable/disable the audio visualizer and start/stop WASAPI capture accordingly.
    /// </summary>
    public void SetVisualizerEnabled(bool enabled)
    {
        Settings.TaskbarVisualizerEnabled = enabled;
        TaskbarVisualizerControl.OnTaskbarVisualizerEnabledChanged(enabled);
        ApplyLayout();
        RefreshSize();
    }

    /// <summary>
    /// Re-apply all settings (fonts, controls position, colors, visualizer, sizes).
    /// Call after changing <see cref="Settings"/> properties at runtime.
    /// </summary>
    public void ApplySettings()
    {
        Widget.ReorderControls();
        Widget.ApplyWindowsTheme();
        TaskbarVisualizerControl.OnTaskbarVisualizerEnabledChanged(Settings.TaskbarVisualizerEnabled);
        ApplyLayout();
        RefreshSize();
    }

    /// <summary>Recompute and apply the host/widget size from the current text content.</summary>
    public void RefreshSize()
    {
        var (logicalWidth, logicalHeight) = Widget.CalculateSize(DpiScale);

        Widget.Width = logicalWidth * WidgetVisualScale;
        Widget.Height = logicalHeight;

        // The visualizer UserControl has a fixed Width (84) in XAML, so it takes layout
        // space even when disabled; collapse it explicitly or the host grows wider than
        // the widget and ElementHost would reserve dead space.
        Visualizer.Visibility = Settings.TaskbarVisualizerEnabled ? Visibility.Visible : Visibility.Collapsed;

        double totalWidth = Widget.Width;
        if (Settings.TaskbarVisualizerEnabled)
            totalWidth += Visualizer.Width + VisualizerGap;

        Width = totalWidth;
        Height = logicalHeight;
    }

    /// <summary>
    /// Position the visualizer on the left (settings value 0) or right (1) of the widget,
    /// mirroring FluentFlyout's TaskbarVisualizerPosition setting.
    /// </summary>
    private void ApplyLayout()
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        bool visualizerFirst = Settings.TaskbarVisualizerPosition == 0;

        if (visualizerFirst)
        {
            SetColumn(Visualizer, 0);
            SetColumn(Widget, 1);
        }
        else
        {
            SetColumn(Widget, 0);
            SetColumn(Visualizer, 1);
        }

        if (visualizerFirst)
        {
            Children.Add(Visualizer);
            Children.Add(Widget);
        }
        else
        {
            Children.Add(Widget);
            Children.Add(Visualizer);
        }

        // spacing between the two columns
        Widget.Margin = Settings.TaskbarVisualizerEnabled
            ? (visualizerFirst
                ? new Thickness(VisualizerGap, 0, 0, 0)
                : new Thickness(0, 0, VisualizerGap, 0))
            : new Thickness(0);
        Visualizer.Visibility = Settings.TaskbarVisualizerEnabled ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------------
    // IWidgetActions explicit implementation
    // ---------------------------------------------------------------------

    void IWidgetActions.ShowMediaFlyout() => MediaFlyoutRequested?.Invoke(this, EventArgs.Empty);

    float? IWidgetActions.GetActiveMediaAppVolume() => AppVolumeProvider?.Invoke();

    void IWidgetActions.AdjustTaskbarVolume(float delta) => VolumeScrollRequested?.Invoke(this, delta);

    Task IWidgetActions.SkipPreviousAsync()
    {
        PreviousRequested?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    Task IWidgetActions.TogglePlayPauseAsync()
    {
        PlayPauseRequested?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    Task IWidgetActions.SkipNextAsync()
    {
        NextRequested?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    Task IWidgetActions.OpenMediaPlayerAsync()
    {
        OpenMediaPlayerRequested?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    void IWidgetActions.OpenSettings(string page) =>
        SettingsRequested?.Invoke(this, new WidgetSettingsRequestedEventArgs(page));

    int IWidgetActions.AnimationDurationMs => AnimationDurationMs;
}
