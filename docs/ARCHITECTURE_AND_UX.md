# NanoNeuro WorkBench 架构设计与 UI 实现文档

> 本文档完整记录技术栈选型、目录结构、数据持久化、URI 交互规范、WebAuthn/PIN 锁定机制以及 **Stage 2（NanoNeuro Calm UI）** 设计系统与主题切换架构约束。

---

## 1. 技术栈选型结论

| 维度 | 选型 | 说明 |
| --- | --- | --- |
| 开发语言与运行时 | C# / .NET 10 (`net10.0-windows10.0.26100.0`) | 开发迭代效率高、与 WinUI 3 / WinRT 互操作成熟、易于后续维护 |
| UI 框架 | WinUI 3 (`Microsoft.WindowsAppSDK 1.6`) | 原生 Windows 11 Fluent 控件体系 + 自包含部署 (`WindowsAppSDKSelfContained`) |
| 协议与单实例 | 自定义协议 `nanoneuro://` + `AppInstance` 单实例重定向 | 同时兼容 MSIX 与 Unpackaged（启动时写入 `HKCU\Software\Classes\nanoneuro`） |
| 本地持久化 | JSON (`System.Text.Json`) | 存储于 `ApplicationData.Current.LocalFolder\nanoneuro_data.json`（非打包模式回退至 `%LocalAppData%\NanoNeuroSchedule`） |
| 托盘与底层交互 | 原生 Win32 P/Invoke (`shell32.dll`, `user32.dll`, `gdi32.dll`, `webauthn.dll`) | 零额外第三方托盘/安全库依赖，稳定可控 |

---

## 2. 目录结构

```text
NanoNeuroSchedule/
├── NanoNeuroSchedule.sln
├── README.md
├── plans/
│   └── task.md                       # Stage 2 NanoNeuro Calm UI 实施计划
├── docs/
│   ├── ARCHITECTURE_AND_UX.md
│   └── STAGE3_ANIMATION_HANDOFF.md   # Stage 3 动画设计交接文档（接入点、避坑约束、验收指南）
└── src/NanoNeuroSchedule/
    ├── NanoNeuroSchedule.csproj
    ├── Package.appxmanifest          # MSIX 清单与 nanoneuro:// 协议声明
    ├── app.manifest                  # DPI Awareness (PerMonitorV2)
    ├── Program.cs                    # 自定义入口：AppInstance 单实例 + 协议参数捕获
    ├── App.xaml / App.xaml.cs        # 全局服务容器、主题资源合并、托盘与置顶悬浮窗调度
    ├── MainWindow.xaml / .cs         # Mica 窗口壳层、自定义标题栏、计时胶囊、Toast 与沉浸式全屏锁屏
    ├── Assets/                       # 原创品牌图标（AppIcon.ico / .png 与 MSIX 瓷贴资源）
    ├── Themes/
    │   ├── Colors.xaml               # Neuro Indigo 品牌色覆盖 + 语义色 ThemeDictionaries + 夜空渐变
    │   └── Styles.xaml               # 控件/卡片/圆形复选框/甘特条/文本/图标统一样式库
    ├── Helpers/
    │   ├── WindowHelper.cs           # HWND / AppWindow / DPI 自适应 1100×800 居中 / 标题栏主题色 / 全屏 / 置顶工具
    │   ├── FontHelper.cs             # GDI 系统字体枚举、快速定位过滤与全树字体注入（跳过 FontIcon / 等宽）
    │   ├── Ui.cs                     # 动态 UI 构建辅助（Style 查找、8 色列表调色板、相对日期与紧迫度）
    │   └── TaskRowFactory.cs         # 跨页面复用任务行工厂（勾选、元信息、悬停动作、右键菜单）
    ├── Controls/
    │   └── TaskDetailDrawer.xaml/.cs # 全局自动保存任务详情抽屉（任意选项卡点击任务行均可呼出）
    ├── Models/
    │   ├── FolderItem.cs             # 文件夹分类模型（含 8 色 ColorIndex）
    │   ├── TaskItem.cs               # 任务模型（开始时间、排期日期、DDL、重要/完成状态）
    │   ├── FocusSettings.cs          # 番茄钟时长、PIN 哈希、Passkey 凭证元数据
    │   ├── AppDataStore.cs           # 根持久化对象（含 AppTheme 偏好）
    │   └── UriRouteCommand.cs        # URI 解析结果模型
    ├── Services/
    │   ├── DataService.cs            # JSON 读写、首次运行示例数据种子、CRUD 与变更事件
    │   ├── SoundService.cs           # 任务完成「叮~」合成音效 + 自定义音频导入至 /music 播放
    │   ├── FocusTimerService.cs      # 番茄钟计时状态机与强制全屏锁状态
    │   ├── SecurityAuthService.cs    # Windows webauthn.dll P/Invoke + 6 位 PIN 加盐 SHA-256
    │   ├── TrayIconService.cs        # Win32 Shell_NotifyIconW + 程序化绘制番茄图标
    │   └── UriNavigationService.cs   # nanoneuro:// 协议解析器
    └── Views/
        ├── TasksPage.xaml / .cs      # 选项卡 1：项目清单（四智能视图 + 彩色列表 + 自动保存抽屉）
        ├── SchedulePage.xaml / .cs   # 选项卡 2：时间安排（7 列等宽圆角日期块 + 完成进度环）
        ├── FocusPage.xaml / .cs      # 选项卡 3：专注模式（260px 进度环 + 番茄点阵 + 设置式辅助卡）
        ├── DeadlinePage.xaml / .cs   # 选项卡 4：Deadline 大事件周甘特卡片
        ├── SettingsUriPage.xaml / .cs# 设置：外观主题切换 + Passkey/PIN 管理 + URI 调试台
        └── MiniTimerWindow.xaml / .cs# DesktopAcrylic 置顶番茄钟紧凑悬浮窗
```

