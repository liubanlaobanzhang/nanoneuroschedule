# NanoNeuroSchedule · Stage 2 UI 独立重设计实施计划（master 分支）

> 执行者：Gemini（接手实现）  
> 规划者：Antigravity (Claude Opus)  
> 日期：2026-12-01  
> 目标分支：**master**

---

## 0. 背景与硬性约束

1. master 当前只有 Stage 1 UX 骨架（`2b0cff8`、`e6a3772`）：功能齐全，但界面全是原生基础控件 + 代码里硬编码颜色（`Colors.DodgerBlue`、`Colors.IndianRed` 等）+ emoji 图标。
2. **不能引入 `GeminiDesign` 分支的任何内容**（不 merge、不 cherry-pick、不复制其中的 `Themes/Tokens.xaml`、`Themes/Controls.xaml`、图标资源和页面代码）。本计划是一套**独立的设计语言**，请严格按本文实现。
3. **不改业务逻辑**：`Services/*`（DataService、FocusTimerService、SecurityAuthService、TrayIconService、UriNavigationService）的行为和 URI 协议保持不变。只允许下文「模型/服务小改动」列出的增量修改。
4. 所有页面原有功能都必须保留（见每页的「功能保留清单」），只换表现层。
5. 每完成一个阶段都要能编译通过（见第 9 节构建说明）。

### 已完成
- ✅ `src/NanoNeuroSchedule/Themes/Colors.xaml` 已创建（品牌色 + 语义色 ThemeDictionaries），**尚未**合并进 `App.xaml`，也还没有加到 csproj（WinUI 项目 XAML 默认作为 Page 自动包含，一般不需要手动加）。

---

## 1. 设计语言：「NanoNeuro Calm」

| 维度 | 规范 |
| --- | --- |
| 品牌色 | **Neuro Indigo**，通过覆盖 `SystemAccentColor` / `Dark1-3` / `Light1-3` 注入（Tailwind indigo 色阶，已写进 Colors.xaml）。所有 Accent 控件自动跟随品牌色。 |
| 专注色 | **Ember**（`FocusBrush`：浅色 `#E5533D`，深色 `#FF7A5F`），只用在专注 / 番茄钟相关元素上。 |
| 状态色 | 文字/图标用系统 `SystemFillColorSuccessBrush` / `SystemFillColorCautionBrush` / `SystemFillColorCriticalBrush`；甘特条背景用自定义 `BarActiveBrush` / `BarSoonBrush` / `BarOverdueBrush` / `BarDoneBrush`（白字，对比度够）。 |
| 星标 | `StarBrush`（琥珀色）。 |
| 材质 | 主窗口 `MicaBackdrop`；置顶小窗 `DesktopAcrylicBackdrop`；强制全屏覆盖层使用 `ImmersiveNightBrush` 深色渐变并强制 `RequestedTheme="Dark"`。 |
| 圆角 | 控件 4、卡片 8、日期块 12、胶囊 999（chip / 圆形按钮）。 |
| 间距 | 页面内边距 `24,16,24,16`；卡片内边距 16；行间距 6–8；区块间距 16–24。 |
| 字体 | 标题 `Segoe UI Variable Display` SemiBold 28；区块标题 BodyStrong；元信息 Caption 12 + `TextFillColorSecondaryBrush`。 |
| 图标 | 全部换成 `FontIcon` + `{ThemeResource SymbolThemeFontFamily}`（Segoe Fluent Icons），**移除所有 emoji**（🍅📅🗓☀∞✓☰★☆ 等）。常用字形见第 8 节。 |
| 列表色 | 每个自定义列表有一个色点，8 色调色板（见 3.2）。 |

### 1.1 主题切换的关键技术约束（必须遵守）
设置页要支持「跟随系统 / 浅色 / 深色」实时切换，实现方式是设置窗口根元素 `FrameworkElement.RequestedTheme`。因此：
- **代码中动态构建的元素禁止** `Application.Current.Resources["XxxBrush"]` 直接取主题画刷（只会拿到应用级主题，切换后颜色错误）。现有代码里 `(Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"]` 全部要替换。
- 正确做法：在 `Themes/Styles.xaml` 定义带 `{ThemeResource ...}` setter 的 `Style`，代码里只做 `element.Style = (Style)Application.Current.Resources["TaskRowStyle"]`（Style 本身不随主题变，其 ThemeResource setter 会按元素实际主题解析）。
- 列表 8 色调色板是主题无关的常量色，可以在 C# 里直接 `new SolidColorBrush(color)`。

---

## 2. 阶段一：设计系统（Themes）

### 2.1 `App.xaml` 合并资源
```xml
<XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />
<ResourceDictionary Source="ms-appx:///Themes/Colors.xaml" />
<ResourceDictionary Source="ms-appx:///Themes/Styles.xaml" />
```

