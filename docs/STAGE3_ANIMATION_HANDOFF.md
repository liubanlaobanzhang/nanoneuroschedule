# NanoNeuro WorkBench · Stage 3 动画设计交接文档

> 面向接手 **Stage 3（动效与交互润色）** 的开发者 / Agent。  
> 基于当前 **`master`** 分支最新状态编写，完整覆盖架构现状、全页面动画接入点、WinUI 3 / Composition 避坑红线、分层实施路线与实机验收方式。

---

## 1. 项目现状与基线

| 维度 | 当前状态 |
| --- | --- |
| 目标分支 | **`master`**（已独立完成 Stage 1 UX + Stage 2「NanoNeuro Calm」UI） |
| 产品名称 | **NanoNeuro WorkBench**（内部命名空间与协议仍保持 `NanoNeuroSchedule` / `nanoneuro://`，不可破坏既有持久化与 Passkey） |
| 技术栈 | `.NET 10` (`net10.0-windows10.0.26100.0`) + **WinUI 3 (`Microsoft.WindowsAppSDK 1.6`)** + 自包含无打包部署 |
| 窗口与 DPI | 默认逻辑尺寸 **`1100×800` DIP**，通过 `WindowHelper.ResizeAndCenter` 调用 `GetDpiForWindow` 随显示器 DPI 自动缩放并钳位到工作区 94% |
| 设计系统 | `Themes/Colors.xaml`（Neuro Indigo 品牌色 + Ember 专注色 + `ThemeDictionaries`）+ `Themes/Styles.xaml` |
| 核心体验 | 悬浮式可展开 `LeftCompact` 侧栏、全局任意页面点击任务呼出右侧详情抽屉 (`TaskDetailDrawer`)、设置页实时明暗主题/字体快查/任务完成「叮~」音效 (`/music` 导入)、时间安排顶部 7 日条(过去标灰)+下方双栏拖放工作区、强制全屏任务切换 |

> **绝对前提**：`master` 与 `GeminiDesign` 分支完全隔离。Stage 3 只基于 `master` 演进，**禁止**从 `GeminiDesign` 复制或合并任何代码/资源。

---

## 2. 代码地图与具体动画接入点

### 2.1 窗口壳层与全局浮层：`MainWindow.xaml` / `MainWindow.xaml.cs`
- **页面切换（`ContentFrame`）**：当前仅用 `new EntranceNavigationTransitionInfo()`。可升级为根据导航索引方向使用 `SlideNavigationTransitionInfo`（上下/左右方向随 Tab 顺序）或抑制重复同页动画。
- **全局任务详情抽屉（`GlobalDetailOverlay` / `GlobalDetailDrawer`）**：
  - 当前：`Visibility="Collapsed" / "Visible"` 硬切。
  - 接入点：`OpenTaskDetail(Guid)` / `CloseTaskDetail()`。
  - 建议：背景遮罩 `Opacity` 淡入淡出（0 ↔ 1，180ms）+ `GlobalDetailDrawer`（`Controls/TaskDetailDrawer.xaml`）水平滑入/滑出（`Translation.X: 360 → 0`，`CubicBezierEasing` 或 Composition Spring），注意关闭动画结束后再将 `GlobalDetailOverlay.Visibility` 设为 `Collapsed`。
- **右下角浮动提示（`ToastHost` / `GlobalInfoBar`）**：
  - 接入点：`ShowBanner(...)` / `HideToast()`。
  - 建议：从底部或右侧轻滑入（`Translation.Y: 24 → 0` + `Opacity: 0 → 1`），4 秒后反向退场再 Collapse。
- **标题栏计时胶囊（`TitleTimerCapsuleButton`）**：
  - 接入点：`UpdateTimerCapsule()`。
  - 建议：进入运行时淡入缩放入场；运行态左侧计时图标或点可加轻呼吸脉冲（注意保持 `UpdateTitleBarPassthrough()` 同步点击区域）。
