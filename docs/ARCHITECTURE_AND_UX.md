# NanoNeuroSchedule 架构设计与 UX 接手文档

> 本文档面向后续接手开发或进行 **Stage 2（UI 视觉深化）** 的开发者，完整记录技术栈选型、目录结构、数据持久化、URI 交互规范、WebAuthn/PIN 锁定机制以及可替换的 UI 切入点。

---

## 1. 技术栈选型结论

| 维度 | 选型 | 说明 |
| --- | --- | --- |
| 开发语言与运行时 | C# / .NET 10 (`net10.0-windows10.0.26100.0`) | 开发迭代效率高、与 WinUI 3 / WinRT 互操作成熟、易于后续维护 |
| UI 框架 | WinUI 3 (`Microsoft.WindowsAppSDK 1.6`) | 原生 Windows 11 Fluent 控件体系 |
| 打包形态 | Packaged (MSIX) | 原生在 `Package.appxmanifest` 注册 `nanoneuro://` 协议并支持 `AppInstance` 单实例重定向 |
| 本地持久化 | JSON (`System.Text.Json`) | 存储于 `ApplicationData.Current.LocalFolder\nanoneuro_data.json`（非打包模式回退至 `%LocalAppData%\NanoNeuroSchedule`） |
| 托盘与底层交互 | 原生 Win32 P/Invoke (`shell32.dll`, `user32.dll`, `gdi32.dll`, `webauthn.dll`) | 零额外第三方托盘/安全库依赖，稳定可控 |

---

## 2. 目录结构

```text
NanoNeuroSchedule/
├── NanoNeuroSchedule.sln
├── README.md
├── docs/
│   └── ARCHITECTURE_AND_UX.md
└── src/NanoNeuroSchedule/
    ├── NanoNeuroSchedule.csproj
    ├── Package.appxmanifest          # MSIX 清单与 nanoneuro:// 协议声明
    ├── app.manifest                  # DPI Awareness (PerMonitorV2)
    ├── Program.cs                    # 自定义入口：AppInstance 单实例 + 协议参数捕获
    ├── App.xaml / App.xaml.cs        # 全局服务容器、托盘与置顶悬浮窗调度
    ├── MainWindow.xaml / .cs         # 顶栏 NavigationView + 强制全屏锁定覆盖层 + URI 路由执行
    ├── Helpers/
    │   └── WindowHelper.cs           # HWND / AppWindow / FullScreen / AlwaysOnTop 工具
    ├── Models/
    │   ├── FolderItem.cs             # 文件夹分类模型
    │   ├── TaskItem.cs               # 任务模型（开始时间、排期日期、DDL、核销状态）
    │   ├── FocusSettings.cs          # 番茄钟时长、PIN 哈希、Passkey 凭证元数据
    │   ├── AppDataStore.cs           # 根持久化对象
    │   └── UriRouteCommand.cs        # URI 解析结果模型
    ├── Services/
    │   ├── DataService.cs            # JSON 读写、首次运行示例数据种子、CRUD 与变更事件
    │   ├── FocusTimerService.cs      # 番茄钟计时状态机与强制全屏锁状态
    │   ├── SecurityAuthService.cs    # Windows webauthn.dll P/Invoke + 6 位 PIN 加盐 SHA-256
    │   ├── TrayIconService.cs        # Win32 Shell_NotifyIconW + 程序化绘制番茄图标
    │   └── UriNavigationService.cs   # nanoneuro:// 协议解析器
    └── Views/
        ├── TasksPage.xaml / .cs      # 选项卡 1：项目清单
        ├── SchedulePage.xaml / .cs   # 选项卡 2：时间安排（圆角日期块时间轴）
        ├── FocusPage.xaml / .cs      # 选项卡 3：专注模式
        ├── DeadlinePage.xaml / .cs   # 选项卡 4：Deadline 大事件周甘特条
        ├── SettingsUriPage.xaml / .cs# 设置：Passkey / PIN 管理 + URI 调试台
        └── MiniTimerWindow.xaml / .cs# 置顶番茄钟紧凑悬浮窗
```

---

## 3. 自定义 URI 交互协议规范（`nanoneuro://`）

所有外部通过 `nanoneuro://...` 唤起的请求都会经由 `Program.cs` 重定向至主实例，最终交由 `MainWindow.ExecuteUri(string)` 分发：

| 路由 | 参数 | 行为 |
| --- | --- | --- |
| `nanoneuro://tasks` | `folder`（可选，文件夹名称或 GUID） | 切换到「项目清单」，若指定 `folder` 则自动选中对应文件夹 |
| `nanoneuro://task/new` | `title`（必填）、`folder`、`start`、`planned`、`ddl`、`notes`（均为可选，日期支持 ISO 8601） | 直接新建任务并跳转至对应文件夹 |
| `nanoneuro://task/complete` | `id`（必填，任务 GUID） | 将指定任务核销为已完成 |
| `nanoneuro://schedule` | `date`（可选，`YYYY-MM-DD`） | 切换到「时间安排」并定位到目标日期所在周 |
| `nanoneuro://focus` | `taskId`（GUID）、`minutes`（整数）、`topmost`（bool）、`fullscreen`（bool）、`autostart`（bool） | 打开「专注模式」，绑定任务/时长/悬浮窗，支持自动启动与强制全屏 |
| `nanoneuro://deadline` | `week`（可选，`YYYY-MM-DD`） | 切换到「Deadline 展示」并定位到对应事件周 |
| `nanoneuro://settings` | 无 | 打开安全验证与 URI 调试设置页 |

