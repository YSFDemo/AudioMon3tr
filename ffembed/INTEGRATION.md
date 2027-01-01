# ff-embed：FluentFlyout 任务栏音乐小组件 → 可复用 WPF 类库

把 FluentFlyout 的「任务栏媒体小组件」（专辑封面 + 歌名/歌手 + 上一首/播放暂停/下一首 + 可选音频频谱）
裁成一个**独立 WPF 类库** `FFEmbed.dll`，供 WinForms 程序（AudioMon3tr）用 `ElementHost` 嵌入。

- 库工程：`F:\DSH\workpace\ff-embed\ff-embed.csproj`（`net10.0-windows` / `UseWPF` / 程序集名 `FFEmbed`）
- 验证宿主：`F:\DSH\workpace\ff-embed\host\HostApp.csproj`（`net10.0-windows` 的 WPF 应用）
- 原 FluentFlyout 源码只读，未做任何修改；本目录内所有文件都是复制/改写/新增的副本。

---

## 0. 入口 API 速查

| 类型 | 命名空间 | 说明 |
| --- | --- | --- |
| `WidgetHost` | `FluentFlyout.Interaction` | **推荐入口**。`Grid` 子类，内含小组件 +（可选）频谱，暴露纯 .NET 事件，可直接 `ElementHost.Child = host`。 |
| `TaskbarWidgetControl` | `FluentFlyout.Controls` | 小组件本体（album art / title / artist / transport）。也可 `new` 后手动 `SetActions(IWidgetActions)`，但需要自己算尺寸、管频谱。 |
| `WidgetSettings` | `FluentFlyout.Classes.Settings` | 注入式设置模型（字体、颜色、开关、动画时长……），全部由宿主赋值。 |
| `SettingsManager.Current` | `FluentFlyout.Classes.Settings` | 静态单例适配器：控制器/可视化器内部仍从它读设置；`new WidgetHost(settings)` 会自动把 `settings` 设进去。 |
| `IWidgetActions` | `FluentFlyout.Classes` | 小组件对宿主的全部回调（飞窗、音量、上一首/播放/下一首、打开播放器、设置页、动画时长）。 |
| `WidgetPlaybackStatus` / `WidgetPlaybackControls` | `FluentFlyout.Models` | 替代原项目 WinRT `Windows.Media.Control` 的两个模型：播放状态枚举 + 按钮可用性集合。 |
| `WidgetTheme` | `FluentFlyout.Classes.Utils` | `EnsureApplicationTheme()` 合并资源字典；`AccentBrush` / `ResolveAccentBrush()` 取强调色。 |
| `WidgetHost.EnsureWpfApplication()` | 同上 | 宿主进程没有 `Application` 时创建一个（`ShutdownMode.OnExplicitShutdown`）。 |

最小可用流程：

```csharp
WidgetHost.EnsureWpfApplication();          // ① 先有 Application（WPF 资源/控件样式依赖它）
var settings = new WidgetSettings { ... };   // ② 注入 AudioMon3tr 的配置值
var host = new WidgetHost(settings);         // ③ 构造小组件
host.SetMediaInfo("歌名", "歌手", cover,     // ④ 喂元数据（UI 线程）
                  WidgetPlaybackStatus.Playing, WidgetPlaybackControls.All);
```

---

## 1. ff-embed.csproj 依赖清单

```xml
<TargetFramework>net10.0-windows</TargetFramework>
<UseWPF>true</UseWPF>
<Nullable>disable</Nullable>
<LangVersion>latest</LangVersion>
<AssemblyName>FFEmbed</AssemblyName>
<RootNamespace>FluentFlyoutWPF</RootNamespace>
```

| 包 | 版本 | 用途 |
| --- | --- | --- |
| `unchihugo.WPF-UI` | **4.4.2** | FluentFlyout 用的 WPF-UI 社区 fork：`SymbolIcon`、`Button`、`MenuItem`、主题字典（`ui:ThemesDictionary` / `ui:ControlsDictionary`）。与官方 `WPF-UI` 的命名空间相同（`Wpf.Ui`），**不能同时引用**。 |
| `NAudio` | **2.3.0** | 频谱可视化器的 WASAPI loopback 采集 + FFT（`Classes/Visualizer.cs`）。 |
| `NLog` | **6.1.3** | 复制过来的控件里保留了 `LogManager.GetCurrentClassLogger()`；宿主不配置 NLog 时日志被静默丢弃，不会抛异常。 |