### 2.2 新建 `Themes/Styles.xaml`
需要的样式（Key 名请保持一致，后续步骤会引用）：

**Button**
- `GhostButtonStyle`：自定义模板。根 `Grid`（Background/CornerRadius/Border 走 TemplateBinding）+ 一个叠加层 `Border x:Name="HoverLayer"` + `ContentPresenter`。VisualStates：PointerOver → HoverLayer=`SubtleFillColorSecondaryBrush`；Pressed → `SubtleFillColorTertiaryBrush` 且内容 Opacity 0.8；Disabled → 内容 Opacity 0.4。默认 Background Transparent、BorderThickness 0、Padding `8,6`、HorizontalContentAlignment Stretch、CornerRadius 4。（叠加层设计保证代码里给按钮设置「选中背景」后 hover 仍有反馈。）
- `NavRowButtonStyle`（BasedOn Ghost）：MinHeight 36，Padding `10,0`。
- `NavRowSelectedButtonStyle`（BasedOn NavRow）：Background=`SubtleFillColorSecondaryBrush`。
- `IconButtonStyle`（BasedOn Ghost）：32×32、Padding 0、内容居中。
- `ChipButtonStyle`（BasedOn `DefaultButtonStyle`）：CornerRadius 14、Padding `10,4`、FontSize 12、MinHeight 28。
- `ChipAccentButtonStyle`（BasedOn `AccentButtonStyle`）：同上尺寸，用于“已选中”的 chip / 分段控件选中段。
- `RoundAccentButtonStyle`（BasedOn `AccentButtonStyle`）：64×64、CornerRadius 32、Padding 0。
- `RoundSubtleButtonStyle`（BasedOn `DefaultButtonStyle`）：44×44、CornerRadius 22、Padding 0。

**CheckBox**
- `RoundCheckBoxStyle`（BasedOn `DefaultCheckBoxStyle`）：CornerRadius 10、MinWidth 0、Padding 0（WinUI 3 CheckBox 模板的 `NormalRectangle` 绑定了 CornerRadius，设成 10 即为圆形 To-Do 风格勾选框）。
- `SmallRoundCheckBoxStyle`：同上 + `RenderTransform` 缩放 0.8 或 MinHeight 24，用于日期块内迷你任务。

**Border**
- `CardStyle`：Background `CardBackgroundFillColorDefaultBrush`，BorderBrush `CardStrokeColorDefaultBrush`，1px，CornerRadius 8，Padding 16。
- `TaskRowStyle`：同卡片配色，CornerRadius 6，Padding `12,8`，MinHeight 52。
- `TaskRowSelectedStyle`：Background `BrandSubtleBrush`，BorderBrush `AccentFillColorDefaultBrush`。
- `DayCardStyle` / `DayCardSelectedStyle`（BrandSubtle 背景 + Accent 2px 描边）/ `DayCardWeekendStyle`（叠加 `WeekendShadeBrush`），CornerRadius 12，Padding 12。
- `TodayBadgeStyle`：Accent 填充圆（28×28，CornerRadius 14）。
- `BarActiveStyle` / `BarSoonStyle` / `BarOverdueStyle` / `BarDoneStyle`：对应 Bar*Brush，CornerRadius 6，Height 26。
- `NowLineStyle`：Background `NowLineBrush`，Width 2。
- `WeekendShadeStyle`：Background `WeekendShadeBrush`。
- `NavIndicatorStyle`：Accent 填充，Width 3，Height 16，CornerRadius 2。
- `DividerStyle`：Height 1，Background `DividerStrokeColorDefaultBrush`。
- `ChipBorderStyle`：`SubtleFillColorSecondaryBrush` 背景，CornerRadius 10，Padding `8,2`。
- `ToastStyle`：卡片配色 + 阴影（`Translation="0,0,16"` + `ThemeShadow`），CornerRadius 8。

**TextBlock**
- `PageTitleStyle`（Display 字体 28 SemiBold）、`PageCaptionStyle`（Secondary）。
- `SectionLabelStyle`（13 SemiBold Secondary，Margin `0,16,0,8`）。
- `TaskTitleStyle`（14，单行省略）、`TaskTitleDoneStyle`（Secondary + `TextDecorations=Strikethrough`）。
- `MetaTextStyle`（12 Secondary）、`MetaAccentTextStyle`（`AccentTextFillColorPrimaryBrush`）、`MetaWarningTextStyle`（Caution）、`MetaDangerTextStyle`（Critical）、`MetaSuccessTextStyle`。
- `CountTextStyle`（12 Tertiary，右对齐）、`BarTextStyle`（12，`TextOnAccentFillColorPrimaryBrush`，省略）、`EmptyStateTextStyle`。

**FontIcon**
- `IconSecondaryStyle`、`IconAccentStyle`、`IconFocusStyle`、`IconStarStyle`、`IconWarningStyle`、`IconDangerStyle`、`IconSuccessStyle`（只设 Foreground + FontSize 14/16）。

