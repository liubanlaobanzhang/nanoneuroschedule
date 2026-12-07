# NanoNeuro WorkBench · UI、动效与使用反馈重构蓝图

> 本文档作为 [DESIGN.md](../DESIGN.md) 的工程与交互细化伴侣文档，完整定义 **Mist Slate & Quiet Cerulean（雾蓝石板 × 沉静靛青）** 体系在 WinUI 3（`.NET 10` / `Microsoft.WindowsAppSDK 1.6`）下的逐表面布局、有机微弹簧动效编排、静默内联优先的多通道反馈矩阵，以及 Phase 2 全量重构实施路线。

---

## 1. 整体结构与视觉原则速览

- **美学定位**：柔和有机沉静风 × 高密度效率控制台。摒弃一切“卡片套卡片”、装饰性胶囊徽章、眉标（eyebrow）与标题栏状态堆叠。
- **材质与主题**：轻度 Win11 `MicaBackdrop` 窗体底板（`window-backdrop`）承托 `36px` 极简标题栏与 `60px` 左侧固定导航轨；主工作面采用实色高对比度平面（`surface` / `surface-subtle`），以 `1px` 细线（`outline-subtle`）和悬停雾蓝微底纹（`surface-hover`）区分层级。浅色 / 深色双主题平等精调，全量文本对比度 `>= 4.5:1`，焦点框与 UI 描边 `>= 3:1`。
- **字体与数字排版**：内置 **Plus Jakarta Sans**（品牌字标、页眉大标题、专注/锁屏大号倒计时）+ **Inter**（正文、表格、甘特图与次级控制），中文回退链 `HarmonyOS Sans SC, MiSans, Microsoft YaHei UI`。全局启用 `tabular-nums`（`"tnum" 1`）对齐所有数字、日期、计数与倒计时，不再引入第 3 套等宽字体。

---

## 2. 窗口壳层与全局表面重构（`MainWindow`）

### 2.1 极简自定义标题栏（`36px`）
- **左侧**：`18x18` 应用图标 + `14px` `Plus Jakarta Sans SemiBold/Bold` 品牌字标 `NanoNeuro WorkBench`。
- **中间**：可拖拽空白区域（`AppTitleBar`）。
- **右侧**：原生 Windows 标题栏按钮预留列（`RightPaddingColumn`）。
- **彻底移除**：旧版标题栏右上角 `TitleOverdueDdlButton`、`TitleImminentDdlButton` 告警胶囊与 `TitleTimerCapsuleButton` 计时胶囊，还原干净、呼吸感充足的顶栏边界。

### 2.2 固定左侧极窄图标导航轨（`60px`）
- **布局结构**：垂直全高 `60px` 固定导航轨（位于标题栏下方、主内容区左侧，背景直接贴合 Mica 底板）。
  - **顶部主导航（4 项）**：`项目清单`、`时间安排`、`专注模式`、`Deadline`。
  - **底部系统入口（1 项）**：`设置`。
- **按钮与指示器规范**：
  - 单个导航项尺寸 `44x44px`，圆角 `8px`，图标 `18px`（Segoe Fluent Icons）。
  - 选中态左侧贴靠 `3px x 20px` 圆角沉静靛青指示条（`primary`），切换标签时指示条通过垂直位置动画做**有机微弹簧滑动**；按钮底色切换为 `surface-selected`。
  - **无常驻文字拥挤**：默认仅显示图标；悬停或键盘 `Tab` 聚焦时显示清晰 Tooltip（如 `项目清单 (Ctrl+1)`）。
- **克制状态提示（替代旧标题栏胶囊）**：
  - **逾期 / 24h 内截止提示**：仅在 `Deadline`（或 `项目清单`）导航图标右上角叠加极克制的 `6px` 语义圆点（有逾期显示 `danger`，仅有 24h 内截止显示 `warning`），Tooltip 内附精确数量，点击即直达对应视图。
  - **专注运行中提示**：当 `FocusTimerService` 处于运行态时，在 `专注模式` 图标外圈/右上角呈现一个 `14px` 极细实时进度微弧或沉静靛青微点，Tooltip 展示当前剩余时间，点击直达专注舞台。

