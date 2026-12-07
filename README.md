# NanoNeuro WorkBench

基于 **C# (.NET 10) + WinUI 3** 构建的 Windows 原生任务计划与专注力管理工具（类 Microsoft To-Do 体验 + 日历时间轴 + 番茄钟强制专注 + Deadline 大事件周）。

> **当前阶段：Calm v2 设计语言重构（`ClaudeDesign`）**
> 已基于 UX 地基重塑跨端 **NanoNeuro「Calm」v2** 设计交互语言（Windows WinUI 3 + Android Jetpack Compose）：湖蓝 Lake Blue 品牌色 + 珊瑚 Coral 专注色 + 双编码语义色、HarmonyOS Sans SC 共享品牌字体与防抖等宽计时数字、低回弹弹簧动效体系、四级反馈与 5 秒撤销、三套统一内置提示音、左侧响应式紧凑导航栏、专注退场模式、方案分弧计时环及 Android 3 底栏重组与三态远程控制反馈。完整规范、机器可读 Token 与交互预览见 [docs/design/NanoNeuro-Design-Language.md](docs/design/NanoNeuro-Design-Language.md)、[docs/design/tokens.json](docs/design/tokens.json) 与 [docs/design/preview.html](docs/design/preview.html)。

---

## 核心功能一览

1. **选项卡 1：项目清单（`TasksPage`）**
   - 类 Microsoft To-Do 左侧导航栏（智能视图：我的一天 / 重要 / 全部 / 已完成 + 8 色自定义列表，支持实时搜索、右键重命名/改色/删除及新建列表颜色选择器）。
   - 圆形复选框（完成删除线）、星标重要标记、悬停专注快捷按钮、右键上下文菜单（移动列表 / 切换我的一天 / 开始专注 / 删除）、可折叠列表分组与四种排序方式。
   - 底部快速添加栏支持内联列表 / 截止时间 / 排期日期胶囊选择器；右侧自动保存任务详情抽屉，编辑任意字段即时持久化。

2. **选项卡 2：时间安排（`SchedulePage`）**
   - 7 列等宽响应式圆角日期块时间轴（支持上一周 / 今天 / 下一周），顶部以确定进度环与计数展示当日完成比例，今日数字采用品牌色圆形徽章突出显示，周末柔和底纹区分。
   - 日期块内支持直接勾选完成；下方联动展示选中日期详情卡片，支持快速添加任务到当天或通过下拉菜单安排已有待办任务。

3. **选项卡 3：专注模式（`FocusPage` + `MiniTimerWindow` + `TrayIconService`）**
   - **番茄钟舞台**：分段阶段切换（专注 / 短休息 / 长休息）、260px 环形倒计时进度环、今日番茄完成点阵、三连圆形控制组（重置 / 64px 启停 / 缩至托盘）与快捷预设 / 自定义时长浮层。
   - **专注任务绑定**：带列表色点下拉绑定任务，实时显示截止紧迫度与备注，支持一键完成任务。
   - **缩小到任务栏托盘**：原生 Win32 `Shell_NotifyIconW` 托盘图标，悬停显示剩余时间与当前任务，左键恢复主窗口，右键快捷菜单。
   - **置顶悬浮小窗**：`DesktopAcrylicBackdrop` 紧凑置顶窗（320×132），带 40px 环形进度与启停/恢复按钮，实时跟随应用主题。
   - **强制全屏锁定**：深色夜空渐变沉浸覆盖层，含 280px 环形倒计时与独立解锁卡片；支持 **Windows WebAuthn Passkey**（`webauthn.dll`）或 **6 位数字密码**（默认 `123456`，加盐 SHA-256 存储）验证解锁。

4. **选项卡 4：Deadline 展示（`DeadlinePage`）**
   - 一体化大事件周甘特卡片（支持 1 周 / 2 周跨度、翻周、隐藏已完成筛选）。
   - 四色紧迫度图例（进行中 / 24 小时内 / 已逾期 / 已完成）、周末底纹、当前时间红线与首行圆点标记、区间外早/晚胶囊提示及完整悬停详情。

5. **自定义 URI 交互协议（`nanoneuro://`）与设置（`SettingsUriPage`）**
   - 原生支持 `nanoneuro://` 协议与单实例重定向；右下角浮动 Toast 通知。
   - 设置页提供**外观主题实时切换**（跟随系统 / 浅色 / 深色）、**自定义字体快速定位**、Passkey / 6 位密码管理、URI 协议调试台（支持一键复制与运行）及数据目录快捷打开。详细协议规范见 [docs/ARCHITECTURE_AND_UX.md](docs/ARCHITECTURE_AND_UX.md)。

---

## 环境要求与构建运行

### 环境要求
- Windows 10 (19041+) 或 Windows 11
- .NET 10 / 11 SDK
- Windows 10/11 SDK (`10.0.26100.0`)
- Visual Studio 2022/2026（可选）

### 命令行构建与运行
```powershell
dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64
src\NanoNeuroSchedule\bin\x64\Debug\net10.0-windows10.0.26100.0\NanoNeuroSchedule.exe
```

---

## 项目文档

- 详细架构、数据模型、URI 协议规范与 **Stage 2 NanoNeuro Calm UI 设计说明** 请参阅：[docs/ARCHITECTURE_AND_UX.md](docs/ARCHITECTURE_AND_UX.md)。
- **Stage 3 动画设计交接文档**（代码接入点、WinUI 3 / Composition 避坑红线、分层路线与验证方式）请参阅：[docs/STAGE3_ANIMATION_HANDOFF.md](docs/STAGE3_ANIMATION_HANDOFF.md)。

---

## 署名 / Sign-off

- **Stage 1 架构与 UX 骨架**：Antigravity (Google DeepMind)
- **Stage 2 NanoNeuro Calm UI 规划**：Antigravity (Claude Opus)
- **Stage 2 NanoNeuro Calm UI 实现（`master`）**：Antigravity (Gemini 4)
- **协作产品定义与需求确认**：NanoNeuro WorkBench 项目发起人
- **最后更新**：2026-12-01
- **当前版本**：`v0.2.0-ui`