### 2.3 新建 `Helpers/Ui.cs`（代码构建 UI 的工具类）
- `Style S(string key)` → `(Style)Application.Current.Resources[key]`
- `FontIcon Icon(string glyph, string? styleKey = null, double size = 14)`
- `StackPanel IconText(string glyph, string text, string textStyleKey, string iconStyleKey)`（图标 + 文本的元信息片段）
- `CheckBox RoundCheck(bool isChecked, Action<bool> onToggle, bool small = false)`
- `Button IconButton(string glyph, string tooltip, Action onClick)`
- `Border Dot(Color c, double size = 10)`
- `static readonly Color[] FolderPalette` + `Color FolderColor(FolderItem f)`（见 3.2）
- `string WeekdayCn(DayOfWeek)`、`string RelativeDateText(DateTimeOffset)`（今天 / 明天 / 周三 / 12月5日）
- `string DeadlineUrgency(TaskItem)` → `"done" | "overdue" | "soon"(24h 内) | "normal"`，供任务行、时间轴、甘特条统一着色

---

## 3. 阶段二：模型 / 服务小改动（仅此几项）

### 3.1 `AppDataStore` 新增
```csharp
public string AppTheme { get; set; } = "Default"; // Default | Light | Dark
```
### 3.2 `FolderItem` 新增
```csharp
public int ColorIndex { get; set; } = -1; // -1 = 自动：SortOrder % 8
```
调色板（主题无关）：Indigo `#5B5BD6`、Teal `#12A594`、Coral `#E5484D`、Amber `#E39A0B`、Violet `#8E4EC6`、Sky `#0090FF`、Green `#30A46C`、Pink `#D6409F`。
### 3.3 `DataService` 新增
- `void SetFolderColor(Guid folderId, int colorIndex)`
- `void SetAppTheme(string theme)`
- `FolderItem AddFolder(string name, int colorIndex = -1)`（保持原签名兼容）
JSON 新字段缺省值即兼容旧数据，无需迁移。

---

## 4. 阶段三：窗口壳层（MainWindow）

### 4.1 布局
```
Grid
├─ Row0 (48px)  AppTitleBar：品牌徽标(Accent 圆角方块 + 白色 E73E 勾) + "NanoNeuro Schedule" + 右侧「计时胶囊」
├─ Row1         NavigationView (PaneDisplayMode=LeftCompact, IsPaneToggleButtonVisible=False,
│                 IsBackButtonVisible=Collapsed, IsTitleBarAutoPaddingEnabled=False, IsSettingsVisible=True)
│                 菜单：项目清单 E8FD / 时间安排 E787 / 专注模式 E916 / Deadline E7C1（FontIcon，Tooltip 自动）
│                 └─ Frame ContentFrame (Padding 0；各页面自带 24,16 内边距)
├─ ToastHost（右下角浮动，覆盖在 Row1 上）
└─ ForcedFullscreenOverlay（Grid.RowSpan=2）
```
### 4.2 要点
- 构造函数：`ExtendsContentIntoTitleBar = true; SetTitleBar(AppTitleBar); SystemBackdrop = new MicaBackdrop();` 默认尺寸改为 **1200×800** 并居中（`DisplayArea.GetFromWindowId` 计算）。窗口标题 `NanoNeuro Schedule`（去掉 “UX Prototype”）。
- 标题栏系统按钮颜色：`AppWindow.TitleBar.ButtonBackgroundColor = Transparent`、`ButtonInactiveBackgroundColor = Transparent`，按当前实际主题设置 `ButtonForegroundColor` / `ButtonHoverBackgroundColor`；在根元素 `ActualThemeChanged` 时重新设置。
- **计时胶囊**：Timer 正在运行或已暂停但未满额时显示：`Border`(FocusSubtleBrush, CornerRadius 12) 内 `FontIcon E916`(Focus 色) + 剩余时间 + 暂停态显示 “已暂停”。点击跳转专注页。注意：放在标题栏内的可交互元素需要用 `InputNonClientPointerSource.GetForWindowId(...).SetRegionRects(NonClientRegionKind.Passthrough, rects)` 设为可点击区域（在 SizeChanged / 胶囊显隐时更新 rect）；如实现困难，可降级为只显示不可点击。
- **主题应用**：新增 `public void ApplyTheme(string theme)`：设置 `((FrameworkElement)Content).RequestedTheme`，并通知 MiniTimerWindow；启动时读取 `Store.AppTheme`。
- **ShowBanner → Toast**：保留 `ShowBanner(title, message, severity)` 签名（多处调用），实现改为右下角浮动 `InfoBar`（MaxWidth 380，`ToastStyle`），4 秒后用 `DispatcherQueueTimer` 自动关闭，Error 级别不自动关闭。
- 页面切换动画：`ContentFrame.Navigate(type, param, new EntranceNavigationTransitionInfo())`。
- 保留：`NavigateToTag`、`NavigateToFocusWithTask`、`ExecuteUri`（逻辑一字不改）、关闭拦截、`ForceClose`。

