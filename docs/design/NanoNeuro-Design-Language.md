# NanoNeuro「Calm」v2 设计语言规范

> 跨端任务计划与专注工作台（Windows WinUI 3 / Android Jetpack Compose）统一设计语言。
> 配套机器可读 Token：[tokens.json](./tokens.json) ｜ 交互规范预览：[preview.html](./preview.html)

---

## 1. 设计原则

1. **安静的工具（Calm by Default）**：界面退后，把注意力还给「此刻要做的事」。不滥用装饰、粒子和弹窗，仅在完成与阶段切换处提供克制而温暖的反馈。
2. **双编码语义（Dual Coding）**：任何状态（逾期、24 小时内、已完成、在线状态）都同时使用**颜色 + 图标或文字**，绝不只靠颜色传达含义。
3. **先执行、可撤销（Act First, Undo Safely）**：删除任务、移动列表、勾选完成均直接生效并提供 5 秒撤销提示；仅对不可逆或高成本操作（删除含任务的列表、清空数据、提前结束强制专注）使用确认对话框。
4. **专注即退场（Recede to Focus）**：计时开始后，辅助控件渐隐收起，仅保留计时环、当前任务与暂停；强制全屏锁定是这一状态的极致表达。
5. **物理连续性（Physical Continuity）**：位移与缩放使用低回弹弹簧，透明度与颜色使用缓动曲线；空间切换保持方向感，全系统尊重「减少动态效果」。

---

## 2. 跨端一致性策略

两端共享**品牌层**（色彩体系、字号阶梯、圆角、动效物理模型、反馈层级、声音语义与核心组件形态），**外壳与导航**遵循各自平台习惯：

| 维度 | Windows (WinUI 3) | Android (Jetpack Compose / M3) |
|---|---|---|
| 窗口材质与外壳 | Mica 背景 + 一体化自定义标题栏（含搜索与设备在线指示） | 品牌 Tonal Surface + 顶栏（标题、在线指示、设置入口） |
| 主导航 | 左侧紧凑导航栏（4 Tab：清单 / 日程 / 专注 / 截止 + 底部设置）；默认 72px，可展开至 220px，宽度 < 720px 收成 48px 纯图标 | 底部 3 Tab（清单 / 日程 / 专注）；日程内顶部切换「日 / 周 / 截止」；设置与联动从顶栏进入全屏页 |
| 信息密度 | 紧凑：任务行 44px，鼠标悬停显露次要操作 | 舒适：任务行 ≥ 56dp，触控热区 ≥ 48dp，左/右滑手势与长按菜单 |
| 字体 | 内置 HarmonyOS Sans SC，支持用户在设置中自定义全局字体（含计时器数字） | 内置 HarmonyOS Sans SC |

---

## 3. 色彩体系

浅色与深色同等一等公民，默认跟随系统；强制全屏锁定场景始终为深色（`#07090C`）。

### 3.1 品牌色：湖蓝 Lake Blue

| 50 | 100 | 200 | 300 | 400 | 500 | 600 | 700 | 800 | 900 |
|---|---|---|---|---|---|---|---|---|---|
| `#EEF4FB` | `#D6E4F5` | `#ADC9EB` | `#7FA8DC` | `#5089CB` | `#2B6CB0` | `#22578F` | `#1B4570` | `#143352` | `#0D2236` |

- **Light**：`primary = 500 (#2B6CB0)`，`onPrimary = #FFFFFF`，`primaryContainer = 50 (#EEF4FB)`，`onPrimaryContainer = 800 (#143352)`。
- **Dark**：`primary = 300 (#7FA8DC)`，`onPrimary = 900 (#0D2236)`，`primaryContainer = 800 (#143352)`，`onPrimaryContainer = 100 (#D6E4F5)`。

### 3.2 专注色：珊瑚 Coral（专属于「专注」，不兼任危险色）