> 说明：原 `FluentFlyout.csproj` 里的 `MicaWPF`、`CommunityToolkit.Mvvm`、`H.NotifyIcon.Wpf`、
> `Dubya.WindowsMediaController`、`Microsoft.Toolkit.Uwp.Notifications` 等**没有**带过来（见 §4）。
> 目标框架特意用普通 `net10.0-windows`，没有用 `net10.0-windows10.0.22000.0`：小组件不再直接引用
> WinRT 的 `Windows.Media.Control`，消费方（AudioMon3tr）不必提高 Windows 平台版本。

### 文件清单（相对 `ff-embed\`）

| 路径 | 职责 |
| --- | --- |
| `ff-embed.csproj` | 类库工程（上面的依赖/属性）。 |
| `Controls/TaskbarWidgetControl.xaml` + `.xaml.cs` | **小组件本体**。封面、标题行、歌手行、跑马灯、三个传输按钮、右键菜单。改造点：`MainWindow` → `IWidgetActions`；WinRT 播放状态 → `WidgetPlaybackStatus`/`WidgetPlaybackControls`；MicaWPF 强调色 → `WidgetTheme.ResolveAccentBrush()`；`ShowAlbumArt` 开关生效；`ForegroundColor` 可覆盖系统前景色。 |
| `Controls/TaskbarVisualizerControl.xaml` + `.xaml.cs` | 音频频谱控件。`Actions` 属性（打开设置页）、`SetSmallTaskbarMode()`、静态 `OnTaskbarVisualizerEnabledChanged(bool)` / `DisposeVisualizer()` 管理 WASAPI 生命周期；XAML 内局部合并 `WidgetConverters.xaml`，即使宿主没合并主题也能加载。 |
| `Classes/Visualizer.cs` | WASAPI loopback 采集 + FFT，把能量写进频谱控件；`Dispatcher` 改为 `Dispatcher.CurrentDispatcher`（不再依赖原 `Application.Current`）。 |
| `Classes/AudioDeviceMonitor.cs` | 监听默认音频设备变化，设备切换时重启采集。 |
| `Classes/Utils/StringWidth.cs` | `FormattedText` 文本测宽，小组件宽度自适应的基础（每次 `CalculateSize` 调用）。 |
| `Classes/Utils/WindowsThemeDetector.cs` | 判断系统浅色/深色主题（前景色、边框色）。 |
| `Classes/Utils/WidgetTheme.cs` | 资源字典合并（`pack://application:,,,/FFEmbed;component/Themes/WidgetTheme.xaml`）与强调色解析。 |
| `Classes/Utils/BitmapHelper.cs` | 原项目「封面主色」静态色板的**最小 shim**：`SavedDominantColors` + `AddDominantColor()` / `Clear()`，供占位音符图标取最近主色。 |
| `Classes/Converters/BoolToVisibleCollapsedConverter.cs` | `bool` → `Visibility`，供 XAML 绑定（`TaskbarVisualizerEnabled` 等）。 |
| `Classes/Settings/WidgetSettings.cs` | **注入式设置模型**（`INotifyPropertyChanged`）。属性见 §5。 |
| `Classes/Settings/SettingsManager.cs` | 静态 `Current` 适配器 + `CurrentChanged` / `Reset()`；让复制过来的代码不改一行就取到设置。 |
| `Interaction/IWidgetActions.cs` | 小组件 → 宿主的回调协议（9 个成员）。 |
| `Interaction/WidgetHost.cs` | **推荐入口**。`Grid` 子类；持有 `Settings` / `Widget` / `Visualizer`；事件面；`SetMediaInfo()` / `SetMediaStopped()` / `SetVisualizerEnabled()` / `ApplySettings()` / `RefreshSize()`；按 `DpiScale` 与设置计算尺寸。 |
| `Models/WidgetPlayback.cs` | `WidgetPlaybackStatus { Closed, Opened, Changing, Stopped, Playing, Paused }` + `WidgetPlaybackControls { IsPlayEnabled, IsPauseEnabled, IsNextEnabled, IsPreviousEnabled }`（含 `All` / `None` / `PlayPauseOnly` 常量）。 |
| `Themes/WidgetTheme.xaml` | 完整主题：WPF-UI `ThemesDictionary Theme="Unknown"` + `ControlsDictionary` + 本地化 + 转换器 + `FFWidget.AccentBrush`（默认 #4CC2FF）+ 两个导航背景覆盖为透明。 |
| `Themes/WidgetConverters.xaml` | `BoolToVisibleCollapsedConverter`（双向两用）。 |
| `Themes/WidgetLocalization.xaml` | 小组件用到的 2 个字符串键：`OpenMediaPlayerText`、`TrayIconLeftClickOption1`。 |
| `host/HostApp.csproj` / `host/App.xaml` / `host/App.xaml.cs` | 验证宿主（WPF 应用）：构造 `WidgetHost` 并显示；`--dry` 构造后立即退出；`--cover` 生成内存封面；`--visualizer` 开频谱；`--render` 输出 `host/host-preview.png`。 |
| `host/host-preview.png` / `host-preview-white.png` | 渲染验证截图（原始透明底 / 合成白底）。 |

