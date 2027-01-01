# FluentFlyout 源码改动（本地补丁）

源码位置：`F:\DSH\flu\FluentFlyout-master`（上游 unchihugo/FluentFlyout 2.15.0）
部署位置：`F:\任务栏切歌\`

## 改了什么

### 1. `FluentFlyoutWPF/ViewModels/UserSettings.cs`
在 `TaskbarWidgetPadding` 后面新增：

```csharp
[ObservableProperty]
[NotifyPropertyChangedFor(nameof(TaskbarWidgetCustomOffsetText))]
public partial int TaskbarWidgetCustomOffset { get; set; }

[XmlIgnore]
public string TaskbarWidgetCustomOffsetText
{
    get => TaskbarWidgetCustomOffset.ToString();
    set { if (int.TryParse(value, out int r)) TaskbarWidgetCustomOffset = r; }
}
```

### 2. `FluentFlyoutWPF/Windows/TaskbarWindow.xaml.cs`
- `PositionWidget()` 里托盘间距从 `-6` 收到 `-2`（贴得更紧）：
  ```csharp
  primaryPos += (int)trayOffset - physicalWidth - (isVertical ? 2 : 2);
  ```
- 末尾统一叠加自定义偏移（对所有位置模式生效）：
  ```csharp
  primaryPos += SettingsManager.Current.TaskbarWidgetManualPadding;
  // 自定义位置：正数往左挪，负数往右挤
  primaryPos += SettingsManager.Current.TaskbarWidgetCustomOffset;
  ```

### 3. `FluentFlyoutWPF/Pages/TaskbarWidgetPage.xaml`
「小组件位置」卡片里，`ComboBox` 外面包一层 `StackPanel`，追加：

```xml
<ui:TextBox Width="60" Margin="10,0,0,0" ClearButtonEnabled="False"
            Text="{Binding TaskbarWidgetCustomOffsetText, Mode=TwoWay}"
            ToolTip="自定义位置：正数往左挪，负数贴得更紧（0=紧贴托盘）" />
<TextBlock Text="px" FontSize="14" FontWeight="Regular" Margin="8,0,0,0" VerticalAlignment="Center" />
```

## 怎么重新编译并部署

```powershell
cd F:\DSH\flu\FluentFlyout-master\FluentFlyoutWPF
dotnet build FluentFlyout.csproj -c Release

$src = 'F:\DSH\flu\FluentFlyout-master\FluentFlyoutWPF\bin\Release\net10.0-windows10.0.22000.0'
$dst = 'F:\任务栏切歌'
Get-Process FluentFlyout -EA SilentlyContinue | ForEach-Object { $_.Kill() }
Copy-Item "$src\FluentFlyout.exe" $dst -Force
Copy-Item "$src\FluentFlyout.dll" $dst -Force
Start-Process "$dst\FluentFlyout.exe"
```

原始版本备份在 `F:\任务栏切歌\_原始备份_20261104_013216\`。

## 效果

- 小组件贴紧系统托盘左边（TrayNotifyWnd），中间不留缝
- 设置页「任务栏小组件 → 小组件位置」多出一个 px 输入框，写正数往左挪、负数往右挤