### 4.3 强制全屏覆盖层重设计
- 根 Grid：`Background={StaticResource ImmersiveNightBrush}`、`RequestedTheme="Dark"`。
- 两栏居中布局（MaxWidth 1000，窄屏时可上下排列）：
  - 左栏「专注舞台」：顶部胶囊 `FontIcon E72E 锁` + “强制专注中”；`Grid` 叠放 **ProgressRing (IsIndeterminate=False, 280×280, Value=ProgressPercent, Foreground=FocusBrush, Background=半透明白轨道)** + 居中的倒计时 `LockCountdownText`（FontSize 64，Display 字体）+ 阶段文字；下方任务卡（列表色点 + 标题 + DDL 相对时间）；按钮行：暂停/继续（`RoundSubtleButtonStyle`，E769/E768）+ 「完成当前任务」（Accent）。
  - 右栏「解锁卡片」(`CardStyle`, Width 360)：标题 “提前结束需要验证”；大按钮「使用 Windows Hello / Passkey」（图标 E928 指纹，Accent，Stretch）；分隔 “或”；`PasswordBox`（`InputScope=NumericPin`, MaxLength 6, 字间距大）+ 「解锁」按钮；`UnlockFeedbackText` 用 MetaDanger/MetaText 样式显示反馈。PasswordBox 回车直接触发解锁。
- 新增 `LockProgressRing` 并在 `RefreshLockOverlayUi` 中更新 Value。其余 x:Name（`LockCountdownText`、`LockFocusTaskTitleText`、`LockFocusTaskMetaText`、`LockTogglePauseButton`、`LockCompleteTaskButton`、`UnlockWithPasskeyButton`、`UnlockPinBox`、`UnlockFeedbackText`）保持，以减少代码改动。

---

## 5. 阶段四：项目清单 TasksPage（To-Do 风格，重点页面）

### 5.1 布局（三栏）
```
Grid  Columns: 272 | * | DetailColumn(0 / 360)
├─ 左栏 列表面板（无边框，背景透明于 Mica 上；右侧 1px Divider）
│   ├─ AutoSuggestBox「搜索」(QueryIcon=Find)          → 替代 SearchBox TextBox
│   ├─ 智能列表：我的一天(E706, Amber) / 重要(E734, Star) / 全部(E8FD, Accent) / 已完成(E73E, Success)
│   ├─ SectionLabel “我的列表”
│   ├─ ScrollViewer → FolderListPanel（每行：色点 + 名称 + 待办数；选中行 = NavRowSelected + 左侧 NavIndicator）
│   └─ 底部 Ghost 按钮「+ 新建列表」(E710, Accent 色) → ContentDialog（名称 TextBox + 8 色色板 RadioButtons/色块按钮）
├─ 中栏
│   ├─ 头部：图标/色点 + 标题(PageTitleStyle，自定义列表时标题文字用列表色) + 副标题(“12月1日 星期二 · 待办 3”)
│   │       右侧：排序 DropDownButton(E8CB, MenuFlyout + RadioMenuFlyoutItem：默认/截止日期/重要优先/创建时间)
│   │             更多 Button(E712)：MenuFlyout（重命名列表 / 列表颜色子菜单 / 删除列表；仅自定义列表可用）
│   ├─ ScrollViewer → TaskListPanel
│   └─ 快速添加栏（CardStyle，CornerRadius 8）
│        Row0：FontIcon E710 + 无边框 TextBox「添加任务」(Enter 提交)
│        Row1（输入框获得焦点或有内容时显示）：chip 行：列表 chip(色点+名) / 截止 chip(E787) / 排期 chip(E8BF) ；已设值时 chip 用 ChipAccent 样式并显示值，右侧「添加」Accent 按钮
└─ 右栏 详情抽屉（见 5.4）
```
> 新增智能列表「重要」：`SmartViewMode.Important`，筛选 `IsImportant && !IsCompleted`，快速添加时自动 `IsImportant = true`（AddTask 后 ToggleTaskImportant 或直接 UpdateTask）。

### 5.2 任务行 `BuildTaskRow`
- `Border Style=TaskRowStyle`（选中 → `TaskRowSelectedStyle`），整行可点击打开详情（用 `Tapped` 或在内部放 Ghost 按钮）。
- 列：`RoundCheckBox` | 内容区 | 悬停动作区 | 星标。
- 内容区：标题（完成 → `TaskTitleDoneStyle` 删除线）；元信息行（StackPanel 水平，Spacing 12，每项 `Ui.IconText`）：
  - 列表名（色点，仅跨列表视图显示）
  - “我的一天”（E706，计划日期为今天时）/ 排期日期（E8BF + 相对日期）
  - 截止（E787 + 相对日期时间；urgency=overdue → MetaDanger 并加 “已逾期”；soon → MetaWarning；done/normal → Meta）
  - 有备注时显示 E70B 图标