---

## 2. WinForms 侧最小嵌入示例（ElementHost 方案）

### 2.1 工程先决条件

AudioMon3tr 的 `.csproj` 需要同时打开 WinForms + WPF（为了拿到 `WindowsFormsIntegration` 与 WPF 类型）：

```xml
<PropertyGroup>
  <UseWindowsForms>true</UseWindowsForms>
  <UseWPF>true</UseWPF>
</PropertyGroup>
<ItemGroup>
  <ProjectReference Include="..\ff-embed\ff-embed.csproj" />
  <!-- 或：<Reference Include="FFEmbed"><HintPath>...</HintPath></Reference> -->
</ItemGroup>
```

### 2.2 可编译片段（Form 内）

```csharp
using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Forms.Integration;          // ElementHost
using FluentFlyout.Classes.Settings;             // WidgetSettings
using FluentFlyout.Interaction;                  // WidgetHost
using FluentFlyout.Models;                       // WidgetPlaybackStatus / WidgetPlaybackControls

public partial class MediaWidgetForm : Form
{
    private WidgetHost _widgetHost;
    private ElementHost _elementHost;

    // 在 Form_Load（或构造函数、UI 线程）里调用一次
    private void InitializeMediaWidget()
    {
        // 1) WPF 需要 Application 实例；进程内只建一次并保持存活
        WidgetHost.EnsureWpfApplication();

        // 2) 把 AudioMon3tr 的设置注入进去
        var settings = new WidgetSettings
        {
            FontFamily = "Microsoft YaHei UI",                 // 或 "Segoe UI Variable, Microsoft YaHei UI"
            FlowDirection = System.Windows.FlowDirection.LeftToRight,
            AccentColor = Color.FromRgb(0x4C, 0xC2, 0xFF),      // 强调色（封面占位音符 / 频谱）
            ForegroundColor = null,                             // null = 跟随 Windows 浅色/深色
            ShowAlbumArt = true,
            TaskbarWidgetControlsEnabled = true,
            TaskbarWidgetControlsPosition = 1,                  // 0 = 控件在左，1 = 控件在右
            TaskbarWidgetAnimated = true,
            TaskbarWidgetScrollingEnabled = true,               // 长标题跑马灯
            TaskbarWidgetScrollingTextSpeed = 30,
            TaskbarWidgetBackgroundBlur = false,
            TaskbarWidgetShowPauseOverlay = true,               // 暂停时封面盖暂停图标
            TaskbarVisualizerEnabled = false,                   // 需要频谱就置 true
            TaskbarVisualizerBarCount = 10,
            TaskbarVisualizerPosition = 1,                      // 0 = 频谱在左，1 = 在右
            AnimationDurationMs = 250,
        };

        _widgetHost = new WidgetHost(settings)
        {
            DpiScale = DeviceDpi / 96.0,                        // Form 继承 Control.DeviceDpi
        };

        // 3) 事件面（全部在 WPF UI 线程触发，可直接 await）
        _widgetHost.PlayPauseRequested += async (_, _) => await TogglePlayPauseAsync();
        _widgetHost.NextRequested        += async (_, _) => await NextTrackAsync();
        _widgetHost.PreviousRequested    += async (_, _) => await PreviousTrackAsync();
        _widgetHost.MediaFlyoutRequested += (_, _) => ShowMediaFlyout();
        _widgetHost.OpenMediaPlayerRequested += (_, _) => OpenMediaPlayer();
        _widgetHost.SettingsRequested += (_, e) => OpenSettingsPage(e.Page); // "TaskbarWidgetPage" / "TaskbarVisualizerPage"
        _widgetHost.VolumeScrollRequested += (_, delta) => AdjustVolume(delta); // 滚轮 ±0.02
        _widgetHost.AppVolumeProvider = () => TryGetActiveMediaAppVolume();    // float? 0..1，用于 tooltip

        // 4) ElementHost 承载
        _elementHost = new ElementHost
        {
            Dock = DockStyle.Fill,          // 或者固定 Width/Height（见下）
            BackColor = Color.Transparent,  // 注意：ElementHost 不支持真透明，见 §3
        };
        Controls.Add(_elementHost);
        _elementHost.Child = _widgetHost;

        // 5) 喂第一条元数据（UI 线程；从后台线程来要 Dispatcher.BeginInvoke）
        UpdateMediaInfo("歌名", "歌手", LoadCover(@"C:\path\cover.jpg"),
                        WidgetPlaybackStatus.Playing, WidgetPlaybackControls.All);
    }

    // 歌曲变化时调用；不要重建 WidgetHost
    public void UpdateMediaInfo(string title, string artist, BitmapImage cover,
                                WidgetPlaybackStatus status, WidgetPlaybackControls controls)
    {
        if (_widgetHost.Dispatcher.CheckAccess())
        {
            _widgetHost.SetMediaInfo(title, artist, cover, status, controls);
            ResizeWidgetToContent();
        }
        else
        {
            _widgetHost.Dispatcher.BeginInvoke(new Action(() =>
            {
                _widgetHost.SetMediaInfo(title, artist, cover, status, controls);
                ResizeWidgetToContent();
            }));
        }
    }

    // 小组件宽度随歌名长度变化；若 ElementHost 不是 Dock.Fill，就跟着它改
    private void ResizeWidgetToContent()
    {
        _elementHost.Width  = (int)Math.Ceiling(_widgetHost.Width  * (DeviceDpi / 96.0));
        _elementHost.Height = (int)Math.Ceiling(_widgetHost.Height * (DeviceDpi / 96.0));
        _elementHost.Invalidate();
    }

    private static BitmapImage LoadCover(string path)
    {
        if (!File.Exists(path)) return null;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;   // 立刻加载、释放文件句柄
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();                                 // 跨线程使用必须 Freeze
        return bmp;
    }

    // 由调用方实现：TogglePlayPauseAsync / NextTrackAsync / PreviousTrackAsync /
    // ShowMediaFlyout / OpenMediaPlayer / OpenSettingsPage / AdjustVolume / TryGetActiveMediaAppVolume
}
```