---

## 3. 自定义 URI 交互协议规范（`nanoneuro://`）

所有外部通过 `nanoneuro://...` 唤起的请求都会经由 `Program.cs` 重定向至主实例，最终交由 `MainWindow.ExecuteUri(string)` 分发：

| 路由 | 参数 | 行为 |
| --- | --- | --- |
| `nanoneuro://tasks` | `folder`（可选，文件夹名称、GUID 或 `all`/`completed`/`myday`/`important`） | 切换到「项目清单」，若指定名称不存在则自动新建并选中 |
| `nanoneuro://task/new` | `title`（必填）、`folder`、`start`、`planned`、`ddl`、`notes`（均为可选，日期支持 ISO 8601） | 直接新建任务（若目标列表名称不存在则自动新建）并跳转至对应列表 |
| `nanoneuro://task/complete` | `id`（必填，任务 GUID） | 将指定任务标记为已完成 |
| `nanoneuro://schedule` | `date`（可选，`YYYY-MM-DD`） | 切换到「时间安排」并定位到目标日期所在周 |
| `nanoneuro://focus` | `taskId`（GUID）、`minutes`（整数）、`topmost`（bool）、`fullscreen`（bool）、`autostart`（bool） | 打开「专注模式」，绑定任务/时长/悬浮窗，支持自动启动与强制全屏 |
| `nanoneuro://deadline` | `week`（可选，`YYYY-MM-DD`） | 切换到「Deadline」并定位到对应事件周 |
| `nanoneuro://settings` | 无 | 打开外观、安全验证与 URI 调试设置页 |

### 示例
- `nanoneuro://task/new?title=提交课程报告&folder=学习与研究&planned=2026-12-02&ddl=2026-12-04T22:00`
- `nanoneuro://focus?minutes=45&topmost=true&autostart=true`
- `nanoneuro://focus?minutes=25&fullscreen=true&autostart=true`

---

## 4. 专注模式：强制全屏解锁与安全机制

1. **锁定行为（`MainWindow.OnForcedFullscreenLockChanged`）**
   - 切换 `AppWindow` 为 `AppWindowPresenterKind.FullScreen`。
   - 隐藏自定义标题栏与常规导航壳层，展示强制 `RequestedTheme="Dark"` 的深色夜空沉浸覆盖层 `ForcedFullscreenOverlay`（280px 环形倒计时、当前专注任务卡、暂停/完成控制与右侧独立解锁卡）。
   - 拦截 `AppWindow.Closing`，在未通过验证前阻止关闭窗口。
   - 当倒计时自然归零时自动解除锁定。
2. **主解锁方案：Windows WebAuthn Passkey（`Services/SecurityAuthService.cs`）**
   - 直接 P/Invoke 调用系统 `webauthn.dll`：
     - `WebAuthNGetApiVersionNumber` / `WebAuthNIsUserVerifyingPlatformAuthenticatorAvailable`
     - `WebAuthNAuthenticatorMakeCredential`（注册本地 Windows Hello 或外部 FIDO2 安全密钥，保存 `CredentialId`）
     - `WebAuthNAuthenticatorGetAssertion`（强制全屏解锁时唤起 Windows 安全验证对话框）
   - 在后台线程调用并传入主窗口 `HWND`，避免阻塞 UI 线程。