| 50 | 100 | 200 | 300 | 400 | 500 | 600 | 700 | 800 | 900 |
|---|---|---|---|---|---|---|---|---|---|
| `#FEF1EE` | `#FDDCD4` | `#FAB6A6` | `#F79178` | `#F47D62` | `#F26B4F` | `#D9543A` | `#B3412B` | `#8A311F` | `#5E2114` |

- **填充与计时环**：Light 使用 `500 (#F26B4F)`，Dark 使用 `400 (#F47D62)`。
- **浅色模式专注文字**：必须使用 `700 (#B3412B)` 以满足 WCAG AA 4.5:1 对比度。

### 3.3 语义色

| 语义角色 | Light | Dark | 说明 |
|---|---|---|---|
| Danger / 已逾期 | `#C4314B` | `#F0707F` | 独立深红 Crimson，与珊瑚色清晰区分 |
| Warning / 24h 内 | 文字 `#B26A00` / 填充 `#F2A516` | `#F5B94A` | 琥珀色 |
| Done / 已完成 | `#8A94A3` | `#6B7581` | 中性灰，不使用绿色（完成 = 退场） |
| Break / 休息阶段 | `#1D8A8A` | `#5CC4C4` | 柔和青色 |
| Star / 重要 | 品牌主色 | 品牌主色 | 保持视觉克制 |
| NowLine / 当前时间线 | 专注色 | 专注色 | 甘特图与时间轴实时标记 |

### 3.4 中性色与平面分层

| Token | Light | Dark |
|---|---|---|
| `bg` | `#F6F8FA` | `#0F1318` |
| `surface` | `#FFFFFF` | `#171C23` |
| `surfaceSubtle` | `#F0F3F7` | `#1E242C` |
| `surfaceStrong` | `#E6EBF1` | `#262D37` |
| `outline` | `#D5DCE4` | `#333C47` |
| `outlineSubtle` | `#E6EBF1` | `#262D37` |
| `text1` | `#1A2230` | `#E8EDF3` |
| `text2` | `#4F5B6B` | `#A9B3BF` |
| `text3` | `#7A8594` | `#7C8794` |

- 强制全屏锁定背景：`#07090C`（纯夜黑）。
- Windows 端在 Mica 背景上叠加半透明 Surface 层，让桌面材质柔和透出。

### 3.5 列表调色板（8 色，`ColorIndex` 0–7 语义不变）

| Index | 名称 | Light | Dark |
|---|---|---|---|
| 0 | Blue | `#2B6CB0` | `#7FA8DC` |
| 1 | Teal | `#1D8A8A` | `#5CC4C4` |
| 2 | Green | `#3F8F4F` | `#7CC48A` |
| 3 | Gold | `#A07D00` | `#E0BE4A` |
| 4 | Orange | `#C8641E` | `#F0A060` |
| 5 | Rose | `#C2416B` | `#EE85A6` |
| 6 | Purple | `#7A4FC0` | `#B394EC` |
| 7 | Slate | `#5C6B7E` | `#A3B0C0` |

---

## 4. 排版体系

- **共享品牌字体**：`HarmonyOS Sans SC`（打包 Regular 400、Medium 500、Bold 700）。
- **Windows 自定义字体**：用户选择自定义字体时，替换全部文字（含计时器大数字），仅保留 `FontIcon` 与 `Tag="MonoFont"` 调试区域。
- **防抖等宽数字**：
  - **Windows**：计时器每个字符渲染在固定宽度单元格中（按当前字体下 `"0"`–`"9"` 最大测量宽度计算），避免比例字体跳秒抖动。
  - **Android**：计时数字启用 `fontFeatureSettings = "tnum"`。

| 样式名 | 字号 / 行高 | 字重 | 用途 |
|---|---|---|---|
| `display` | `56 / 64` | Medium (500) | 计时器主数字（等宽） |
| `titleL` | `28 / 36` | Bold (700) | 页面主标题 |
| `title` | `20 / 28` | Medium (500) | 卡片/抽屉/区块标题 |
| `subtitle` | `16 / 24` | Medium (500) | 分组标题、二级标题 |
| `body` | Win `14 / 22` · Android `16 / 24` | Regular (400) | 正文、任务标题 |
| `label` | `13 / 18` | Medium (500) | 按钮、标签、导航项 |
| `caption` | `12 / 16` | Regular (400) | 辅助元信息、时间戳 |

