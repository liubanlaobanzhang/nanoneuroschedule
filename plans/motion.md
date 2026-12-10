# NanoNeuro WorkBench 动效与过渡说明 (`motion.md`)

本文档记录当前项目中**已实现并实测生效**的全部 UI 动画、过渡效果与微交互（Stage 3 · Fluent Calm 体系）。

> 状态：已逐条对照《动效与交互规范（定稿）》验收并修复。修复前大量动效实际未生效，根因与解法见「二、关键实现约束」。

---

## 一、设计原则

1. **克制流畅（Fluent Calm）**：主交互时长 `120–220ms`（抽屉 / 翻周等既有动效保留 `240–280ms`），曲线以 `ExponentialEase(EaseOut, Exponent=4.5)` 与 `CubicEase` 为主，避免生硬跳变与机械匀速。
2. **合成属性优先、不重排**：统一驱动 `Opacity`、`CompositeTransform`（`ScaleX/Y`、`TranslateX/Y`、`Rotation`）与 `BrushTransition` / `OpacityTransition`，不触发布局重排，也不混用 WinUI 3 `ScaleTransition` / `GetElementVisual`。唯一例外是「待排期」栏的宽度收展（`Width` + `EnableDependentAnimation`），因为该面板本身必须改变占位宽度。
3. **可中断与防错位（Token + 实时起点 + 加载后启动）**：每次打断运行中的 `Storyboard` 先读取当前实时值作为 `From`，并递增 Token；`Completed` 时校验 Token 后才提交目标基值。刚插入 / 刚导航的未加载元素延迟到 `Loaded` 或下一渲染帧再 `Begin()`，避免首帧丢帧。
4. **高频 Tick 不干扰交互**：`FocusTimerService` 每秒触发 `StateChanged`，呼吸类动效通过 `_isTimerIconBreathing` 之类的状态位去抖，**绝不随每秒 Tick 重建 Storyboard**。
5. **音画同步**：任务勾选的缩放/淡出立即触发，提示音后台非阻塞播放，动画结束后（250ms）才提交归档。
6. **动效总开关**：`Ui.AnimationsEnabled` = Windows 系统「显示动画」(`UISettings.AnimationsEnabled`) **且** 设置页「界面动效」(`AppDataStore.AnimationsEnabled`)。关闭时所有入口直接落到终态。

---

## 二、关键实现约束（WinUI 3 避坑）

### 2.1 `RenderTransform` 永远不为 `null`（本次修复的核心 Bug）

WinUI 3 的 `UIElement.RenderTransform` 默认返回一个 **单位 `MatrixTransform`** 实例，而不是 UWP 时代的 `null`。旧实现用

```csharp
if (element.RenderTransform is not null) return null;   // 永远命中
```

作为「不要覆盖调用方自定义变换」的保护，结果 `EnsureCompositeTransform` **永远返回 null**，导致所有以 `RenderTransform` 子属性为目标的 Storyboard 静默失效：

- 滑入 / 滑出只剩下 `Opacity` 淡入淡出（位移丢失）
- 按压微缩、弹入（PopIn）、箭头旋转、甘特条 `ScaleX` 展开全部不执行

修复方式（`MotionHelper.EnsureCompositeTransform`）：

1. 已是 `CompositeTransform` → 直接复用；
2. 是**单位 `MatrixTransform`**（WinUI 默认值）→ 替换为 `CompositeTransform`；
3. 是其它自定义变换（如 XAML 里声明的 `TranslateTransform`）→ 返回 `null`，由调用方继续驱动原变换；
4. 赋值前 `try/catch`：若控件带隐式 `ScaleTransition`（WinUI 会抛 `UnauthorizedAccessException`），先释放 `ScaleTransition` / `TranslationTransition` / `RotationTransition` 再重试，避免异常冒泡到 `App.UnhandledException`。

> 实测（临时探针，已移除）：修复前 `ScaleX` 恒为 1、`TranslateY` 恒为 0；修复后按压 `1 → 0.9158 → 0.9`、滑入 `18 → 2.98 → 0`，确认动效真实运行。