- **强制全屏沉浸层（`ForcedFullscreenOverlay`）**：
  - 接入点：`OnForcedFullscreenLockChanged(isLocked)`、`LockProgressRing`、`LockSwitchTaskButton` / `LockFocusTaskFlyout`。
  - 建议：锁定切换时覆盖层整体缩放淡入（`Scale 1.03 → 1.0` + `Opacity 0 → 1`）；倒计时运行态为 `LockProgressRing` 增加柔和光晕呼吸或每秒数值平滑微动。

### 2.2 基础样式与通用组件：`Themes/Styles.xaml`、`Helpers/TaskRowFactory.cs`、`Helpers/Ui.cs`
- **按钮与胶囊（`GhostButtonStyle`、`ChipButtonStyle`、`RoundAccentButtonStyle`）**：
  - `GhostButtonStyle` 已内置 `HoverLayer` Border。可直接为 `HoverLayer` / `ContentPresenter` 补充 `BackgroundTransition` / `OpacityTransition` 或在 `PointerPressed`/`PointerReleased` 增加微缩放（`0.97 ↔ 1.0`）。
- **圆形核销框（`RoundCheckBoxStyle`、`SmallRoundCheckBoxStyle`）**：
  - 接入点：`CircleBorder`、`CheckGlyph`。
  - 建议：勾选瞬间给 `CircleBorder` 一次轻弹跳（`Scale 1.0 → 1.16 → 1.0`，Spring）及 `CheckGlyph` 缩放出现。**必须注意第 3.5 节的重建冲突问题**。
- **通用任务行（`TaskRowFactory.BuildRow`）**：
  - 当前：悬停直接改 `hoverActions.Opacity = 1` 与 `starBtn.Opacity = 1`。
  - 接入点：`hoverActions.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(140) }`；以及列表首次出现或新增任务插入时的逐行交错进场（Staggered Entrance）。

### 2.3 五大页面
1. **项目清单 (`Views/TasksPage.xaml` / `.cs`)**：
   - `QuickAddChipsRow`：当前焦点触发 `Visibility = Visible` 硬展开，适合加高度/透明度展开过渡。
   - `AddCollapsibleGroup`：分组折叠/展开箭头 `chevron` 可绕中心旋转 `0° ↔ 90°`（`RotationTransition`），组内列表展开滑落。
2. **时间安排 (`Views/SchedulePage.xaml` / `.cs`)**：
   - `WeekStripGrid`（顶部 7 日方块）：选中边框高亮与过去日置灰切换可加 `BrushTransition` / `OpacityTransition`；拖放悬停（`DragOver` / `Drop`）加轻微放大落位反馈；翻周（`PrevWeekButton_Click` / `NextWeekButton_Click`）可做横向轻滑动。
   - `SelectedDayProgressBar`：完成比例变化平滑过渡。
   - `AgendaTasksPanel` & `BacklogTasksPanel`：单日/整周切换、`BacklogRailBorder` 折叠展开加宽度/透明过渡。
3. **Deadline 展示 (`Views/DeadlinePage.xaml` / `.cs`)**：
   - `DeadlineBarsPanel` 内每条甘特条（`RenderBar` 生成的 `bar` Border）：加载/切周/切换 `1周|2周` 时从左向右宽度展开动画（`Scale.X: 0 → 1`，`CenterPoint = (0, height/2)`）；`rowHost` 悬停遮罩与专注按钮加 `ScalarTransition`；`NowLine` 可加微弱呼吸。
4. **专注模式 (`Views/FocusPage.xaml` / `.cs`)**：
   - `TimerProgressRing` + 居中倒计时：开始专注时 `StartPauseButton` 微弹、进度环平滑插值；`PomodoroDotsPanel` 新增完成番茄圆点时弹入；阶段切换（专注/短休/长休）胶囊指示过渡。
5. **置顶小窗 (`Views/MiniTimerWindow.xaml` / `.cs`) & 设置页 (`Views/SettingsUriPage.xaml` / `.cs`)**：
   - `MiniTimerWindow` 按钮悬停反馈与紧凑进度环；设置页各卡片交错入场或 `PasskeyResultText`/`PinResultText` 提示淡入。