### 2.3 全局右侧任务详情抽屉（`TaskDetailDrawer`，`360px`）
- **唤起方式**：保留全站任意视图（清单、时间安排、Deadline 甘特）点击任务行即可从右侧呼出的能力。
- **表面层级**：轻量化半透明背景遮罩（浅色 `rgba(15,23,42,0.14)` / 深色 `rgba(0,0,0,0.38)`）+ 右侧 `360px` `surface-elevated` 实色面板（左侧 `1px` `outline-subtle` 分隔线 + 柔和环境阴影）。
- **内部去卡片化**：
  - 彻底移除旧版把标题、步骤、属性分别包在圆角白框里的做法；改用整洁的垂直流式面板 + `1px` 细线分区。
  - 顶部区域：圆形核销框 + 无边框多行自适应标题输入框 + 星标切换按钮 + 关闭按钮。
  - 子步骤区：紧凑列表行，悬停/聚焦显示删除按钮，底部直接内联“添加步骤”输入框。
  - 属性区：统一 `36px` 行高双列键值布局（`我的一天` 开关、`所属列表` 带 `6px` 色点下拉、`开始时间`、`计划日期`、`截止时间`、`预计番茄数`、`备注`）。
  - 底部状态栏：左侧显示极简静默同步态（编辑后原位淡显 `已保存` 并在 1.5s 后淡出，绝不弹全局 Toast）与创建日期；右侧保留“删除任务”安静按钮（点击弹出本地确认浮层）。

### 2.4 全局底部紧凑提示条（`ToastHost`）
- 定位：主内容区底部水平居中悬浮（距离底边 `16px`），高度 `40px`，最大宽度 `460px`，单行结构（语义微图标/圆点 + 简洁文案 + 可选内联操作按钮如 `撤销` / `查看` + 关闭按钮）。
- 仅用于**跨上下文事件**与**可撤销破坏性操作**（详见第 6 节反馈矩阵）。

---

## 3. 五大主视图逐页重构方案

### 3.1 项目清单（`TasksPage`）
- **空间结构**：左侧可折叠 `220px` 列表导航栏（`surface-subtle`，右侧 `1px` `outline-subtle`） + 右侧实色主工作面（`surface`）。窗口窄于 `860px` 时左侧栏自动收起为顶部抽屉触发按钮。
- **左侧列表栏**：
  - 顶部紧凑搜索框（支持清除按钮与 `Ctrl+F` 聚焦）。
  - 4 个智能视图（`我的一天`、`重要`、`全部`、`已完成`）：`36px` 行高，左侧 `3px` 激活指示条 + 图标 + 名称 + 右侧 `12px` `tnum` 计数。支持拖拽任务直接放入 `我的一天` 或 `重要`（拖放悬停时呈现 `surface-selected` 轮廓高亮）。
  - `1px` 分隔线后展示自定义列表：每行显示 `6px` 矿石色点（`folder.*`）+ 列表名称 + 右侧计数，右键支持重命名、8 色点选色与删除。底部内联 `+ 新建列表` 输入触发行。