### 2.2 悬停过渡必须在模板应用后注入

`BackgroundTransition` 要挂在模板内的 `ContentPresenter` / `HoverLayer` / `LayoutRoot` 上。动态创建的按钮在构造时还没有模板子节点，因此 `AttachPressFeedback` 现在同时调用 `AttachHoverTransition`：元素已加载则立即注入，否则挂 `Loaded` 一次性注入。这样任务行、甘特行、待排期卡里后建的图标键也具备 120ms 悬停底色过渡。

### 2.3 全量重建与动画的冲突

`DataChanged` 会清空并重建列表。勾选完成的反馈因此采用「先播 250ms、再提交数据」的顺序（`TaskCompletionAnimator`），保证弹跳 / 淡出看得见；普通编辑与标星不播放入场动画，避免整页闪烁。

---

## 三、动效总览

| 编号 | 动效名称 | 触发时机 | 动画对象与属性 | 时长 & 缓动 | 代码位置 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| M1 | 方向性页面切换 | 切换左侧主导航 Tab / 冷启动首屏 | 新页面 `CompositeTransform.TranslateY` (`±18 → 0`) + `Opacity` (`0.35 → 1`)，`Loaded` 后触发<br>冷启动首屏：`Y 14 → 0` + `Opacity 0 → 1`（在 `RootContainer.Loaded` 中触发，确保页面已实现） | `180ms` `ExponentialEase(4.5)`<br>首屏 `240ms` | `MainWindow.xaml.cs` → `NavigateFrameTo` |
| M2 | 任务详情抽屉滑入 | 点击任务行 / 逾期胶囊 / URI | `GlobalDetailSlideTransform.X` (`380 → 0`)<br>`GlobalDetailScrim.Opacity` (`0 → 1`) | `280ms` `ExponentialEase(5)`<br>遮罩 `200ms` `CubicEase` | `MainWindow.xaml(.cs)` → `OpenTaskDetail` |
| M3 | 任务详情抽屉收回 | 关闭按钮 / 空白遮罩 / `Esc` / 切 Tab / 触发锁屏 | `X` (`当前 → 380`)<br>`Scrim.Opacity` (`当前 → 0`) | `240ms` `CubicEase(InOut)`<br>遮罩 `200ms` | `MainWindow.xaml.cs` → `CloseTaskDetail` |
| M4 | 完成任务勾选反馈 | 勾选圆形复选框（清单 / 日程 / Deadline / 详情） | `CheckBox.ScaleX/Y` (`0.84 → 1.16 → 1.0`)<br>行 `Opacity` (`1 → 0.62`) + 删除线 | 弹性 `110 / 240ms` `QuadraticEase`<br>行淡出 `220ms`，`250ms` 后提交 | `Helpers/TaskCompletionAnimator.cs` |
| M5 | 全站悬停与按压触感 | 悬停 / 左键按压按钮、胶囊、导航行、圆形主控键、任务行、7 日块、待排期卡、甘特行、专注任务卡、文件夹头 | `BackgroundTransition` (`120ms`，注入模板 `ContentPresenter`/`HoverLayer`/`LayoutRoot`)、`OpacityTransition` (`140ms`)<br>`CompositeTransform.ScaleX/Y` (`0.97` 按钮 / `0.99` 卡片 / `0.94` 图标键 / `0.98` 导航行) | 按下 `80ms`、松开 `160ms` `CubicEase` | `Helpers/MotionHelper.cs`<br>`Themes/Styles.xaml`<br>`Helpers/TaskRowFactory.cs` |
| M6 | Toast / 标题栏胶囊 / 锁屏层 / PIN 抖动 | 弹出或关闭通知、DDL 与计时胶囊出现隐藏、进入退出全屏锁、输错 PIN | Toast `ToastSlideTransform.Y` (`20 ↔ 0`) + `Opacity`，拦截 `InfoBar.Closing` 保证手动关闭也反向退场<br>胶囊 `Y -4` + `Scale 0.94` 微缩进出场，完成后同步点击穿透区域<br>锁屏层 `Scale 1.03 ↔ 1.0` + `Opacity`，退场后才退出系统全屏<br>PIN `PinShakeTransform.X` (`0 → -9 → 9 → -6 → 6 → -3 → 0`) | Toast `200 / 160ms`<br>胶囊 `160 / 140ms`<br>锁屏 `220 / 180ms`<br>PIN `280ms` | `MainWindow.xaml.cs`<br>`Controls/PinCodeInput.xaml.cs` |
| M7 | 项目清单：切视图、原地折叠、新增入场 | 切换智能视图 / 列表 / 排序、折叠分组与「已完成」、聚焦 QuickAdd、提交新任务 | 切视图 `TaskListPanel` 上浮淡入 (`12px`)<br>折叠：箭头 `Rotation 0° ↔ 90°` + 内容原地展开 / 收起（收起完成后再 `Collapsed`，不整页重建）<br>QuickAdd `8px`、新任务 `-10px` 定向滑入 | 切视图 `170ms`<br>折叠 `160 / 150 / 140ms`<br>新任务 `190ms` | `Views/TasksPage.xaml.cs` |
| M8 | 时间安排：选中框、翻周、模式切换、待排期栏 | 点击 7 日块、翻周、拖拽悬停 / 落位、单日 ↔ 整周、收展待排期、收展前日未完成、完成进度变化 | 7 日块**悬停上浮 `TranslateY 0 ↔ -2`（不再叠加半透明白色遮罩）**<br>7 日选中框 `X` 滑动 + 周翻页横向滑动 (`48px`)<br>单日 ↔ 整周 `AgendaSlideTransform.X/Y` 淡滑<br>**待排期栏 `Width 0 ↔ 280` + `X 28 ↔ 0` + `Opacity` 联动收展**（`Clip` 防溢出）<br>前日未完成箭头 `0° ↔ 90°` + 展开 / 收起<br>拖拽悬停 `Scale 1.03`、落位回弹 `1.03 → 1.0`<br>进度条 `Value` 连续插值 | 悬停上浮 `120 / 160ms`<br>选中 `240ms` / 翻周 `260ms`<br>模式切换 `180ms`<br>待排期 `200ms`（收起 `170ms`）<br>进度条 `220ms` | `Views/SchedulePage.xaml(.cs)` |
| M9 | Deadline：翻页、时间轴伸缩、红点呼吸 | 翻周、**首次加载 / 重入 / 切筛选与窄行**、**切 `1 周 ↔ 2 周`**、当前时间红点 | `WeekHeaderGrid` / `DeadlineBarsPanel` 横向滑动<br>**任务条逐行展开**：甘特条 `CompositeTransform.ScaleX` (`0.04 → 1.0`，原点 `(0,0.5)`)，从上到下每条错开 `100ms`；每条展开结束后，对应任务文字（条内标题或窄条外置标题）与截止旗标执行 `PlayShrinkFadeIn`（`Scale 1.06 → 1.0` + `Opacity 0 → 1`，`400ms`）<br>**切 `1周 ↔ 2周`：只动水平时间轴** `ScaleX`（新密度/旧密度比值，钳制在 `0.66–1.5`；原点 `(0,0.5)`），`ScaleY` 恒为 1，卡片 `Clip` 防止溢出——不是整块视图等比缩放，也不重放逐行展开<br>`NowDot.Opacity` 循环呼吸 (`1 ↔ 0.35`) | 翻页 `260ms`<br>甘特条 `220ms` `ExponentialEase(4.5)`（间距 `100ms`）<br>任务文字 `400ms` `CubicEase`<br>轴伸缩 `240ms` `ExponentialEase(4.5)`<br>呼吸 `1100ms` `SineEase` | `Views/DeadlinePage.xaml(.cs)`<br>`Helpers/MotionHelper.cs` |
| M10 | 专注模式：双滑块胶囊、无马赛克启停、分段进度与全屏同步 | 切换模式（番茄 ↔ 方案）/ 阶段（专注 ↔ 短休 ↔ 长休）、启停、重置、切预设 / 切板块 / 切倒计时视角、完成番茄 | `ModeSelectionPill` 与 `PhaseSelectionPill` 共用实时可打断滑动（统一 `SemiBold` 消抖、禁用激活态灰色悬停层，过渡期保持常规前景色，落位后再切 active）；切模式交叉淡滑 (`±16px`)<br>`PlayPopIn` 首帧前保持 `Scale = 1.0` 原生光栅化（消除图标放大马赛克）：启停图标 `PlayIconSwap` (`0.78 → 1.08 → 1.0`)、番茄点 `0.55 → 1.22 → 1.0`<br>重置图标 `PlaySpinOnce(360°)`、倒计时/副标题轻淡滑、进度环 `Value` 连续插值；`SegmentedPlanProgressBar` 宽度与激活环平滑过渡；强制全屏锁屏层同步上述反馈 | 胶囊 `220ms` `ExponentialEase`<br>图标 `180ms` / 番茄点 `260ms`<br>重置旋转 `320ms`<br>进度条 `220ms` | `Views/FocusPage.xaml(.cs)`<br>`Controls/SegmentedPlanProgressBar.xaml.cs`<br>`Helpers/MotionHelper.cs`<br>`MainWindow.xaml.cs` |
| M11 | 托盘菜单与置顶小窗 | 右键托盘图标、小窗切模式/启停/切板块/切视角 | 托盘 `MenuSlideTransform.Y` (`6 → 0`) + `Opacity`<br>小窗：按钮 `Scale` 按压 + `120ms` 悬停底色、切模式淡滑、启停图标 `PlayIconSwap`、方案板块/视角轻淡滑、分段进度条平滑过渡 | 托盘 `120ms` `CubicEase`<br>小窗 `140–180ms` | `Views/TrayMenuWindow.xaml.cs`<br>`Views/MiniTimerWindow.xaml.cs` |