> 没有真实封面时传 `null`：控件显示强调色音乐音符占位（`SongImagePlaceholder`）。
> 停止播放时调用 `_widgetHost.SetMediaStopped()`（小组件变透明、只剩占位图标）。

### 2.3 如果用 `HwndSource` 而不是 ElementHost

`WidgetHost` 是普通 `Grid`，也可以塞进 `HwndSource.RootVisual`（适合无 WinForms 边框/自绘宿主）：

```csharp
var parameters = new HwndSourceParameters("ff-embed widget")
{
    Width = (int)_widgetHost.Width,
    Height = (int)_widgetHost.Height,
    WindowStyle = 0x40000000 /* WS_CHILD */,
};
var source = new HwndSource(parameters);
source.RootVisual = _widgetHost;   // 必须在 WPF UI 线程
```

ElementHost 内部也是同样的机制；两者二选一即可，**推荐 ElementHost**（WinForms 尺寸/布局/Docking 免费）。

---

## 3. 已知坑（务必先看）

### 3.1 XAML 资源字典：必须先有 `Application`，并且合并库主题

小组件用到了 **WPF-UI 控件**（`ui:SymbolIcon`、`ui:Button`、`ui:MenuItem`、`DynamicResource UiContextMenu`），
没有样式字典时控件没有模板（显示空白/黑块），所以顺序必须是：

