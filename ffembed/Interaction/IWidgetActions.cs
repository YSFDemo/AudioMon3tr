using System;
using System.Threading.Tasks;

namespace FluentFlyout.Classes;

/// <summary>
/// Everything the extracted taskbar widget needs from its host application.
///
/// In FluentFlyout the control called methods on <c>MainWindow</c> directly
/// (media flyout, volume, transport, settings window). For embedding, those calls are
/// routed through this interface so the library has no reference to any application shell.
/// </summary>
public interface IWidgetActions
{
    /// <summary>Open the host's media flyout (widget body click / context menu).</summary>
    void ShowMediaFlyout();

    /// <summary>Current volume (0..1) of the app that owns the active media session, or null.</summary>
    float? GetActiveMediaAppVolume();

    /// <summary>Change the host's volume by <paramref name="delta"/> (-1..1 range, usually ±0.02).</summary>
    void AdjustTaskbarVolume(float delta);

    /// <summary>Skip to the previous track.</summary>
    Task SkipPreviousAsync();

    /// <summary>Toggle play/pause.</summary>
    Task TogglePlayPauseAsync();

    /// <summary>Skip to the next track.</summary>
    Task SkipNextAsync();

    /// <summary>Open/raise the host's media player window.</summary>
    Task OpenMediaPlayerAsync();

    /// <summary>Open a host settings page, e.g. "TaskbarWidgetPage" or "TaskbarVisualizerPage".</summary>
    void OpenSettings(string page);

    /// <summary>Duration of the widget entrance animation in milliseconds.</summary>
    int AnimationDurationMs { get; }
}