- **主工作面**：
  - **精简页头**：直接以 `22px` `Plus Jakarta Sans` 大标题开场（无眉标、无统计胶囊），右侧仅保留排序下拉触发器（`默认排序 / 按截止日期 / 重要优先 / 创建时间`）与列表更多菜单按钮。
  - **去卡片化任务行（`40px` 标准 / `32px` 紧凑）**：
    - 取消每条任务独立的圆角边框盒子，改用纯平面列表 + `1px` `outline-subtle` 底部分隔线。
    - 左侧：圆形复选框（`18x18px`，勾选触发有机微弹簧缩放 + 对勾渐显）+ 任务标题（`14px`）及下方/右侧紧凑元数据（`6px` 列表色点 + 纯文字列表名 + `tnum` 截止日期/步骤进度 `2/5`，逾期呈 `danger` 文字，24h 内呈 `warning` 文字，**零胶囊标签**）。
    - 右侧：仅在悬停或键盘 `:focus-within` 聚焦时渐显快捷 `开始专注` 图标按钮（无鼠标设备默认可见），常驻星标切换按钮。
  - **底部贴合快速添加栏**：固定在工作面底部（距离底边 `12px`），实色 `surface-elevated` 边框条；默认单行输入标题，获得焦点后从底部平滑展开内联选项行（所属列表点选、截止时间、排期日期、快速回车提交）。

### 3.2 时间安排（`SchedulePage`）
- **顶栏控件（日期严格在切换按钮左侧）**：
  - 左侧：`22px` 日期区间标题（如 `12月7日 - 12月13日`）。
  - 右侧：`<` / `今天` / `>` 紧凑组合控件 + `日 | 周` 分段滑块（`segmented-track`） + `待排期` 计数切换按钮（控制右侧待排期轨显隐）。
- **7 列等宽周视图条**：
  - 7 等分水平网格，列间以 `1px` 细线或 `4px` 留白区隔，无重边框盒子。
  - 选中日期下方呈现贯穿或贴合的 `surface-selected` 有机弹簧滑块；今日数字使用 `24px` 沉静靛青实心圆点高亮；过去日期柔和降低视觉对比（仍保证正文可达 `>= 4.5:1`），周末采用极淡 `surface-subtle` 底纹。
  - 每个日期格内顶部显示 `12px` `tnum` 完成比（`3/5`）与 `2px` 细线进度条，下方列出当天浓缩任务行（支持直接勾选、点击打开详情、拖拽至其他日期列，拖放悬停时目标列显示 `primary` 虚线/底纹落位提示）。
- **下方工作区 + 右侧待排期栏**：
  - 左侧主面板（`surface`）：根据 `日 | 周` 分段切换展示选中日期或整周的任务清单（含平滑插值进度条）与原位“添加任务到当天”输入框。
  - 右侧可折叠 `260px` 待排期栏（`surface-subtle`）：展示尚未设定排期日期的待办任务，支持直接拖拽到上方 7 日条或左侧当日清单。

### 3.3 专注模式（`FocusPage`）
- **顶部模式切换**：居中分段滑块 `番茄钟 | 分段计划`（滑块跟随有机弹簧曲线平滑移动）。
- **同源降噪计时舞台**：
  - **番茄钟模式**：
    - 阶段分段切换：`专注 | 短休息 | 长休息`。
    - 居中 `256px` 极细圆环进度器（`3px` 轨道 + `4px` `primary` 实色弧，圆角端点）包裹 `64px` `Plus Jakarta Sans` `tnum` 倒计时与极简状态词（如 `专注中` / `已暂停`）。
    - 下方为今日已完成番茄 `6px` 圆点阵列（每完成 1 颗新圆点伴随微弹簧弹入）+ 主控组（重置 / `56px` 主色启停圆形按钮 / 切至悬浮小窗）。
    - 时长预设（`15分 / 25分 / 45分 / 60分 / 自定义`）采用连贯分段选择器与触发点弹出浮层，告别孤立按钮墙。
  - **分段计划模式**：
    - 展示当前计划名称、`64px` 倒计时、分段名称与重构后的 `SegmentedPlanProgressBar`（等距 `4px` 圆角分段进度条，当前段高亮，已完成段柔和着色），配合上一节 / 启停 / 下一节 / 重置控制。
  - **运行态自动降噪**：当计时器处于 `Running` 状态时，阶段切换、预设条与底部任务/锁定配置区自动平滑淡隐至 `0.45` 低视觉权重（指针悬停或键盘聚焦任意区域时立即以 `150ms` 恢复 `1.0`），让视线天然聚焦于倒计时与进度弧。