---

## 5. 形状、间距与层级

- **间距网格**：4 的倍数：`4, 8, 12, 16, 20, 24, 32, 40, 48`。
- **圆角阶梯**：`sm = 6`（徽章/小按钮）、`md = 8`（输入框/常规按钮/列表项）、`lg = 12`（卡片/面板）、`xl = 16`（浮层/抽屉/底部弹层）、`full`（复选框、头像、计时环）。
- **平面分层**：默认依靠 Surface 色调差与 1px `outlineSubtle` 表达层级；**仅对真正浮起的元素施加阴影**：拖拽中的元素、浮层/菜单、抽屉/底部弹层、置顶悬浮小窗。

---

## 6. 动效物理模型与语法

### 6.1 缓动与时长

- `standard`: `cubic-bezier(0.2, 0, 0, 1)`
- `decelerate`: `cubic-bezier(0, 0, 0, 1)`
- `accelerate`: `cubic-bezier(0.3, 0, 1, 1)`
- `fast`: `120ms`（悬停、按压色变化、Toast 退场）
- `normal`: `200ms`（退场淡出、小状态切换）
- `fade-through`: `90ms` 淡出 (`accelerate`) + `210ms` 淡入 (`decelerate`)，纯透明度无位移
- `dwell`: `800ms`（完成勾选停留）

### 6.2 弹簧参数

| 名称 | 用途 | dampingRatio | stiffness | WinUI Composition Period |
|---|---|---|---|---|
| `gentle` | 位置移动、布局折叠、Toast 入场、翻周 | `0.9` | `380` | `0.32s` |
| `responsive` | 按压缩放、小元素弹跳、复选框 | `0.8` | `700` | `0.24s` |
| `soft` | 抽屉、底部弹层、解锁卡 | `1.0` | `200` | `0.44s` |

### 6.3 关键微交互与转场

- **按压**：缩放至 `0.97`（`responsive` 弹簧）。
- **任务完成**：点击 → 圆圈填充 `160ms` → 对勾描线 `200ms`（延迟 `80ms`）→ 播放 `complete` 音效（Android 同步 `CONFIRM` 触觉）→ 删除线生长 `240ms` → 停留 `800ms` → 折叠滑入「已完成」分组（`gentle` 弹簧）→ 底部弹出 5s 可撤销 Toast。
- **Tab 切换**：`fade-through`（90ms 出 + 210ms 入，无位移）。
- **任务 → 详情**：Windows 抽屉从右滑入（`soft` 弹簧）；Android 底部弹层上滑。
- **翻周 / 同层切换**：沿方向水平滑动 `24px` + 淡入（`gentle` 弹簧）。
- **专注呼吸环**：计时进行中，6s 正弦周期，透明度 `0.85 ↔ 1.0`，缩放 `1.0 ↔ 1.015`。
- **错误轻抖**：`translateX: 0, -8, 8, -6, 6, -3, 0`（总长 `360ms`），用于锁屏密码错误。
- **减少动态效果**（Win `UISettings.AnimationsEnabled == false` / Android `ANIMATOR_DURATION_SCALE == 0`）：关闭所有位移、缩放、弹簧与呼吸动画，仅保留 ≤120ms 的透明度过渡。

---

## 7. 反馈层级、声音与触觉

### 7.1 四级反馈体系（两端同语义）

1. **行内（Inline）**：控件自身状态变化（复选框描线、按钮内加载环、星标着色）。
2. **轻提示（Toast / Snackbar）**：窗口底部居中，**同一时刻最多 1 个**（新消息替换旧消息，旧消息 `120ms` 退场）；带撤销 `5s`，纯提示 `3s`；入场 `translateY 16 → 0` + 淡入（`gentle` 弹簧）。
3. **横幅（Banner）**：持续性状态提醒（同步失败、超时预警），需用户处理或状态恢复后自动消失。
4. **对话框（Dialog）**：仅限 3 种高风险确认——删除含任务的列表、清空数据、提前结束强制专注。