```csharp
WidgetHost.EnsureWpfApplication();   // 若进程里已有 Application 会直接复用
var host = new WidgetHost(settings); // 构造内部会调 WidgetTheme.EnsureApplicationTheme()
```

`WidgetHost` 构造函数里调用 `WidgetTheme.EnsureApplicationTheme()`：把
`Themes/WidgetTheme.xaml`（含 `ui:ThemesDictionary Theme="Unknown"` + `ui:ControlsDictionary` +
转换器 + 本地化 + `FFWidget.AccentBrush`）合并进 `Application.Current.Resources`。

- **纯 WinForms 程序没有 `Application.Current` 时，这一步是 no-op**（返回 false），必须自己先
  `new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }` 或调 `EnsureWpfApplication()`，
  并且保持引用（否则被 GC 后资源字典丢失）。
- 若宿主自己也想单独合并：`Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary {
  Source = new Uri(WidgetTheme.ThemeDictionaryUri, UriKind.Absolute) });`
- 频谱控件在自己的 `UserControl.Resources` 里**局部**合并了 `WidgetConverters.xaml`，所以即使忘了主题，
  它也不会因为找不到转换器而炸，只是外观朴素。
- 覆盖强调色（宿主主题色）有两种方式：
  1. `settings.AccentColor = Color.FromRgb(...)`（推荐，简单）；
  2. `Application.Current.Resources["FFWidget.AccentBrush"] = new SolidColorBrush(color);`（XAML 动态资源优先级）。

### 3.2 主题资源 / 深浅色

- `ui:ThemesDictionary Theme="Unknown"` = 跟随系统浅色/深色，和原 FluentFlyout 一致。
- 小组件**自己做**了 `ApplyWindowsTheme()`：从系统主题取前景色、边框色，直接写控件属性；
  系统切换深浅色后要调用 `host.ApplySettings()` 重新应用（否则前景色不会更新）。
- 想强制固定前景色：`settings.ForegroundColor = Color.FromRgb(0xE4,0x1C,0x1C,0x1C)`（浅色主题的原值）或别的颜色；
  设 `null` 表示跟随系统。字体同理由 `settings.FontFamily` 决定（`"Segoe UI Variable, Microsoft YaHei UI"` 这类
  fallback 列表也能解析）。
- 小组件背景是 WPF-UI/系统画刷（浅色下接近白色半透明、深色下深灰）。**嵌入到深色窗体时**要么让
  `ElementHost.BackColor` 取同色（注意 §3.3），要么把小组件放在一个与目标背景同色的 `Border` 里。

### 3.3 Dispatcher / 线程

- `WidgetHost`、`TaskbarWidgetControl`、`TaskbarVisualizerControl` **必须在有 WPF Dispatcher 的线程（UI 线程）创建**。
  WinForms 的 UI 线程就是 WPF 的 UI 线程（`ElementHost` 会装一个 `Dispatcher`），直接 `new` 即可。
- `SetMediaInfo()` / `SetMediaStopped()` / `SetVisualizerEnabled()` 内部用 `Dispatcher.Invoke`；为了不在 UI 线程上
  死锁/重复调度，建议像示例那样判断 `Dispatcher.CheckAccess()`。