- 悬停动作区：`PointerEntered/Exited` 切换可见性 —— 专注按钮（IconButton E916，Focus 色，Tooltip “开始专注”）。
- 星标：IconButton，重要 → E735 + `IconStarStyle`，否则 E734 + Secondary（非重要时也仅悬停显示）。
- 右键 `MenuFlyout`（ContextFlyout）：标记完成/未完成、标记重要、添加到/移出我的一天、开始专注、移动到 → 子菜单（各列表）、删除任务。

### 5.3 分组
- 「全部」视图按列表分组；「我的一天」「自定义列表」末尾为“已完成”分组。
- 分组头用自定义可折叠头（替代 Expander）：Ghost 按钮内 `chevron(E70D/E76C)` + 色点 + 名称 + 计数；折叠状态存于 `HashSet<string> _collapsedGroups`（刷新后保持）。已完成分组默认折叠。
- 空状态：居中插画式空态（大号 FontIcon 48px Tertiary + 一句话 + 小字提示），不同视图文案不同，文案要简短。

### 5.4 详情抽屉（自动保存，去掉「保存修改」按钮）
- 宽 360，`Background=LayerFillColorDefaultBrush`，左侧 1px Divider，顶部：关闭 IconButton(E711)。
- 卡片 1：RoundCheck + 标题 TextBox（无边框大字号，LostFocus / Enter 保存）+ 星标按钮。
- 卡片 2（设置卡片列表，每行图标 + 文本 + 右侧控件，行间 1px 分隔）：
  - 我的一天（E706）—— ToggleSwitch
  - 所属列表（E8FD）—— ComboBox（ItemTemplate：色点 + 名称）
  - 开始日期（E823）—— CalendarDatePicker + 清除 IconButton(E894)
  - 排期日期（E8BF）—— 同上
  - 截止日期（E787）—— CalendarDatePicker + TimePicker(24h) + 清除
- 卡片 3：备注 TextBox（多行，MinHeight 120，LostFocus 保存）。
- 主操作：「开始专注」按钮（Focus 色，E916，Stretch）。
- 底部栏：创建时间（Meta）+ 删除 IconButton(E74D, Danger) → 二次确认 Flyout。
- 实现要点：`_suppressDetailEvents` 标志，在 `RefreshDetailDrawer` 赋值期间屏蔽所有 Changed 事件；每个控件变化即时 `UpdateTask`。打开/关闭抽屉保留现有 `DetailColumn.Width` 逻辑，可加简单的 Opacity 过渡（`ImplicitShowAnimations` 可选）。

### 5.5 列表管理
- 文件夹行右键 `MenuFlyout`：重命名 / 颜色（8 个 `MenuFlyoutItem` 带色点 Icon）/ 删除（仅剩一个列表时禁用）。
- 删除前 `ContentDialog` 确认：“列表中的 N 个任务会移到「X」”。

### 5.6 功能保留清单
搜索、三种排序、全部/已完成/我的一天/自定义列表视图、`OnNavigatedTo` 的 folder 参数（含 "completed"/"all"）、新建/重命名/删除列表、快速添加（列表/截止/排期 + 我的一天自动排期今天）、勾选完成、星标、设为专注、详情编辑全部字段、删除任务。

---

## 6. 阶段五：时间安排 SchedulePage

### 6.1 布局
```
页面 Padding 24,16
├─ 头部：PageTitle “时间安排” + Caption “2026年12月 · 第49周”
│        右侧：IconButton ← (E76B) | 「今天」Chip | IconButton → (E76C)
├─ 周条：Grid 7 等宽列（ColumnSpacing 10，无横向滚动），每列一个日期块
└─ 选中日详情：CardStyle（填满剩余高度）
```
### 6.2 日期块（Border, DayCardStyle / Selected / Weekend）
- 顶部行：星期（“周二”，Meta）左；右侧完成环：`ProgressRing` 确定模式 24×24 + “2/3” Meta（无任务时显示 “—”）。
- 日期数字：FontSize 28 SemiBold；今天 → 数字放在 `TodayBadgeStyle` 圆内，白字。
- 任务预览：最多 3 条，每条 `SmallRoundCheckBox` + 单行省略标题（完成删除线），可直接勾选；超出显示 “+N 项” Meta。
- 无任务：“空闲” EmptyState 小字。
- 整块可点击选中（Tapped，排除 CheckBox 的点击冒泡）；双击可跳到 TasksPage？（不需要）
- MinHeight 196，选中描边 2px Accent。