- **任务绑定与锁定控制区**：
  - 位于舞台右侧（宽屏双栏）或下方（窄屏），采用 `surface-subtle` + `1px` 细线分隔，不再包裹沉重卡片框。
  - 当前专注任务展示：`6px` 列表色点 + 任务名 + 紧迫度文字 + 备注摘要 + 一键完成按钮 + `更换任务` 浮层触发器（复用 `FocusTaskPickerContent`）。
  - 辅助模式开关：置顶悬浮小窗按钮、强制全屏专注锁定开关 + Windows Passkey / 6 位 PIN 状态摘要（无冗余说明段落）。

### 3.4 Deadline 展示（`DeadlinePage`）
- **顶栏控件（日期严格在切换按钮左侧）**：
  - 左侧：`22px` 日期区间标题（`tnum`）。
  - 右侧：`<` / `今天` / `>` 翻周按钮 + `1周 | 2周` 分段切换 + `紧凑` 开关 + `隐藏已完成` 开关。
- **一体化实色甘特画布**：
  - 采用单一 `surface` 实色工作面 + `1px` `outline-subtle` 纵横细线网格，无外层厚重卡片框。
  - 星期表头行：`13px` 星期与 `MM/dd` 日期（周末列叠加柔和 `surface-subtle` 底纹，今日表头高对比高亮）。
  - 当前时间指示线：`1.5px` 沉静红线（`danger`）贯穿任务行区域，顶部锚定 `6px` 实心圆点（静止清晰，无高频闪烁）。
  - **去胶囊甘特条**：每条任务行内以时间跨度绘制水平甘特条（`4px` 圆角）：
    - 采用极柔和语义底色（进行中 `primary-container`、24h 内 `warning-surface`、已逾期 `danger-surface`、已完成 `surface-subtle`）+ 左侧 `3px` 实色状态边条 + 任务标题 + `12px` `tnum` 截止时间标签。
    - 跨出视野的早/晚任务以简洁方向箭头与文字提示（`< 11/28`），悬停或聚焦整行时显示轻微底纹高亮并浮现快捷 `专注` 图标按钮，点击整行唤出右侧详情抽屉。
  - **甘特动效**：翻周或切换 `1周 | 2周` 时，表头与主体做 `180ms` 轻微横向滑入，甘特条按行序做轻快左向右展开（`Scale.X: 0 -> 1`，仅首次加载/切周触发，不随数据保存重复重播）。

### 3.5 设置与 URI（`SettingsUriPage`）
- **单栏可读排版**：内容容器居中限制最大宽度 `760px`，使用 `1px` `outline-subtle` 横向细线与简洁 `16px` 节标题组织，**彻底移除旧版层层嵌套的卡片盒子**。
- **分区清单**：
  1. **外观与排版**：外观主题切换（跟随系统 / 浅色 / 深色，即时无闪烁应用）、内置字体与自定义字体覆盖搜索/重置、应用内动效开关（同时读取系统减弱动态）。
  2. **提示音**：任务完成与阶段切换提示音开关、自定义音频文件选择与试听、恢复默认（状态就地显示文件名）。
  3. **安全解锁**：Windows Hello / WebAuthn Passkey 注册、测试、清除（`6px` 绿色状态点 + 内联结果文字）；6 位数字解锁密码更新（内联校验与提示）。
  4. **URI 协议与别名（`nanoneuro://`）**：新增别名映射表单（别名 + 目标列表下拉）、已有别名细线列表（一键复制协议链接、触发测试、删除）。
  5. **WorkCenter 同步**：同步开关、服务器地址输入、配对码生成与按需展开的 `240x240` 二维码、手动同步按钮（结果直接内联展示）、移动生物识别允许开关。
  6. **数据存储**：只读路径展示 + 一键打开数据目录。

---

