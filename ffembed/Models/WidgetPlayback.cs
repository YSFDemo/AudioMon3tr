using System;

namespace FluentFlyout.Models;

/// <summary>
/// Transport status of the currently playing media session.
/// Mirrors <c>Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus</c>
/// by value so this library does not need a Windows SDK projection
/// (<c>net10.0-windows10.0.22000.0</c>). The numeric values are identical to WinRT.
/// </summary>
public enum WidgetPlaybackStatus
{
    /// <summary>No session, or the session was closed.</summary>
    Closed = 0,

    /// <summary>A session exists but has not started playing yet.</summary>
    Opened = 1,

    /// <summary>The session is changing state.</summary>
    Changing = 2,

    /// <summary>Playback was stopped.</summary>
    Stopped = 3,

    /// <summary>Playback is running.</summary>
    Playing = 4,

    /// <summary>Playback is paused.</summary>
    Paused = 5
}

/// <summary>
/// Which transport commands the current media session advertises.
/// Mirrors <c>Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackControls</c>.
/// The widget uses these to enable/disable the three bars buttons.
/// </summary>
public class WidgetPlaybackControls
{
    /// <summary>True when the session supports Play.</summary>
    public bool IsPlayEnabled { get; set; }

    /// <summary>True when the session supports Pause.</summary>
    public bool IsPauseEnabled { get; set; }

    /// <summary>True when the session supports "skip next".</summary>
    public bool IsNextEnabled { get; set; }

    /// <summary>True when the session supports "skip previous".</summary>
    public bool IsPreviousEnabled { get; set; }

    /// <summary>All controls enabled.</summary>
    public static WidgetPlaybackControls All => new()
    {
        IsPlayEnabled = true,
        IsPauseEnabled = true,
        IsNextEnabled = true,
        IsPreviousEnabled = true
    };

    /// <summary>No controls enabled (all buttons rendered at 50% opacity and non-clickable).</summary>
    public static WidgetPlaybackControls None => new();

    /// <summary>Play or pause, depending on the current status.</summary>
    public static WidgetPlaybackControls PlayPauseOnly => new()
    {
        IsPlayEnabled = true,
        IsPauseEnabled = true
    };

    /// <inheritdoc />
    public override string ToString() =>
        $"Play={IsPlayEnabled}, Pause={IsPauseEnabled}, Prev={IsPreviousEnabled}, Next={IsNextEnabled}";
}