### 6.3 选中日详情卡片
- 头部：“12月1日 星期二”（Subtitle）+ “今天/明天/昨天” chip；右侧 `ProgressBar` Width 200 + “完成 67%”。
- 添加行：TextBox「添加到这一天」(Enter 提交) + `DropDownButton`「安排已有任务」(E8F4)：`MenuFlyout` 列出未排期且未完成的任务（最多 15 项，带列表色点 Icon；超过时末项“更多请在项目清单中设置”），点击即排期到该天（替代原 ComboBox + 分配按钮）。
- 任务列表：复用 TasksPage 同款行样式（建议把行构建抽到 `Helpers/TaskRowFactory.cs` 供三个页面共用，参数控制显示哪些元信息/动作），动作：专注 IconButton、移出这一天 IconButton(E711, Tooltip)。
- 空状态：FontIcon E8BF 48px + “这一天还没有安排”。

### 6.4 功能保留清单
上一周/今天/下一周、`OnNavigatedTo(DateOnly)`、日期块完成比例、块内勾选、选中日任务详情、为当天新建、分配已有任务、移出当天、设为专注。

---

## 7. 阶段六：Deadline 展示 DeadlinePage

### 7.1 布局
```
├─ 头部：PageTitle “Deadline” + Caption “11月30日 – 12月6日 · 4 个截止事项 · 1 个已逾期”
│        右侧：分段控件「1 周 | 2 周」(两个按钮，选中 ChipAccent，未选 Chip) + ← 本周 →
├─ 图例行：4 个小色块 + 文字（进行中 / 24 小时内 / 已逾期 / 已完成）+ 右侧筛选 ToggleButton「隐藏已完成」
└─ 甘特卡片（CardStyle, Padding 0）
     ├─ 表头 Grid：左列 248「任务」| 右侧 N 等宽日期列（星期 + 日期；今天列：Accent 胶囊包裹日期；周末列 WeekendShade）
     ├─ Divider
     └─ ScrollViewer → 行列表
```
### 7.2 行
- 左列（248）：RoundCheck + 标题（单行省略，完成删除线）+ 第二行 Meta：“12/1 → 12/3 20:00 · 还剩 2 天 / 逾期 5 小时”（按 urgency 着色）。悬停显示专注 IconButton。
- 右侧轨道（Height 44）：
  - 背景：每个日期列一个 Border，周末列 `WeekendShadeStyle`，列间 1px 极淡分隔线（`DividerStyle` 竖向）。
  - Canvas（SizeChanged 重绘，沿用现有比例算法）：条 `Bar*Style`（按 urgency），条内 `BarTextStyle` 标题；条右端放一个小旗 FontIcon(E7C1)，表示 DDL；条宽 < 60px 时把标题放到条右侧外面（Meta 样式）。
  - 当前时间线：`NowLineStyle`（2px，全高）+ 仅第一行顶部画一个 8px 圆点。
  - 区间外：左/右侧 chip “← 更早 12/20” / “更晚 12/15 →”（ChipBorderStyle + Meta）。
  - Tooltip：标题 + 开始/截止完整时间 + 剩余/逾期描述。
- 行之间 1px Divider，行悬停背景 `SubtleFillColorSecondaryBrush`。
- 排序：未完成在前，按 DDL 升序；“隐藏已完成”开启时过滤掉已完成。
- 空状态：FontIcon E7C1 48px + “没有设置截止时间的任务” + Chip 按钮「去项目清单」。

### 7.3 功能保留清单
1 周 / 2 周跨度、上一周/本周/下一周、`OnNavigatedTo(DateOnly)`、开始→DDL 比例条、状态（进行中/逾期/完成）、当前时间线、勾选完成、设为专注。

---

## 8. 阶段七：专注模式 / 置顶小窗 / 设置页

### 8.1 FocusPage（两栏，左 1.3* 右 1*，窄于 900px 时右栏移到下方可选）
**左：专注舞台（CardStyle，内容居中）**
- 分段控件：专注 / 短休息 / 长休息（3 段；当前阶段 ChipAccent，其余 Chip；锁定中禁用）。
- 计时环：`Grid` 叠放 `ProgressRing`(确定模式, 260×260, Foreground=FocusBrush（休息阶段用 Success 色）, Background 轨道=`SubtleFillColorSecondaryBrush`) + 中心 StackPanel：阶段名（Meta）/ 倒计时（FontSize 56 Display SemiBold）/ 状态（“专注中”“已暂停”“准备开始”）。
- 今日番茄：一行小圆点（最多 8 个，完成数用 Focus 色实心，其余描边空心）+ “今日 3 个番茄”。
- 控制组：重置（RoundSubtle, E72C）| 开始/暂停（RoundAccent 64px, E768/E769）| 缩到托盘（RoundSubtle, E921, Tooltip）。
- 时长：chip 行 15 / 25 / 45 / 60（当前时长对应 chip 高亮）+ 「自定义」chip → Flyout：3 个 NumberBox（专注/短休/长休）+ 「应用」按钮。