## 4. 四大辅助表面重构方案

| 辅助表面 | 视觉定位与材质 | 布局与核心交互 |
| --- | --- | --- |
| **强制全屏专注锁屏**（`ForcedFullscreenOverlay`） | 独立切换为 **深海雾蓝暗夜态**（`#091119` 基底叠加极轻 `#0F1D2B` 径向景深），隔离所有桌面干扰。 | 绝对居中：`280px` 极细 `2px` 进度弧 + `88px` `Plus Jakarta Sans` `tnum` 倒计时 + 当前专注任务名与阶段标签（支持点击切换任务）。**解锁卡片默认隐藏**：底部仅留极克制的 `解锁退出` 触发按钮（或按任意键唤出）；唤出后解锁面板从底部优雅滑出（支持 Passkey 快捷按钮与 6 位 `PinCodeInput`），验证失败触发 `320ms` 水平阻尼抖动 + 原位错误提示。 |
| **置顶悬浮小窗**（`MiniTimerWindow`） | 紧凑圆角矩形（约 `304x104px`，圆角 `14px`），`DesktopAcrylicBackdrop` 跟随主应用明暗主题并保持高对比前景文字。 | 番茄钟态：左侧 `38px` 极简进度环 + 中部 `22px` `tnum` 倒计时与单行任务名 + 右侧单按钮启停；恢复主窗与关闭按钮仅在悬停或键盘聚焦时渐显。分段计划态：紧凑标题 + `tnum` 剩余时间 + 分段条 + 启停。 |
| **休息结束提示窗**（`BreakEndPromptWindow`） | 实色 `surface-elevated` 悬浮窗（圆角 `14px`，`1px` `outline-subtle` 描边），温和提醒不刺眼。 | 顶部贴合 `2px` 线性倒计时进度条，主体居中展示简洁提示文案与待开始任务名，底部双按钮：`稍后`（安静按钮）与 `开始专注`（主色 `button-primary`）。 |
| **系统托盘菜单**（`TrayMenuWindow`） | 紧贴任务栏托盘激活点向内/上方展开的轻量浮层（`surface-elevated`，圆角 `14px`）。 | 顶部紧凑摘要行（当前阶段 + `tnum` 剩余时间 + 任务名）+ `1px` 分隔线 + 纵向单行操作列表（打开主窗口 / 开启或暂停专注 / 置顶悬浮窗 / 退出应用），支持键盘上下方向键与 `Esc` 轻关闭。 |

---

## 5. 有机微弹簧动效编排与 WinUI 3 工程规范

### 5.1 全系统 12 类核心动效参数表

所有动效严格限制在**合成层属性**（Composition `Visual.Offset` / `Scale` / `Opacity` / `RotationAngle` / `RectangleGeometry` Clip），禁止在高频或列表容器上动画化 `Width` / `Height` / `Margin`。

