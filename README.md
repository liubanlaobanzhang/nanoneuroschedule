# NanoNeuroSchedule

基于 **C# (.NET 10) + WinUI 3 (Packaged / MSIX)** 构建的 Windows 原生任务计划与专注力管理工具（类 Microsoft To-Do 体验 + 日历时间轴 + 番茄钟强制专注 + Deadline 大事件周）。

> **当前阶段：Stage 2 — Fluent 2 UI 视觉设计与全页面打磨已完成（分支 `GeminiDesign`）**  
> 在 Stage 1 UX 骨架基础上，接入了统一的 Fluent 2 设计系统（[Themes/Tokens.xaml](src/NanoNeuroSchedule/Themes/Tokens.xaml) / [Themes/Controls.xaml](src/NanoNeuroSchedule/Themes/Controls.xaml)）、自定义渐变圆角品牌图标、Mica / DesktopAcrylic 窗口材质、一体化自定义标题栏（含运行中番茄钟胶囊指示器）、圆形核销复选框、环形专注倒计时、大事件周多状态甘特条，以及 Windows 11 风格设置页与实时明暗主题切换。

---

## 核心功能一览

1. **选项卡 1：项目清单（`TasksPage`）**
   - 类 Microsoft To-Do 左侧「文件夹」分类管理（支持新建、重命名、删除，显示待办计数）与智能视图筛选（全部任务 / 今日计划 / 包含 Deadline）。
   - 支持新增、编辑、核销（勾选完成）、删除任务；可为每个任务设置**开始日期**、**排期日期（时间轴）**、**Deadline（日期 + 时间）**及备注。
   - 一键将任意任务「设为专注」并跳转至专注模式。

2. **选项卡 2：时间安排（`SchedulePage`）**
   - 横向日历时间轴，支持按周切换（上一周 / 今天 / 下一周）。
   - 每一天对应一个**圆角日期块（`CornerRadius="12"`）**，展示**当日任务完成比例（`已完成/总计` + 进度条）**，并在块内附带分配给当天的任务列表，支持**直接勾选核销**。
   - 下方联动展示选中日期的完整任务详情，支持为当天快速新建任务或分配已有未排期任务。

3. **选项卡 3：专注模式（`FocusPage` + `MiniTimerWindow` + `TrayIconService`）**
   - **番茄钟**：支持专注 / 短休息 / 长休息阶段切换、自定义分钟数及快捷预设（15 / 25 / 45 / 60 分钟）。
   - **专注的项目**：可绑定任意待办任务，专注时实时展示任务标题、所属文件夹、DDL 与备注，并支持直接核销。
   - **缩小到任务栏托盘（🍅）**：通过原生 Win32 `Shell_NotifyIconW` 在系统托盘绘制番茄图标，悬停显示剩余时间与当前任务，左键恢复主窗口，右键提供快捷菜单。
   - **置顶悬浮窗**：独立紧凑窗口（`OverlappedPresenter.IsAlwaysOnTop = true`），置顶显示倒计时、专注项目与暂停/恢复控制。
   - **强制全屏锁定**：切换主窗口至 `AppWindowPresenterKind.FullScreen` 并拦截窗口关闭事件；解除需通过 **Windows WebAuthn Passkey**（`webauthn.dll`）或 **6 位自定义数字密码**（初始默认 `123456`，加盐 SHA-256 存储）验证。

4. **选项卡 4：Deadline 展示（`DeadlinePage`）**
   - 页面顶部展示 **大事件周**（支持 1 周 / 2 周跨度及前后翻周），并标记当前时间线。
   - 下方按任务绘制横向时间**条**，直观体现每个任务的**开始时间 → Deadline** 区间与状态（进行中 / 已逾期 / 已完成）。

5. **自定义 URI 交互协议（`nanoneuro://`）**
   - 在 `Package.appxmanifest` 中原生注册 `nanoneuro://` 协议，配合 `AppInstance` 单实例重定向将外部调用路由到已运行窗口。
   - 内置「设置 → URI 交互调试台」，支持一键测试所有路由。详细协议规范见 [docs/ARCHITECTURE_AND_UX.md](docs/ARCHITECTURE_AND_UX.md)。

---

## 环境要求与构建运行

### 环境要求
- Windows 10 (19041+) 或 Windows 11
- .NET 10 SDK (`10.0.400+`)
- Windows 10/11 SDK (`10.0.26100.0`)
- Visual Studio 2022/2026（含「Windows 应用 SDK C# 模板」或 MSIX 打包工具，用于部署 Packaged 应用）

### 命令行构建
```powershell
dotnet restore src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -r win-x64
dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64
```

### 在 Visual Studio 中运行（推荐）
1. 打开 `NanoNeuroSchedule.sln`。
2. 选择 `Debug | x64` 与 `NanoNeuroSchedule (Package)` 启动配置。
3. 按 `F5` 部署并运行，MSIX 安装后 `nanoneuro://` 协议即自动在系统生效。

---

## 项目文档与接手指南

- 详细架构、数据模型、URI 协议表、WebAuthn 实现细节与 **Stage 2 UI 设计接手清单** 请参阅：[docs/ARCHITECTURE_AND_UX.md](docs/ARCHITECTURE_AND_UX.md)。

---

## 署名 / Sign-off

- **Stage 1 架构与 UX 骨架**：Antigravity (Gemini 4)
- **Stage 2 设计 Token 与图标奠基**：Antigravity (Claude Opus)
- **Stage 2 全页面 Fluent 2 UI 完善（`GeminiDesign` 分支）**：Antigravity (Gemini 4)
- **协作产品定义与需求确认**：NanoNeuroSchedule 项目发起人
- **最后更新**：2026-11-30
- **当前版本**：`v0.2.0-ui`