---

## 四、动效总开关

| 层级 | 存储 / 来源 | 说明 |
| :--- | :--- | :--- |
| 系统 | `UISettings.AnimationsEnabled` | Windows「辅助功能 → 视觉效果 → 动画效果」 |
| 应用 | `AppDataStore.AnimationsEnabled`（默认 `true`） | 设置 → 外观 →「界面动效」独立开关 |
| 合成 | `Ui.AnimationsEnabled` | 二者取「与」，任一侧关闭即整体降级为瞬时切换 |

开关切换后 `MainWindow.SyncMotionPreference()` 会重启标题栏呼吸并重新注入按压 / 悬停反馈；后续所有 `MotionHelper` 入口都会读取最新值。

---

## 五、验收清单（实测）

| 项目 | 验证方式 | 结果 |
| :--- | :--- | :--- |
| 按压缩放真实执行 | 探针读取 `CompositeTransform.ScaleX` | `1 → 0.9158 → 0.9` ✅ |
| 滑入位移真实执行 | 探针读取 `CompositeTransform.TranslateY` | `18 → 2.98 → 0` ✅ |
| 待排期栏平滑收展 | 探针读取 `BacklogRailBorder.Width / Opacity` | 收起 `280 → 275.1 → Collapsed`；展开 `0 → 233.5 → 280` ✅ |
| 7 日选中框滑动 | 探针读取 `WeekSelectionTransform.X` | 连续插值后落到目标列 ✅ |
| 全页面冒烟 | `nanoneuro://` 路由遍历四个页面 | 无 `App.UnhandledException`，窗口持续 `Responding` ✅ |

> 回归提示：构建前若后台仍有 `NanoNeuroSchedule.exe` 会锁住输出文件导致 `MSB3021`，先 `Stop-Process -Name NanoNeuroSchedule -Force`。