| 动效名称 | 对应 Token | 触发时机 | WinUI 3 实现方式 | 物理参数 / 时长 | 减弱动态退化 |
| --- | --- | --- | --- | --- | --- |
| 控件按压回弹 | `control-press` | 按钮/行按下与释放 | Composition `Scale` (`1.0 <-> 0.97`) | `140ms`, `CubicBezier(0.22, 1, 0.36, 1)` | 仅保留颜色/底纹变化，取消缩放 |
| 悬停/聚焦操作显隐 | `state-change` | 任务行、甘特行、小窗控制区 | `OpacityTransition` | `150ms`, EaseOut | 直接切换 `Opacity` (`0` / `1`) |
| 导航轨指示条滑动 | `rail-indicator` | 左侧导航切换 | Composition `SpringVector3NaturalMotionAnimation` (`Offset.Y`) | `DampingRatio = 0.72f`, `Period = 55ms` | 直接定位到目标 `Y` 坐标 |
| 分段控件滑块切换 | `rail-indicator` | 番茄/计划、日/周、1周/2周 | Composition `SpringVector3NaturalMotionAnimation` (`Offset.X`) | `DampingRatio = 0.76f`, `Period = 50ms` | 直接定位到目标列 |
| 圆形勾选确认弹跳 | `check-confirm` | 点击任务完成框 | Composition `SpringVector3NaturalMotionAnimation` (`Scale`: `0.85 -> 1.12 -> 1.0`) + 对勾 `Opacity` | `DampingRatio = 0.58f`, `Period = 48ms`（180ms 后提交数据） | 直接切换勾选图标与删除线 |
| 列表折叠箭头旋转 | `state-change` | 任务分组/设置面板折叠 | `RotationTransition` (`0deg <-> 90deg`) | `180ms`, EaseOut | 直接切换角度 |
| 触发源浮层展开 | `popover-reveal` | 任务选择、排序、自定义时长 | `Scale` (`0.94 -> 1.0`) + `Opacity` (`0 -> 1`)，锚定触发角 | `DampingRatio = 0.78f`, `Period = 45ms` | `100ms` 纯透明淡入 |
| 全局详情抽屉进出 | `drawer-enter` / `drawer-exit` | 点击任务行打开/关闭右侧抽屉 | 遮罩 `OpacityTransition` + 面板 `Translation.X` (`360 -> 0` / `0 -> 360`) | 进入 `240ms` EaseOut / 退出 `180ms` EaseIn | `120ms` 淡入淡出，无水平位移 |
| 底部 Toast 进出 | `toast-enter` / `toast-exit` | 跨上下文提示/可撤销删除 | `Translation.Y` (`20 -> 0` / `0 -> 20`) + `Opacity` | 进入 `220ms` 微弹簧 / 退出 `160ms` EaseIn | `120ms` 淡入淡出 |
| 主页面视图切换 | `view-switch` | 导航切换五大主视图 | `SlideNavigationTransitionInfo`（顺导航顺序上下微滑 `16px` + 淡入） | `200ms`, EaseOut | `SuppressNavigationTransitionInfo` |
| 甘特条与番茄圆点入场 | `popover-reveal` | 周切换、完成新番茄 | 甘特条 `Scale.X` (`0 -> 1`, 锚点左缘)；圆点 `Scale` (`0.3 -> 1.0`) | 交错 `18ms/行`（上限 12 行），微弹簧 `Period = 50ms` | 直接按最终宽度/完整状态渲染 |
| 锁屏 PIN 错误反馈 | `pin-error-shake` | 6 位密码校验失败 | Composition KeyFrame `Offset.X` (`0, -10, 9, -6, 4, 0`) | `320ms` 阻尼衰减 + 框体临时切 `danger` 描边 | 仅显示 `danger` 描边与错误文字 |

### 5.2 WinUI 3 与 `GeminiUI` / `Master` 工程红线强制落实
1. **`ThemeDictionaries` 必须置于 `Colors.xaml` 顶部**：严格先定义 `ResourceDictionary.ThemeDictionaries`（`Light` 与 `Dark`），再声明字体、圆角等共享资源，防止 WinAppSDK 1.6 XAML 编译器静默报错。
2. **禁止 `Style` Setter 放置非共享动效对象**：所有 `OpacityTransition`、`Vector3Transition`、`ScalarTransition`、`RotationTransition` 与 `BrushTransition` 必须在控件构造函数、模板加载回调或工厂方法（`TaskRowFactory`、`MotionHelper`）中按实例创建，严禁写入全局 `Style`。
3. **动态主题下的 Composition 画刷安全**：如使用 `CompositionColorBrush`，必须在控件 `ActualThemeChanged` 事件中重新解析当前主题资源更新颜色；常规控件背景/边框优先采用 `BrushTransition` 配合 `{ThemeResource}` 自动响应。
4. **解决 `DataChanged` 杀动画痛点**：
   - 点击勾选任务时，先锁定当前行并立即播放 `180ms` 微弹簧勾选反馈，计时结束后再提交 `DataService.ToggleTaskCompleted(...)`。
   - 为行控件引入基于 `task.Id` 的差异复用或仅在首屏加载/切换视图/翻周时触发交错入场，避免常规增删改引起整页闪烁重播。