### 示例
- `nanoneuro://task/new?title=提交课程报告&folder=学习与研究&planned=2026-12-02&ddl=2026-12-04T22:00`
- `nanoneuro://focus?minutes=45&topmost=true&autostart=true`
- `nanoneuro://focus?minutes=25&fullscreen=true&autostart=true`

---

## 4. 专注模式：强制全屏解锁与安全机制

1. **锁定行为（`MainWindow.OnForcedFullscreenLockChanged`）**
   - 切换 `AppWindow` 为 `AppWindowPresenterKind.FullScreen`。
   - 隐藏常规导航壳层，全屏展示 `ForcedFullscreenOverlay`（倒计时、当前专注任务、核销按钮、解锁区）。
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

## 5. Stage 2（UI 美化与视觉设计）实现说明（`GeminiDesign` 分支）

Stage 2 已完整落地原生 Windows 11 **Fluent 2** 视觉体系，所有设计 Token 与控件样式集中管理，同时完整兼容浅色、深色与高对比度系统主题：

1. **设计系统与图标资产**
   - [Themes/Tokens.xaml](../src/NanoNeuroSchedule/Themes/Tokens.xaml)：统一圆角（`8 / 12 / 16 / 999`）、间距、字体层级（`Segoe UI Variable Display`），以及基于 `ThemeDictionaries` 的语义色（番茄红 `TomatoBrush`、智能列表色 `SmartAllBrush / SmartCompletedBrush / SmartMyDayBrush`、沉浸锁屏渐变 `ImmersiveBackgroundBrush`）。
   - [Themes/Controls.xaml](../src/NanoNeuroSchedule/Themes/Controls.xaml)：可复用卡片样式（`CardBorderStyle` / `SettingsCardStyle`）、透明图标与胶囊按钮（`SubtleButtonStyle` / `IconButtonStyle` / `ChipButtonStyle`）、圆形主控按钮（`RoundAccentButtonStyle` / `RoundSecondaryButtonStyle`），以及 Microsoft To-Do 风格圆形核销复选框（`RoundCheckBoxStyle` / `SmallRoundCheckBoxStyle`）。
   - `Assets/AppIcon.ico` 与 `Assets/AppIcon.png`：蓝绿渐变圆角矩形 + 白色勾选环 + 番茄红焦点点，已绑定为应用 EXE 图标及窗口图标。
2. **窗口壳层与材质**
   - `MainWindow` 启用 `MicaBackdrop (BaseAlt)` + 一体化自定义标题栏（`ExtendsContentIntoTitleBar = true`），运行番茄钟时在标题栏右侧动态显示实时倒计时胶囊。
   - `MiniTimerWindow` 启用 `DesktopAcrylicBackdrop` + 顶部 3px 番茄红进度细条 + 圆形主控按钮。
   - 强制全屏锁定覆盖层采用 `ImmersiveBackgroundBrush` 渐变背景、240px 环形倒计时 `ProgressRing` 与卡片化 Passkey / 6 位密码解锁面板。
3. **四大核心视图与设置页**
   - **项目清单**：左侧 Fluent 2 导航栏（选中项 3px 垂直指示条 + 语义彩色 `Segoe Fluent Icons` + 实时 `AutoSuggestBox` 搜索）、圆形复选框 + 完成删除线 + 内联元信息、底部悬浮快速添加栏、右侧任务详情抽屉。
   - **时间安排**：7 列等宽响应式圆角日期块（`CornerRadius="16"`）、今日 Accent 胶囊、周末微着色、完成率进度条与块内迷你圆形核销框。
   - **专注模式**：分段胶囊阶段切换、244px 环形倒计时、经典三连圆形控制组（重置 / 64px 启停 / 缩至托盘）、Windows 11 设置风格悬浮与锁屏开关卡片。
   - **Deadline 展示**：一体化大事件周甘特卡片、四色紧急度图例（进行中 / 24h 内 / 已逾期 / 已完成）、周末微底纹、实时红线标记与悬停剩余时间提示。
   - **设置页**：Windows 11 Settings 卡片布局，新增**实时明暗主题切换**（跟随系统 / 浅色 / 深色）。

---

## 6. 署名 / Sign-off

- **Stage 1 架构与 UX 骨架**：Antigravity (Gemini 4)
- **Stage 2 设计 Token 与品牌图标**：Antigravity (Claude Opus)
- **Stage 2 全页面 Fluent 2 UI 实现（`GeminiDesign`）**：Antigravity (Gemini 4)
- **审阅与产品方向**：NanoNeuroSchedule 项目发起人
- **最后更新**：2026-11-30