### 7.2 声音系统（单一全局开关，默认开启）

两端共用同一组 48kHz 16-bit WAV 音频资产：

| 音效 | 触发事件 | 说明 |
|---|---|---|
| `complete.wav` | 任务完成 | 若用户设置了自定义完成音，仅覆盖此音效 |
| `phase.wav` | 阶段/分段切换、计划预警、计划完成、超时提醒、里程碑庆祝 | 柔和钟声（660/990/1320Hz） |
| `error.wav` | 锁屏解锁/PIN 失败、远程控制电脑失败 | 低频双脉冲（220Hz→180Hz） |

Android 端使用 `SoundPool` 播放，并严格遵循系统静音/震动模式（静音或震动模式下不发声）。

### 7.3 触觉反馈（Android）

通过 `View.performHapticFeedback` 调用（自动遵循系统触觉开关）：
- 任务完成：`CONFIRM`（API < 30 降级 `KEYBOARD_TAP`）
- 滑动越过阈值：`SEGMENT_TICK` / `CLOCK_TICK`
- 错误/远程失败：`REJECT`
- 远程生效：`CONFIRM`
- 长按开始拖拽：`LONG_PRESS`

### 7.4 克制的里程碑庆祝

仅在两个时刻触发，**不使用彩带或粒子**：
1. **「我的一天」全部完成**：顶部进度环闭合，柔光向外扩散，文案「今天清空了，休息一下吧」，播放 `phase.wav`。
2. **一个番茄或方案计划完整结束**：专注计时环闭合柔光扩散，附一句简短文案，播放 `phase.wav`。

---

## 8. 核心组件规范

- **任务行（TaskRow）**：Win `44px`（悬停展示专注/星标等次要按钮）；Android `56dp`（右滑完成、左滑切换我的一天，滑过阈值图标弹跳+触觉卡点；长按弹出操作菜单：移动列表 / 我的一天 / 开始专注 / 删除）。任意页面点击任务行必须打开全局任务详情。
- **拖拽排期**：拖拽抬起（阴影 + `scale 1.03`），可放置目标以品牌色高亮，松手弹簧归位。
- **计时环（FocusRing）**：番茄模式单色弧（专注用珊瑚，休息用青色）；方案计时模式下环本身按段分弧并使用各段颜色，下方保留 `SegmentedPlanProgressBar` 供预览与拖动跳转；结束前预警时当前弧段轻微脉动。
- **空状态**：线性图标 + 一句有温度的短文案 + 一个主操作按钮（不使用插画，不写长说明）。

---

## 9. 页面蓝图

### Windows（4 Tab IA 保持不变）
- **主框架**：Mica + 自定义标题栏（全局搜索 + 设备在线状态点：实心品牌色=在线、空心灰=离线、深红=同步错误，点击查看详情）+ 左侧紧凑导航栏（72px 默认 / 220px 展开 / <720px 收成 48px 纯图标）+ 底部居中全局 Toast 宿主。
- **项目清单**：智能视图 + 8 色列表；支持将任务拖到左侧列表或智能视图；「我的一天」清空庆祝；快速添加保持内联胶囊 + `列表名:标题`。
- **时间安排**：7 日块（日期区间位于翻周按钮**左侧**），今日品牌色圆徽章，周末柔和底纹；可折叠「未排期」侧栏支持拖拽至任意日期块，日期块间也可互拖；翻周水平滑动。
- **Deadline**：日期区间位于翻周按钮**左侧**；四态双编码（进行中=湖蓝、24h 内=琥珀、逾期=深红、已完成=中性灰）。
- **专注模式**：计时中「专注即退场」，暂停时恢复；若由手机触发控制，显示「来自手机」胶囊；强制全屏锁定为纯黑 `#07090C` + 280px 珊瑚呼吸环 + 任务名 + 时钟 + 右下角低调「解锁」文字按钮，点击上浮解锁卡，输错抖动+低音+剩余次数；`BreakEndPromptWindow` 5 秒倒计时改用环形倒数。

