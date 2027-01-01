using System;
using System.Windows;
using System.Windows.Media;
using FluentFlyout.Classes;
using FluentFlyout.Classes.Settings;

namespace FluentFlyout.Classes.Utils;

/// <summary>
/// Theme/resource plumbing shared by the widget and the visualizer.
///
/// FluentFlyout pulled the accent brush from MicaWPF's
/// <c>MicaWPF.Brushes.SystemAccentColorTertiary</c> dynamic resource. To avoid the MicaWPF
/// dependency (and its native runtime component) the embedder injects a color through
/// <see cref="WidgetSettings.AccentColor"/>; the same value is also published as the
/// <see cref="AccentBrushResourceKey"/> resource so XAML can use
/// <c>{DynamicResource FFWidget.AccentBrush}</c>.
/// </summary>
public static class WidgetTheme
{
    /// <summary>Resource key of the accent brush in <c>Themes/WidgetTheme.xaml</c>.</summary>
    public const string AccentBrushResourceKey = "FFWidget.AccentBrush";

    /// <summary>Pack URI of the complete theme resource dictionary.</summary>
    public const string ThemeDictionaryUri = "pack://application:,,,/FFEmbed;component/Themes/WidgetTheme.xaml";

    /// <summary>Pack URI of just the converters (safe to merge in control resources).</summary>
    public const string ConvertersDictionaryUri = "pack://application:,,,/FFEmbed;component/Themes/WidgetConverters.xaml";

    /// <summary>Pack URI of the minimal localization strings used by the widget.</summary>
    public const string LocalizationDictionaryUri = "pack://application:,,,/FFEmbed;component/Themes/WidgetLocalization.xaml";

    private static bool _themeMerged;

    /// <summary>Accent brush built from the injected <see cref="WidgetSettings.AccentColor"/>.</summary>
    public static SolidColorBrush AccentBrush
    {
        get
        {
            var color = SettingsManager.Current?.AccentColor ?? Color.FromRgb(0x4C, 0xC2, 0xFF);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }

    /// <summary>
    /// Resolve the accent brush for a control: prefer the application resource (so a host can
    /// override <c>FFWidget.AccentBrush</c> in Application.Resources), fall back to the
    /// injected color.
    /// </summary>
    public static SolidColorBrush ResolveAccentBrush(FrameworkElement element = null)
    {
        if (element?.TryFindResource(AccentBrushResourceKey) is SolidColorBrush fromElement)
            return fromElement;

        if (Application.Current?.TryFindResource(AccentBrushResourceKey) is SolidColorBrush fromApp)
            return fromApp;

        return AccentBrush;
    }

    /// <summary>
    /// Merge the library theme dictionaries (WPF-UI theme/controls + localization + converters
    /// + accent brush) into <see cref="Application.Resources"/> exactly once.
    ///
    /// Must be called on the UI thread after an <see cref="Application"/> exists. Returns true
    /// when the dictionary is present afterwards. Failures are swallowed: the widget also
    /// works with only its own control resources, just with a plainer look.
    /// </summary>
    public static bool EnsureApplicationTheme(Application application = null)
    {
        application ??= Application.Current;
        if (application == null)
            return false;

        if (_themeMerged)
            return true;

        try
        {
            if (application.Dispatcher.CheckAccess() == false)
            {
                application.Dispatcher.Invoke(() => EnsureApplicationTheme(application));
                return _themeMerged;
            }

            var dict = new ResourceDictionary { Source = new Uri(ThemeDictionaryUri, UriKind.Absolute) };
            application.Resources.MergedDictionaries.Add(dict);
            _themeMerged = true;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