---

## 3. WinUI 3 / Composition 动画架构约束与避坑指南（必读）

### 3.1 实时主题切换约束（极易踩坑）
设置页支持随时在「跟随系统 / 浅色 / 深色」之间切换（修改 `RootContainer.RequestedTheme`）：
- **禁止**在 C# 中用 `Application.Current.Resources["XxxBrush"]` 取画刷或固定颜色写进动画关键帧。
- 若使用 `CompositionColorBrush` / `ColorKeyFrameAnimation`：必须在元素的 `ActualThemeChanged` 事件中重新解析当前主题下的颜色并更新画刷。
- 普通背景/边框过渡优先使用 XAML `Border.BackgroundTransition = new BrushTransition()` + `Style` 切换，WinUI 3 会自动按元素当前实际主题解析 `{ThemeResource}`。

### 3.2 自定义字体注入约束（`FontHelper`）
`MainWindow` 在加载与每次 `ContentFrame.Navigated` 后都会调用 `FontHelper.ApplyFontToTree(...)` 遍历视觉树设置自定义字体：
- 不要随意移除或改动 `FontIcon` 类型（`FontHelper` 显式跳过了 `FontIcon` 以保护图标字形）。
- 需要保持等宽字体的文本/输入框必须保留 `Tag="MonoFont"`（如 `SettingsUriPage` 中的 URI 与路径控件）。
- 新建动画辅助控件若承载图标，请继续使用 `FontIcon` 而非普通 `TextBlock`。

### 3.3 XAML 编译器与 `Style` Setter 禁忌
- **`ThemeDictionaries` 必须位于 `ResourceDictionary` 顶部**（已验证 WinAppSDK 1.6 XAML 编译器在 `<Color>` 之后出现 `<ThemeDictionaries>` 会静默退出码 1）。
- **绝对不要**在 `Style` 的 `Setter` 中放入不可共享对象（如 `Transform`、`ThemeShadow`、`Storyboard`、`ScalarTransition`），否则多个控件复用样式会直接导致运行时 XAML 崩溃。动效过渡对象（`OpacityTransition`、`Vector3Transition`、`RotationTransition`）应在具体实例或工厂方法（如 `TaskRowFactory`）内 `new` 后赋值。
- 优先使用 **UIElement 内置隐式动画**（`OpacityTransition`、`Vector3Transition`、`Scale` + `CenterPoint`、`ImplicitShowAnimations` / `ImplicitHideAnimations`）和 **Composition API**（`ElementCompositionPreview.GetElementVisual(fe)` + `Compositor` Spring 动画），避免在 `Children.Clear()` 频繁重建的容器上使用重量级 XAML `Storyboard`。

### 3.4 无障碍动效开关遵循
遵循 Windows 系统「显示动画」设置：
```csharp
var uiSettings = new Windows.UI.ViewManagement.UISettings();
bool animationsEnabled = uiSettings.AnimationsEnabled;
```
当 `animationsEnabled == false` 时，应跳过滑入/弹跳/交错动画，直接切换状态。

### 3.5 `DataChanged` 全量重建与动画冲突（关键架构痛点）
当前 `TasksPage`、`SchedulePage`、`DeadlinePage` 在勾选完成、星标、增删、改期时，都会触发 `DataService.Save()` → `DataChanged` → 清空并重建 `Children.Clear()`：
- **后果**：如果直接对 `CheckBox` 点击触发 250ms 完成弹跳/删除线动画，紧接着发生的同步 `Children.Clear()` 会立刻把刚播放 1 帧的控件销毁掉，导致动画完全看不见。
- **推荐解法（三选一，按场景）**：
  1. **勾选微延迟**：点击勾选框后先在本地立即播放 180–220ms 弹跳/对勾动画，通过 `DispatcherQueueTimer` 延迟后再调用 `DataService.ToggleTaskCompleted(...)`（或只针对勾选完成态延迟提交，注意防连点重复触发）。
  2. **增量 Diff 刷新 / 稳定 Key 复用**：在 `TasksPage` / `SchedulePage` 按 `task.Id` 缓存行控件引用，仅局部更新属性与重排顺序，不销毁未删除元素（配合 `StackPanel.ChildrenTransitions` 效果极佳）。
  3. **仅在页面首次加载 / 切视图 / 切周时播放入场动画**，避免 `DataChanged` 刷新时反复整页闪烁重播。