5. **1Hz 计时回调零干扰**：`FocusTimerService.StateChanged` 每秒触发时，仅更新文本与进度环数值属性，严禁重建视觉树或重置任何容器级入场/呼吸动画。
6. **双闸门减弱动态判断**：`MotionHelper.ShouldAnimate` 同时检查 `new Windows.UI.ViewManagement.UISettings().AnimationsEnabled` 与应用内设置 `Store.AnimationsEnabled`，任一关闭即降级为静态/瞬时淡变。

---

## 6. 静默内联优先的多通道使用反馈矩阵

| 用户操作 / 系统事件 | 原位视觉微反馈（主通道） | 底部非阻塞 Toast | 阻塞确认弹窗 | 音效反馈 |
| --- | --- | --- | --- | --- |
| 任务详情任意字段自动保存 | 抽屉底角静默淡显 `已保存`（1.5s 后淡出） | 不弹出 | 不弹出 | 无 |
| 快速添加新建任务 | 清空输入框，新行平滑插入列表顶部/底部 | 不弹出 | 不弹出 | 无 |
| 勾选完成任务 | 复选框微弹簧弹跳 + 标题删除线与柔和灰阶化 | 不弹出（若为可撤销视图切换可暂留原位 180ms） | 不弹出 | 轻柔完成提示音（受开关控制） |
| 取消完成任务 | 复选框复位，标题恢复正常对比度 | 不弹出 | 不弹出 | 无 |
| 切换星标重要标记 | 星标图标轻缩放切换为实心/轮廓态 | 不弹出 | 不弹出 | 无 |
| 排序 / 筛选 / 切换周跨度 | 分段滑块移动 + 列表/甘特平滑更新 | 不弹出 | 不弹出 | 无 |
| 拖拽任务到日期或智能视图 | 源项半透明跟随，目标区呈现 `primary` 轮廓与底纹 | 不弹出（目标计数即时递增） | 不弹出 | 无 |
| 删除单条任务 | 列表行平滑收起移出 | **弹出**（`已删除“任务名”` + `撤销` 按钮，4s 自动收起） | 不弹出 | 无 |
| 删除整个自定义列表（含任务） | 无 | 仅撤销或结果提示（若不可撤销则无） | **弹出**（明确列出受影响任务数与 `删除列表` 破坏性主按钮） | 无 |
| 专注启停 / 暂停 / 切换阶段 | 舞台控件淡隐或恢复 + 图标形态转换 + 导航轨微弧联动 | 不弹出 | 不弹出 | 阶段切换轻提示音 |
| 专注或休息计时自然结束 | 阶段自动推进，番茄点阵弹入新圆点 | 若用户不在专注页，弹出紧凑提示并带 `前往查看`；休息结束另呼出 `BreakEndPromptWindow` | 不弹出（避免锁屏外强抢焦点） | 柔和结束铃声 |
| `nanoneuro://` URI 外部唤起 | 自动跳转对应视图/列表并高亮新创建项 | **弹出**（确认外部指令已执行，如 `已从链接创建任务`） | 不弹出 | 无 |
| Passkey / 6 位 PIN 验证 | 成功则平滑解锁并收起遮罩；失败则 `PinCodeInput` 阻尼抖动 + 原位红字提示 | 不弹出 | 不弹出 | 无 |
| WorkCenter 手动同步 / 配对 | 同步行内旋转指示 + 原位状态点与时间戳更新 | 仅后台自动同步出错时轻量提示 | 断开配对时需确认 | 无 |

---

## 7. Phase 2 全量代码重构实施路线