**右：**
- 卡片「专注任务」：ComboBox（ItemTemplate：色点 + 标题；未完成优先）→ 选中后展示：标题（BodyStrong）、元信息（列表色点 / DDL 相对时间带 urgency 色）、备注（最多 3 行）；按钮：「完成任务」(Accent, E73E) +「取消绑定」(Ghost)。未选择时显示空态 “选择一个任务，让这段时间有明确目标”。
- 卡片「专注辅助」（Windows 11 设置卡片风格，每行：图标 + 标题 + 说明 + 右侧控件，行间 Divider）：
  - E718 置顶小窗 —— ToggleSwitch（TopMostMiniToggle）
  - E740 开始时强制全屏 —— ToggleSwitch（ForcedFullscreenToggle）
  - E72E 立即锁定专注 —— Button「锁定并开始」
  - E83D/EA18 解锁方式 —— 状态文字（Passkey 已/未注册 · 密码默认/自定义；默认密码时 MetaWarning 提醒）+ 「管理」→ 设置页

功能保留清单：阶段切换、开始/暂停/重置、托盘、三种时长配置与 4 个预设、任务绑定/完成/清除、置顶小窗开关、强制全屏开关、立即强制全屏、跳转安全设置、今日番茄数。

### 8.2 MiniTimerWindow（置顶小窗）
- `SystemBackdrop = new DesktopAcrylicBackdrop()`；`ExtendsContentIntoTitleBar = true`；尺寸 320×132，不可调整大小/最大化/最小化（保留现有 presenter 设置）。
- Row0（32px，`SetTitleBar` 拖动区）：小 FontIcon E916（Focus 色）+ 阶段文字 “专注中 / 已暂停 / 短休息 / 长休息”（Meta）。系统关闭按钮保留在右上角。
- Row1：左侧 `ProgressRing` 40×40（确定模式，Focus 色）| 中间：倒计时 FontSize 28 SemiBold + 任务标题（单行省略 Meta）| 右侧 IconButton：开始/暂停（E768/E769）、回到主窗口（E8A7）。
- 跟随主窗口主题：`App.ApplyTheme` 时同步 `RequestedTheme`。
- 修复：文件中所有中文字符串保持 UTF-8（现在源码是正常 UTF-8，PowerShell `Get-Content` 显示乱码只是控制台编码问题，不要“修复”成乱码）。

### 8.3 SettingsUriPage（Windows 11 设置风格，MaxWidth 900，左对齐）
- PageTitle “设置”。
- SectionLabel「外观」：设置卡片 —— E790 主题：ComboBox（跟随系统 / 浅色 / 深色）→ `DataService.SetAppTheme` + `MainWindow.ApplyTheme`。
- SectionLabel「专注解锁」：
  - 卡片 Passkey（E928）：标题 + 能力说明（`WebAuthnCapabilityText`）+ 状态（`PasskeyStatusText`，已注册显示 Success 小圆点）；右侧按钮组：注册/重新绑定（Accent）、测试、清除（Ghost，Danger 文字）；`PasskeyResultText` 显示在卡片底部。
  - 卡片 6 位密码（E8D7）：状态（默认密码时 MetaWarning “仍在使用默认密码 123456”）；两个 PasswordBox（NumericPin）+ 保存按钮；`PinResultText`。
- SectionLabel「URI 协议」：
  - 卡片：说明一行 + `UriInputBox`（等宽字体 Cascadia Mono/Consolas）+ 「执行」Accent。
  - 预设列表：每行 = 描述（Body）+ URI（Meta 等宽、可选择）+ 右侧 IconButton「复制」(E8C8, `DataPackage` 写剪贴板) + IconButton「运行」(E768)。保留现有 5 个预设。
- SectionLabel「关于」：卡片 —— 数据文件路径（可选择）+ 「打开所在文件夹」按钮（`Process.Start("explorer.exe", "/select,\"path\"")`）；版本号 `v0.2.0-ui`。

---

## 9. 阶段八：品牌图标、收尾与验收

### 9.1 品牌图标（可选但推荐）
- 用脚本（PowerShell + System.Drawing 或 C# 小程序）生成 `Assets/AppIcon.ico`（16/24/32/48/64/256 多尺寸）与 `Assets/AppIcon.png`：Indigo→Violet 斜向渐变圆角方块，白色圆环 + 勾，右上角一个 Ember 小圆点（代表专注）。**必须原创生成，不要复制 GeminiDesign 分支的图标。**
- csproj 加 `<ApplicationIcon>Assets\AppIcon.ico</ApplicationIcon>` 与 Content 项；`MainWindow` / `MiniTimerWindow` 中 `AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"))`。
- 顺便替换 `Package.appxmanifest` 引用的占位 PNG（同样由脚本按尺寸生成）。
- TrayIconService 的程序化番茄图标可保留不动。