### 3.6 高频计时刷新不干扰用户交互
`FocusTimerService` 在计时运行期间**每秒触发一次 `StateChanged`**。`FocusPage`、`MainWindow` 锁屏层与 `MiniTimerWindow` 会全量刷新文字和进度值：
- 任何附加在 `FocusPage` / 锁屏层的动画，**严禁**挂在 `StateChanged` 回调里重复创建或重置（否则每秒抽搐一次）。
- 倒计时数字、进度环、`FocusTaskCombo` 等应保持「只更新属性」；如要做数字滚动动画，仅在 `FormattedRemaining` 文本实际变化时触发。

### 3.7 产品与仓库红线（切勿回退）
- **极简文案**：严禁重新加入解释性/引导性长句及带 `·` 后缀的副标题文案。
- **日期对齐**：Tab 2（时间安排）与 Tab 4（Deadline）的日期区间必须保持在切换时间按钮的**左侧**。
- **全页详情**：任意选项卡点击任务行都必须仍能呼出全局 `TaskDetailDrawer`。
- **仓库卫生**：仓库根目录的 `vle-enhancer.user.js` 与本项目无关，**切勿修改或 `git add` 提交**。

---

## 4. 推荐 Stage 3 实施路线

| 优先级 | 范围 | 核心动画点 |
| --- | --- | --- |
| **P0** | 全局抽屉 & 通知 & 锁屏 | `GlobalDetailDrawer` 滑入滑出 + 遮罩淡入淡出；`ToastHost` 滑入退场；`ForcedFullscreenOverlay` 进出场过渡 |
| **P0** | 交互微反馈 | `TaskRowFactory` 悬停按钮 `OpacityTransition`；`RoundCheckBoxStyle` 勾选弹跳（解决 `DataChanged` 立即重建冲突）；按钮按下微缩放 |
| **P1** | 任务列表 & 看板 | `TasksPage` 分组折叠箭头旋转 + `QuickAddChipsRow` 展开过渡；`SchedulePage` 切周/拖放落位微反馈；`DeadlinePage` 甘特条左向右展开 |
| **P2** | 专注舞台 & 打磨 | `FocusPage` / `LockProgressRing` 平滑进度与启动脉动、番茄点阵弹入；`UISettings.AnimationsEnabled` 全面降级兼容 |

---

## 5. 构建、日志与实机验证方式

1. **构建前先清占用**：如果后台有运行中的实例会锁住 `NanoNeuroSchedule.exe` 导致 `MSB3021`，构建前执行：
   ```powershell
   Stop-Process -Name NanoNeuroSchedule -Force -ErrorAction SilentlyContinue
   dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64
   ```
   *(注：若在受限沙箱环境下执行 `dotnet`，会因无法写 `%USERPROFILE%\.dotnet` / 读注册表而崩溃，需带完整权限运行。)*
2. **启动日志**：运行目录下的 `nanoneuro_startup.log` 记录未捕获异常；正常验证后应为空或无异常。
3. **DPI 感知截图验收**：当前开发机缩放为 175%（`1100×800` DIP = `1925×1400` 物理像素）。脚本截图前务必先调用 `user32.dll` `SetProcessDpiAwarenessContext((IntPtr)(-4))`，再 `GetWindowRect` + `PrintWindow(..., 2)`，才能完整截取无裁剪窗口。
4. **URI 冒烟路由**：可用 `NanoNeuroSchedule.exe` 传入以下参数逐页拉起验证：
   - `nanoneuro://tasks`
   - `nanoneuro://schedule`
   - `nanoneuro://deadline`
   - `nanoneuro://focus?topmost=true`
   - `nanoneuro://focus?fullscreen=true&autostart=true`
   - `nanoneuro://settings`