- `BitmapImage` 从后台线程创建时要 `Freeze()`，否则跨线程给控件赋值会抛 `InvalidOperationException`。
- 事件（`NextRequested` 等）在 UI 线程同步触发；不要在事件里做阻塞操作，`await` 之前记得切回 UI 线程
  （WPF 事件处理器里有 `SynchronizationContext`，普通 `async`/`await` 就会回来）。

### 3.4 DPI / 尺寸

- 小组件逻辑尺寸 = 40 高（小任务栏模式 28），宽度由文本宽度动态计算
  （`TaskbarWidgetControl.CalculateSize(dpiScale)` → `WidgetHost.RefreshSize()`）。
- `ElementHost` 交给 WPF 自己按当前 DPI 缩放，`WidgetHost.DpiScale` 只影响**宽度计算**；构造时传
  `DeviceDpi / 96.0`，并在 `Form.DpiChanged` 时更新 `_widgetHost.DpiScale = DeviceDpi / 96.0; _widgetHost.ApplySettings();`。
- 若 ElementHost 用 `Dock.Fill`，宿主会拉伸到容器尺寸，小组件靠左对齐、可能留白；若想「贴合内容」，
  每次 `SetMediaInfo` 后把 ElementHost 的 `Width/Height` 设置为 `host.Width/Height`（示例 `ResizeWidgetToContent`）。
- 建议宿主 `Form.AutoScaleMode = AutoScaleMode.Dpi`，WPF 内容才不会被 WinForms 二次缩放。

### 3.5 性能注意

- **不要每首歌重建 `WidgetHost`/控件**：`SettingsManager.Current` 是静态的，重建会反复合并资源字典、
  重新绑事件；正确做法是复用实例，只调 `SetMediaInfo()`。
- `SetMediaInfo` 每次都会用 `FormattedText` 重新测量标题/歌手宽度（两次），频率 ≈ 切歌频率，可接受；
  但**不要**拿它当逐帧/进度更新接口（进度条请用别的控件）。
- 标题跑马灯是 WPF 动画（合成线程），开销低；`--visualizer` 打开的频谱才是真开销：WASAPI loopback
  持续采集 + FFT。**控件隐藏/窗口最小化时务必 `host.SetVisualizerEnabled(false)`**，否则后台一直采音、
  还有隐私问题（会捕获系统播放的所有声音的频谱）。
- 首次显示时 `AnimateEntrance()` 做 250ms 透明度+位移动画（时长取 `settings.AnimationDurationMs`）；
  如果宿主希望瞬时显示，把 `settings.TaskbarWidgetAnimated = false`。
- 内部日志用 NLog（`NLog.LogManager.GetCurrentClassLogger()`）。不配置 NLog 只是看不到日志，不影响运行；
  想接管可给 `NLog.config`。

### 3.6 打包 / 运行

- 库程序集名固定为 **`FFEmbed`**，XAML 里的 `pack://application:,,,/FFEmbed;component/...` 依赖这个名字；
  如果宿主硬要改 `AssemblyName`，这些 pack URI 也要一起改（`Themes/WidgetTheme.xaml`、
  `TaskbarVisualizerControl.xaml`、`WidgetTheme.cs`）。
- WPF 的 `Application` 需要 STA 线程；WinForms 的 `Program.Main` 已经带 `[STAThread]`，不用额外处理。
- 目标机需要 **.NET 10 Desktop Runtime**（不是 Web/Console 运行时）。

---

## 4. 与原 FluentFlyout 相比，砍掉了什么

**保留**：任务栏小组件（封面/标题/歌手/跑马灯/3 个传输按钮/右键菜单/暂停覆盖层/宽度自适应/入场动画）、
音频频谱控件（WASAPI loopback + FFT）、系统深浅色跟随、强调色、字体注入。

**移除**：