### 9.2 全局清理
- 全局搜索并清除：`Colors.DodgerBlue`、`Colors.IndianRed`、`Colors.SteelBlue`、`Colors.Crimson`、`Colors.SeaGreen`、`Colors.OrangeRed`、`Application.Current.Resources["CardStrokeColorDefaultBrush"]`、所有 emoji。
- 文案统一简洁：去掉括号里的说明性长句（例如 “（点击任意圆角日期块切换详情，或直接勾选核销）”），说明放到 Tooltip 或空状态。
- “核销” 统一改成 “完成”。

### 9.3 构建方式
```powershell
dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64
```
- 当前环境只有 .NET SDK 11.0.100（可编译 net10 目标）。
- 在受限沙箱中 dotnet 会因无法写 `%USERPROFILE%\.dotnet` / 读注册表而崩溃，需要在非沙箱环境运行构建。
- 运行：`src\NanoNeuroSchedule\bin\x64\Debug\net10.0-windows10.0.26100.0\NanoNeuroSchedule.exe`（unpackaged、self-contained WinAppSDK）。启动异常会写入同目录 `nanoneuro_startup.log`。

### 9.4 验收清单
- [ ] 0 错误编译；启动无异常（检查 `nanoneuro_startup.log`）。
- [ ] 浅色 / 深色 / 跟随系统 三种主题下逐页检查：无硬编码颜色、文字对比度正常、切换后动态构建的行/块/条颜色正确。
- [ ] 项目清单：五种视图、搜索、排序、分组折叠、右键菜单、快速添加 chip、详情自动保存、列表新建/重命名/改色/删除。
- [ ] 时间安排：翻周、选日、块内勾选、添加到当天、安排已有任务、移出。
- [ ] Deadline：1/2 周、翻周、四种状态着色、当前时间线、区间外 chip、隐藏已完成。
- [ ] 专注：阶段、开始/暂停/重置、预设与自定义、任务绑定、托盘、置顶小窗、强制全屏锁定 → PIN `123456` 解锁、倒计时归零自动解锁。
- [ ] 设置：主题切换、Passkey/PIN、URI 执行 / 复制 / 预设运行、打开数据文件夹。
- [ ] URI：`nanoneuro://task/new?title=测试&folder=项目开发`、`nanoneuro://focus?minutes=25&topmost=true&autostart=true` 正常工作并弹出 Toast。
- [ ] 窗口最小 900×600 下布局不破（必要时给页面设 MinWidth 或用 VisualStateManager AdaptiveTrigger）。

### 9.5 文档与提交
- 更新 `README.md`（阶段 → “Stage 2 — NanoNeuro Calm UI（master）”，版本 `v0.2.0-ui`）与 `docs/ARCHITECTURE_AND_UX.md` 第 2 节目录（新增 Themes/、Helpers/Ui.cs、TaskRowFactory.cs）和第 5 节（替换为本设计语言说明 + 主题切换约束 1.1）。
- 建议按阶段分多次提交到 master：
  1. `feat(ui): NanoNeuro Calm design system (colors, styles, Ui helpers)`
  2. `feat(ui): Mica shell, custom title bar, toast, immersive lock overlay`
  3. `feat(ui): redesign Tasks page`
  4. `feat(ui): redesign Schedule and Deadline pages`
  5. `feat(ui): redesign Focus, mini timer and Settings (theme switch)`
  6. `chore: brand icon, docs`
- 不要提交仓库根目录的 `vle-enhancer.user.js`（与本项目无关的未跟踪文件）。

---

## 附录 A：Segoe Fluent Icons 字形速查

| 用途 | 字形 | 用途 | 字形 |
| --- | --- | --- | --- |
| 列表 / 全部 | `E8FD` | 日历 / 截止 | `E787` |
| 我的一天（太阳） | `E706` | 排期（日视图） | `E8BF` |
| 已完成（勾） | `E73E` | 开始时间（时钟） | `E823` |
| 星标 空 / 实 | `E734` / `E735` | 专注（秒表） | `E916` |
| 旗帜 Deadline | `E7C1` | 设置 | `E713` |
| 添加 | `E710` | 删除 | `E74D` |
| 重命名 | `E8AC` | 关闭 / 移出 | `E711` |
| 清除 | `E894` | 更多 | `E712` |
| 排序 | `E8CB` | 搜索 | `E721` |
| 播放 / 暂停 | `E768` / `E769` | 重置 | `E72C` |
| 最小化到托盘 | `E921` | 置顶 Pin | `E718` |
| 锁 | `E72E` | 指纹 / Hello | `E928` |
| 密码 | `E8D7` | 全屏 | `E740` |
| 左 / 右箭头 | `E76B` / `E76C` | 展开 / 折叠 chevron | `E70D` / `E76C` |
| 备注 | `E70B` | 复制 | `E8C8` |
| 主题 | `E790` | 回到主窗口 | `E8A7` |
| 安排已有任务 | `E8F4` | 盾牌 | `EA18` |