待本规范确认后，Phase 2 将严格按以下 7 个依赖批次全量重写 UI、动效与反馈代码（严禁修改无关文件 `vle-enhancer.user.js` 与持久化/Passkey 底层数据协议）：

1. **Batch 1 — 字体资源与排版基础设施**
   - 在 `Assets/Fonts/` 引入 Google Fonts 官方 `Plus Jakarta Sans` 与 `Inter` 字体子集/可变字体，并更新 `.csproj` 内容打包。
   - 重写 `Helpers/FontHelper.cs`：构建 `Plus Jakarta Sans` / `Inter` + `HarmonyOS Sans SC, MiSans, Microsoft YaHei UI` 回退栈，全局注入 `Typography.NumeralAlignment="Tabular"`（替代旧 `MonoFont` 第 3 字体策略），保留 `FontIcon` 跳过保护。
2. **Batch 2 — 核心色彩与基础控件样式重建（`Themes/Colors.xaml` & `Themes/Styles.xaml`）**
   - 按 `DESIGN.md` YAML Token 完整替换 `Colors.xaml`（保持 `ThemeDictionaries` 位于顶部）。
   - 从零重写 `Styles.xaml`：定义 `PrimaryButtonStyle`、`QuietButtonStyle`、`SegmentedControl` 样式、去卡片化 `HairlineRow` 样式、`6px` `FolderDot`、高对比 `:focus-visible` 焦点框、极简滚轮条与去胶囊化样式，确保 zero non-shareable objects in Setters。
3. **Batch 3 — 有机微弹簧引擎与列表行工厂（`Helpers/MotionHelper.cs`、`Helpers/TaskRowFactory.cs`、`Helpers/TaskCompletionAnimator.cs`）**
   - 升级 `MotionHelper`：提供统一的 Composition `SpringScalarNaturalMotionAnimation` / `SpringVector3NaturalMotionAnimation`、`SlideWithFade`、`RevealFromTrigger`、`ShakeError` 与双闸门减弱动态判定。
   - 重构 `TaskRowFactory`：输出 `40px`/`32px` 去卡片细线任务行、6px 色点元数据、悬停与键盘聚焦显隐动作、按 `task.Id` 稳定复用的局部刷新辅助与 180ms 勾选延迟提交机制。
4. **Batch 4 — 极简窗口壳层、锁屏与全局抽屉/Toast（`MainWindow.xaml` / `.cs`、`Controls/TaskDetailDrawer`、`Controls/PinCodeInput`）**
   - 搭建 `36px` 标题栏 + `60px` 左侧固定导航轨（带弹簧指示条、Tooltip、克制角标点与运行态微弧）+ 全局静默保存 `TaskDetailDrawer` + 底部居中 `ToastHost`。
   - 重构深海雾蓝暗夜态 `ForcedFullscreenOverlay`（默认隐藏解锁卡片、按需滑出、Passkey/PIN 抖动反馈）。
5. **Batch 5 — 五大主视图重构**
   - 依次完成 `TasksPage`、`SchedulePage`、`FocusPage`（含 `SegmentedPlanProgressBar` 与 `FocusTaskPickerContent`）、`DeadlinePage`、`SettingsUriPage` 的结构去卡片化、分段控件替换、高密度排版与内联反馈接线。
6. **Batch 6 — 辅助表面与音效对齐**
   - 同步重构 `MiniTimerWindow`、`BreakEndPromptWindow`、`TrayMenuWindow`，并微调 `MainWindow` / `DataService` / `SoundService` 调用点以匹配第 6 节的静默内联与多通道反馈矩阵。
7. **Batch 7 — 构建、零警告检查与实机视觉验收**
   - 执行 `dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64`，确保编译零错误、XAML 编译器正常通过。
   - 启动应用，在浅色与深色双主题下逐一实机检验全部 5 个主页面与 4 个辅助表面、减弱动态切换、键盘焦点遍历及 `1100x800` / 窄窗口响应式表现。