| 原 FluentFlyout 的东西 | 原因 / 替代 |
| --- | --- |
| `MainWindow`、`MediaFlyout`（大飞窗）、`TaskbarWindow`、`OtherFlyoutWindow`、托盘图标/通知 | 属于应用壳；小组件只需「显示」本身。宿主 AudioMon3tr 自己负责飞窗/托盘。 |
| `Windows.Media.Control`（SMTC：自动读当前媒体会话、播放状态、封面上限、按钮可用性） | 依赖 WinRT，会把 TFM 拉到 `net10.0-windows10.0.22000.0` 并需要平台 API；改为宿主通过 `SetMediaInfo(title, artist, cover, status, controls)` 注入。**AudioMon3tr 需自己读 SMTC 或它的媒体源**。 |
| 播放控制执行（`GlobalSystemMediaTransportControlsSession.TryTogglePlayPauseAsync` 等） | 改为 `IWidgetActions` 回调和 `WidgetHost` 事件（`PlayPauseRequested` / `NextRequested` / `PreviousRequested`）。 |
| 音量控制（滚轮调媒体应用音量 = `AudioManager`/`Volume` 逻辑） | 改为 `VolumeScrollRequested` 事件（delta 通常 ±0.02）+ `AppVolumeProvider` 回调（tooltip 显示百分比由宿主提供）。 |
| `UserSettings` 全量模型 + XML 持久化 + 迁移 | 换成 `WidgetSettings` 最小集（见 §5），由宿主保存/注入；`SettingsManager.Current` 只是静态适配器。 |
| WPF-UI `FluentWindow`/`NavigationView`/所有 Settings 页面/启动页 | 不属于小组件。 |
| `MicaWPF`（窗口 Mica 背景、系统强调色 tertiary 画刷） | 去掉依赖：强调色由 `WidgetSettings.AccentColor` 注入，XAML 用 `DynamicResource FFWidget.AccentBrush`。 |
| `H.NotifyIcon.Wpf`、`Microsoft.Toolkit.Uwp.Notifications`（托盘/吐司通知） | 应用壳功能。 |
| `Dubya.WindowsMediaController`、`CommunityToolkit.Mvvm`（MVVM 壳、命令/属性生成） | 小组件改造后不需要；`WidgetSettings` 用普通 `INotifyPropertyChanged`。 |
| 多语言资源全量（`Strings.resx` 等） | 只保留小组件用到的 2 个键，其余文字（按钮 tooltip 等）由控件内写死的中性英文/符号，其余本地化可由宿主覆盖资源键。 |
| 图标资源、启动器/单实例/更新检查/任务栏位置探测（`TaskbarHelper`）/热键注册 | 与应用壳绑定；小组件尺寸/布局由宿主决定。 |
| `FluentFlyout.csproj` 的 `net10.0-windows10.0.22000.0`、`PublishSingleFile` 等发布配置 | 类库不需要。 |

> 注意：**读取当前播放媒体**这件事没有随库提供。AudioMon3tr 需要自己实现
> （它已经是一个音频工具，如果用 SMTC/NAudio 拿到 title/artist/cover/playback status，转成
> `BitmapImage` + `WidgetPlaybackStatus` + `WidgetPlaybackControls` 调 `SetMediaInfo` 即可）。

---

## 5. 必须由 AudioMon3tr 侧提供的东西

### 5.1 设置值（`WidgetSettings`，构造 `WidgetHost` 前注入）

