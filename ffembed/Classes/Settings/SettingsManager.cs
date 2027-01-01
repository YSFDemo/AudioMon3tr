using System;

namespace FluentFlyout.Classes.Settings;

/// <summary>
/// Static access point for the host-injected <see cref="WidgetSettings"/>.
///
/// The original FluentFlyout code reads settings through <c>SettingsManager.Current</c>
/// (a singleton with XML persistence and change events). The extracted controls and the
/// visualizer still call that exact member, so this shim keeps the copied code unchanged:
/// the embedder just assigns <see cref="Current"/> before creating the controls.
/// </summary>
public static class SettingsManager
{
    private static WidgetSettings _current = new();

    /// <summary>
    /// Active settings instance. Never null: reading before assignment returns a fresh
    /// instance with FluentFlyout defaults. Assigning null is ignored.
    /// </summary>
    public static WidgetSettings Current
    {
        get => _current;
        set
        {
            if (value == null)
                return;

            _current = value;
            CurrentChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    /// <summary>Raised after <see cref="Current"/> is replaced (hosts can rebuild controls).</summary>
    public static event EventHandler CurrentChanged;

    /// <summary>Replace <see cref="Current"/> for tests/dry runs without firing listeners context.</summary>
    public static void Reset() => _current = new WidgetSettings();
}