3. **兜底解锁方案：6 位自定义数字密码**
   - 使用 16 字节随机盐 + `SHA256` 哈希存储，校验采用 `CryptographicOperations.FixedTimeEquals`。
   - 首次初始化默认密码为 `123456`（`IsDefaultPin = true`），界面会提示用户前往设置页修改。

---

## 5. Stage 2：NanoNeuro Calm UI 设计系统与主题切换约束

Stage 2 在 `master` 分支独立构建了 **NanoNeuro Calm** 视觉语言，特点如下：

1. **色彩与语义 Token（[Themes/Colors.xaml](../src/NanoNeuroSchedule/Themes/Colors.xaml)）**
   - **Neuro Indigo** 品牌色通过覆盖 `SystemAccentColor` 与 `Light1–3` / `Dark1–3` 注入，让所有原生 Accent 控件自动跟随品牌色。
   - **Ember** 专注色（`FocusBrush` / `FocusSubtleBrush`）专用于番茄钟进度环、标题栏计时胶囊与专注入口。
   - 甘特条状态色（`BarActiveBrush` / `BarSoonBrush` / `BarOverdueBrush` / `BarDoneBrush`）、周末底纹（`WeekendShadeBrush`）、星标色（`StarBrush`）与当前时间线（`NowLineBrush`）均置于 `ThemeDictionaries`（`Light` / `Dark` / `HighContrast`）中。
   - 自定义列表拥有 8 色主题无关调色板（`Ui.FolderPalette`），存储在 `FolderItem.ColorIndex`。
2. **样式库与主题切换硬性约束（[Themes/Styles.xaml](../src/NanoNeuroSchedule/Themes/Styles.xaml)）**
   - 实时主题切换通过修改窗口根元素 `FrameworkElement.RequestedTheme` 实现（支持跟随系统 / 浅色 / 深色，持久化于 `AppDataStore.AppTheme` 并同步至 `MiniTimerWindow` 与系统标题栏按钮色）。
   - **核心约束**：C# 动态构建的控件**禁止**通过 `Application.Current.Resources["XxxBrush"]` 直接读取主题画刷（该方式只会拿到应用级启动主题，不会响应窗口级 `RequestedTheme` 切换）。所有动态元素的主题着色统一通过 `element.Style = Ui.S("StyleKey")` 引用 `Styles.xaml` 中带 `{ThemeResource ...}` Setter 的样式。
3. **窗口壳层与五大页面**
   - `MainWindow`：默认逻辑尺寸 `1100×800`（按 `GetDpiForWindow` 随显示器 DPI 自动缩放并钳位在工作区内）、48px 一体化自定义标题栏（含运行态计时胶囊）+ `MicaBackdrop` + 支持悬浮展开的 `LeftCompact` 侧边栏 + 全局任务详情抽屉（任意选项卡点击任务均可查看与自动保存修改）+ 右下角浮动 Toast + 双栏夜空沉浸锁屏。
   - `TasksPage` + `TaskRowFactory`：无框透明侧栏（我的一天 / 重要 / 全部 / 已完成 + 8 色自定义列表）、自定义圆形复选框、悬停动作与右键菜单、可折叠分组、展开式底部快速添加胶囊。
   - `SchedulePage`：顶部 7 日紧凑圆角概览条（显示完成环、日期徽章与列表色点，支持点击切换与拖拽落入排期）+ 下方宽敞双栏工作区（「单日 / 整周」全宽任务列表 + 可折叠「待排期」侧栏，支持跨日拖拽与一键排期），日期区间位于切周按钮左侧。
   - `DeadlinePage`：一体化大事件周甘特卡片、1 周 / 2 周分段切换（日期区间位于切周按钮左侧）、四色紧迫度图例、隐藏已完成开关，点击任意任务行或甘特条均可打开详情抽屉。
   - `FocusPage` / `MiniTimerWindow` / `SettingsUriPage`：260px 环形倒计时舞台、番茄点阵、Windows 11 设置式卡片、`DesktopAcrylic` 置顶小窗，以及设置页的主题切换、可搜索快速定位自定义字体选择器和 URI 协议调试台。

---

## 6. 署名 / Sign-off

- **Stage 1 架构与 UX 骨架**：Antigravity (Google DeepMind)
- **Stage 2 NanoNeuro Calm UI 规划**：Antigravity (Claude Opus)
- **Stage 2 NanoNeuro Calm UI 实现（`master`）**：Antigravity (Gemini 4)
- **审阅与产品方向**：NanoNeuroSchedule 项目发起人
- **最后更新**：2026-12-01