| 设置 | 类型/默认 | 说明 |
| --- | --- | --- |
| `FontFamily` | `string`（默认 `"Segoe UI Variable, Microsoft YaHei UI"`） | 控件字体，会被所有子元素继承。 |
| `FlowDirection` | `FlowDirection` | RTL 支持。 |
| `AccentColor` | `Color`（默认 `#4CC2FF`） | 占位音符图标、频谱颜色。 |
| `ForegroundColor` | `Color?`（默认 `null`） | `null` = 跟随系统浅色/深色；否则固定前景色。 |
| `ShowAlbumArt` | `bool = true` | `false` 时永远显示占位音符（传了封面也不画）。 |
| `TaskbarWidgetControlsEnabled` | `bool = false` | 是否显示上一首/播放/下一首。 |
| `TaskbarWidgetControlsPosition` | `int = 1` | 0 = 控件在左，1 = 在右。 |
| `TaskbarWidgetAnimated` | `bool = true` | 入场/切歌动画。 |
| `AnimationDurationMs` | `int = 300` | 动画时长（同时映射到 `WidgetHost.AnimationDurationMs`）。 |
| `TaskbarWidgetScrollingEnabled` / `...TextSpeed` / `...ScrollingTextLoopForever` | `bool/int/bool` | 长标题跑马灯。 |
| `TaskbarWidgetFixedWidth` | `bool = false` | 固定最大宽度（避免切歌时宽度跳动）。 |
| `TaskbarWidgetBackgroundBlur` | `bool = false` | 封面模糊背景（有封面时）。 |
| `TaskbarWidgetShowPauseOverlay` | `bool = true` | 暂停时封面盖暂停图标。 |
| `TaskbarWidgetHideCompletely` | `bool = false` | 无媒体时把小组件整体隐藏（否则变透明占位）。 |
| `TaskbarWidgetScrollVolumeMode` | `int = 1` | 滚轮行为（0 媒体音量 / 1 应用音量，按原枚举）。 |
| `TaskbarVisualizerEnabled` / `...BarCount` / `...Position` / `...HasContent` / `...Clickable` / `...Baseline` / `...BaselineAutoHide` / `...CenteredBars` / `...AudioSensitivity` / `...AudioPeakLevel` | 见源码 | 频谱开关与外观；`TaskbarVisualizerPosition` 0 = 左、1 = 右。 |
| `UseAlbumArtAsAccentColor` | `bool = false` | 用封面主色替代强调色（当前 shim 只保留色板，不自动取色）。 |

### 5.2 回调 / 数据源

- `PlayPauseRequested`、`NextRequested`、`PreviousRequested`：执行媒体控制（AudioMon3tr 自己调 SMTC 或播放器 API）。
- `MediaFlyoutRequested`：点击小组件主体/右键 → 宿主弹飞窗（也可以忽略）。
- `OpenMediaPlayerRequested`：右键「打开媒体播放器」→ 宿主打开对应程序。
- `SettingsRequested`（`e.Page` 为 `"TaskbarWidgetPage"` / `"TaskbarVisualizerPage"`）：右键「设置」→ 打开宿主设置页。
- `VolumeScrollRequested`（`float delta`，通常是 ±0.02）：宿主调整当前媒体应用音量。
- `AppVolumeProvider`（`Func<float?>`）：返回 0..1 的音量，用于 tooltip 里的百分比；返回 `null` 则不显示。
- `SetMediaInfo(title, artist, BitmapImage cover, WidgetPlaybackStatus, WidgetPlaybackControls)`：
  切歌/播放状态变化时调用；`cover` 必须 `Freeze()` 过；无人播放时用 `SetMediaStopped()`。
- `WidgetPlaybackControls` 决定三个按钮的可点性与透明度（`All` / `None` / `PlayPauseOnly`，或自建）。
- `WidgetPlaybackStatus`：`Playing` 之外（`Paused` / `Stopped` / `Closed` / …）会显示暂停图标/暂停覆盖层。
- DPI：`_widgetHost.DpiScale = DeviceDpi / 96.0`。
- UI 线程：所有 WPF 调用在 UI 线程；跨线程喂数据用 `Dispatcher.BeginInvoke`。

---

## 6. 本机验证命令与结果

```bat
cd F:\DSH\workpace\ff-embed
dotnet build ff-embed.csproj            :: 类库
dotnet build host\HostApp.csproj        :: 验证宿主
dotnet run --project host -- --dry                  :: 构造后立即退出（冒烟测试）
dotnet run --project host -- --dry --cover          :: 带封面
dotnet run --project host -- --dry --visualizer     :: 带频谱
dotnet run --project host --                       :: 显示窗口（Ctrl+C 或关窗口退出）
dotnet run --project host -- --render --cover       :: 输出 host\host-preview.png 后退出
```

构建结果（见任务汇报）：两个工程均为 `已成功生成 / 0 个警告 / 0 个错误`；
`--dry` / `--dry --cover` / `--dry --visualizer` 均退出码 0；
`--render --cover` 生成的预览图确认封面、标题（含中文）、歌手、三个传输按钮都正常绘制。