### Android（3 底栏 IA）
- **导航**：底栏 3 项（清单 / 日程 / 专注）；顶栏显示页面标题、在线状态点与设置入口；设置以全屏页打开并支持 `BackHandler` 返回；保留 `nanoneuro://` 所有路由（`OpenDeadline` → 日程·截止视图，`OpenSettings` → 设置页）。
- **清单**：智能视图/列表筛选、56dp 滑动任务行、长按操作弹层、底部撤销 Snackbar、我的一天清空庆祝。
- **日程**：顶部分段切换「日 / 周 / 截止」；周视图网格下方与日视图内包含「待排期」区域，支持长按拖拽待排期任务到周视图日期格；截止视图承接原 Deadline 甘特展示。
- **专注**：同款计时环、退场模式与方案分弧；当计时由电脑同步而来且电脑在线时显示「计时来自电脑」胶囊；Windows 联动卡片按钮采用三态闭环反馈。

---

## 10. 跨端联动体验

1. **安静在场**：两端标题栏/顶栏均展示紧凑的设备在线点，同步静默进行，仅在失败或冲突时以 Banner 浮现。
2. **三态闭环远程控制（Android → Windows）**：
   - **发送中**：按钮内展示紧凑加载指示，禁用重复点击。
   - **已生效**：收到电脑回传的目标 `timer_state` 或 `remote_verify_result` 成功回执后，展示「电脑已执行」持续 `1.5s` + `CONFIRM` 触觉；电脑端弹出「来自手机的操作」轻提示。
   - **超时失败**：`5s` 未收到确认回执，转为「未收到电脑响应 · 重试」+ `error` 音效与 `REJECT` 触觉。

---

## 11. 无障碍基线

- **对比度**：正文与交互文字满足 WCAG AA（≥ 4.5:1），大号文字与图形控件 ≥ 3:1。
- **键盘与焦点（Windows）**：全功能键盘可达，焦点环为 `2px` 品牌主色并匹配控件圆角。
- **大字号适配（Android）**：支持系统字体缩放至 `200%` 不裁切、不重叠。
- **读屏标签**：所有纯图标按钮提供明确 `AutomationProperties.Name` / `contentDescription`。
- **减少动态效果**：两端统一检测并降级动画。

---

## 12. 工程实现映射

| 设计 Token | Windows XAML / C# | Android Kotlin / Compose |
|---|---|---|
| `color.brand.500 / 300` | `SystemAccentColor` / `BrandPrimaryBrush` | `MaterialTheme.colorScheme.primary` |
| `color.focus.500 / 400 / 700` | `FocusBrush` / `FocusTextBrush` / `FocusSubtleBrush` | `LocalNanoColors.current.focus` / `focusText` / `focusSubtle` |
| `color.semantic.danger` | `DangerBrush` / `BarOverdueBrush` | `LocalNanoColors.current.overdue` / `colorScheme.error` |
| `color.semantic.warning` | `WarningTextBrush` / `WarningFillBrush` | `LocalNanoColors.current.soon` / `soonFill` |
| `color.semantic.done` | `DoneBrush` / `BarDoneBrush` | `LocalNanoColors.current.done` / `barDone` |
| `color.neutral.*` | `NeutralBgBrush` / `NeutralSurfaceBrush` / `NeutralText1Brush`… | `MaterialTheme.colorScheme.background` / `surface` / `onSurface`… |
| `typography.*` | `AppFontFamily` + `DisplayTimerTextStyle` / `TitleLTextStyle`… | `NanoTypography` (`HarmonyFontFamily`) |
| `motion.springs.*` | `MotionHelper.CreateGentleSpring` / `Responsive` / `Soft` | `NanoMotion.GentleSpring` / `ResponsiveSpring` / `SoftSpring` |
| `sound.*` | `SoundService.PlayComplete()` / `PlayPhase()` / `PlayError()` | `SoundPlayer.playComplete()` / `playPhase()` / `playError()` |
