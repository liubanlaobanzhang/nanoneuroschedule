# 动效失效排查与修复记录

> 记录人：WorkBuddy（本轮接手）
> 时间：2026-12-05 23:48 – 2026-12-06 00:10
> 范围：`NanoNeuro WorkBench` Windows 端（WinUI 3 / WindowsAppSDK 1.6，`net10.0-windows10.0.26100.0`）
> 结论先说：**不是曲线不好看、不是时长不对、不是缺动画——是一行"保护性判断"把所有变换类动效全部判死了。**

---

## 一、一句话根因

`Helpers/MotionHelper.cs` 里的 `EnsureCompositeTransform` 写着：

```csharp
if (element.RenderTransform is not null)
{
    // Do not overwrite custom transforms (e.g., TranslateTransform on selection indicators).
    return null;
}
```

看起来很像"尊重调用方自定义变换"的谨慎代码。

问题是：**WinUI 3 的 `UIElement.RenderTransform` 永远不为 `null`**。任何元素（包括 `new Grid()`）默认都挂着一个**单位 `MatrixTransform`**。

于是这段代码对**每一个**元素都命中 `return null`，而它是下面所有动效的唯一入口：

| 依赖它的动效 | 实际表现 |
| :--- | :--- |
| 按压微缩（0.97 / 0.99） | 完全不动 |
| 滑入 / 滑出（Tab 切换、胶囊、Toast、列表上浮、待排期栏…） | **只剩 `Opacity` 淡入淡出，位移全丢** |
| 折叠箭头旋转（0° ↔ 90°） | 箭头永远不转 |
| 甘特条 `ScaleX 0.04 → 1` 交错展开 | 不展开 |
| 番茄点 / 启停图标 `PlayPopIn` | 不弹 |
| 7 日块拖拽悬停 `Scale 1.03` | 不缩放 |

用户看到的"很多动效没生效"，本质是**一整类动效（变换类）集体消失，只剩透明度类还活着**。这也解释了为什么"看起来做了很多，但就是不对"。

---

## 二、探针实测证据

在 `MainWindow` 里临时挂了一段探针（验证后已删除），把真实属性值打出来。

### 2.1 修复前

```
PROBE TitleTimerCapsuleButton: ScaleTransition=null RenderTransform=MatrixTransform
PROBE freshGrid:               ScaleTransition=null RenderTransform=MatrixTransform
PROBE AnimationsEnabled=True
```

- 一个**刚 new 出来、没进视觉树**的 `Grid`，`RenderTransform` 就已经是 `MatrixTransform`。
- 动效总开关是 `True`（系统「动画效果」开着，`AppDataStore.AnimationsEnabled=True`）——所以不是"用户把动画关了"。

### 2.2 修复后（同一段探针）

```
PROBE scale-start  rt=CompositeTransform scaleX=1
PROBE scale-mid               scaleX=0.9158265590667725
PROBE scale-end               scaleX=0.8999999761581421

PROBE slide-mid Y=2.978769063949585
PROBE slide-end Y=0
```

按压 `1 → 0.9158 → 0.9`、滑入 `18 → 2.98 → 0`，曲线在真实插值。动效是活的。

### 2.3 待排期栏收展（本轮新做）

```
BPROBE start        w=280.0 vis=Visible  op=1.00
BPROBE collapse-mid w=275.1              op=0.35
BPROBE collapse-end w=280.0 vis=Collapsed
BPROBE expand-mid   w=233.5              op=0.81
BPROBE expand-end   w=280.0 vis=Visible
```

### 2.4 7 日选中框滑动

```
BPROBE week-indicator x=487.5 w=132.2 vis=Visible   （240ms 缓动中途采样，正在从旧列滑向新列）
```

---

## 三、为什么前几轮"改了还是不对"

以下为**基于代码、日志、文档的推断**，不是猜测式甩锅，证据都在仓库里：

1. **崩溃被"修"成了静默失效。**
   `bin/.../nanoneuro_startup.log` 里留着一条历史异常：

   ```
   Access denied. Calling RenderTransform API is not allowed on this object at this time,
   as this object currently has the ScaleTransition property in use.
      at MotionHelper.EnsureCompositeTransform(...)  element.RenderTransform = ct
      at MotionHelper.PlaySlideFadeIn(...)
      at MainWindow.UpdateTimerCapsule()
   ```

   说明有一版实现真的去赋值 `RenderTransform`，撞上了 WinUI 的 `ScaleTransition` 互斥检查并抛异常。之后的处理不是"先释放 `ScaleTransition` 再赋值"，而是加了 `is not null → return null` 这道闸——**崩溃没了，动效也没了**。日志不再报错，于是看起来"已经修好"。

2. **文档先于实现"完成"。**
   `plans/motion.md` 与 `docs/STAGE3_ANIMATION_HANDOFF.md` 把 M1–M11 全部写成"已实现"，时长/曲线/代码位置一应俱全。但**没有任何一条记录了实测数值**。纸面验收通过，实机没跑。

3. **改的都是"看起来像原因"的地方。**
   时长 240→220、曲线 Cubic→Exponential、加 `OpacityTransition`、加 `BrushTransition`……这些都属于"效果不够细腻"层面的调整。真正的问题是**动画根本没开始**，调曲线等于给没通电的灯换灯泡。

4. **异常被全局吞掉，没人看见。**
   `App.UnhandledException` 只写日志不弹窗。`PointerPressed` 里抛的异常、`Loaded` 里抛的异常，全都安静地进 log，界面表现为"点了没反应"。

> 一句话点评：**这不是"调参没调好"，是"入口写错了"。前面每一轮都在给一扇锁着的门刷漆。**

---

## 四、本轮改动清单

### 4.1 `Helpers/MotionHelper.cs`（核心）

| 改动 | 说明 |
| :--- | :--- |
| 重写 `EnsureCompositeTransform` | ① 已是 `CompositeTransform` → 复用；② 是**单位 `MatrixTransform`**（WinUI 默认值）→ 替换成 `CompositeTransform`；③ 是其它自定义变换（XAML 里的 `TranslateTransform` 等）→ 才返回 `null` 交给调用方 |
| 新增 `IsDefaultTransform` | 用 `MatrixTransform.Matrix.IsIdentity` 精确识别"默认值"，而不是"非 null 就当自定义" |
| 新增 `TrySetRenderTransform` + 兜底 | 赋值 `try/catch`；若控件带隐式 `ScaleTransition` / `TranslationTransition` / `RotationTransition`，先释放再重试，**不再抛异常、也不再静默放弃** |
| 新增 `AttachHoverTransition` | 悬停底色过渡必须在**控件模板应用之后**注入。现在 `AttachPressFeedback` 会顺带调用它：已加载立即注入，未加载挂 `Loaded` 一次性注入。修掉了"任务行 / 甘特行 / 待排期卡里后建的图标键没有 120ms 悬停过渡"的缺口 |

> 这一处改动，直接让 M1 / M5 / M6 / M7 / M8 / M9 / M10 / M11 里所有变换类动效从"不存在"变成"存在"。

### 4.2 `Views/SchedulePage.xaml` + `.xaml.cs`（待排期栏）

| 改动 | 说明 |
| :--- | :--- |
| 列宽 `280 → Auto`，由 `BacklogRailBorder.Width` 驱动 | 原来 `BacklogColumn.Width = 0/280` 是**瞬间跳变**，左侧议程卡会"啪"地变宽，和规范要求的"平滑展开/收起"不符 |
| 收展时联动 `Width` + `TranslateX(28↔0)` + `Opacity` | `Width` 用 `EnableDependentAnimation` 补间（200ms 展开 / 170ms 收起），位移与淡入用合成属性 |
| 加 `Clip` + 内层 `MinWidth="254"` | 宽度收窄时内容不重排、不溢出，只被裁切 |
| 新增 `BacklogRailBorder_SizeChanged` | 每帧同步裁剪矩形 |
| 新增 `_isBacklogAnimating` 守卫 | 动画期间到来的 `DataChanged` 全量刷新不再抢走 `Storyboard`、不再把宽度重置回 280 |
| 收尾顺序修正 | 先 `Collapsed` 再恢复 `Width=280`，否则收起动画最后一帧会闪一下全宽面板 |

### 4.3 `MainWindow.xaml.cs`（URI 确认逻辑，按你的新要求）

| 改动 | 说明 |
| :--- | :--- |
| 仅 `UriRouteAction.CreateTask` 弹确认对话框 | 其余路由（打开清单 / 时间安排 / Deadline / 专注 / 设置 / 完成任务）**直接执行**，结果用右下角 Toast 反馈 |
| 校验失败仍然弹错误对话框 | 参数非法时不静默失败 |

---

## 五、验收方式（可复现）

1. **构建前先停进程**，否则 `MSB3021`（exe 被占用）：
   ```powershell
   Stop-Process -Name NanoNeuroSchedule -Force -ErrorAction SilentlyContinue
   dotnet build src\NanoNeuroSchedule\NanoNeuroSchedule.csproj -c Debug -p:Platform=x64
   ```
2. **看异常日志**：`bin\x64\Debug\net10.0-windows10.0.26100.0\nanoneuro_startup.log` 应为空。
3. **逐页冒烟**（现在不会再被确认框挡住）：
   ```
   nanoneuro://tasks
   nanoneuro://schedule
   nanoneuro://deadline
   nanoneuro://focus
   ```
4. **肉眼验收点**（按规范逐条）：
   - Tab 切换：新页面从下方 18px 滑入 + 淡入，不是硬切
   - 任意按钮：按下有 0.97 回弹；悬停底色 120ms 渐变
   - 任务行：悬停底色渐变、右侧操作按钮 140ms 淡入
   - 项目清单：分组箭头真的会转 90°，内容原地展开而不是整页闪
   - 时间安排：切单日/整周有淡滑；待排期栏是"推拉"出来而不是瞬间占位
   - Deadline：切 1 周/2 周时甘特条从左侧逐行展开（每行错开 25ms）
   - 专注模式：阶段胶囊滑动、番茄点弹入、标题栏计时图标呼吸但**不随每秒 Tick 抽搐**

本轮实测结果：四个页面遍历，`App.UnhandledException` 零条，窗口持续 `Responding=True`。

---

## 六、给后来者的一句话

在 WinUI 3 里判断"这个元素有没有自定义变换"，**不能用 `RenderTransform is not null`**。要么判断 `is MatrixTransform { Matrix.IsIdentity: true }`，要么干脆只用 `UIElement.Scale` / `Translation` / `Rotation` 这套合成属性。

以及：**动效这种东西，"代码写了"不等于"动效存在"。** 至少要像第二节那样，把属性值打出来看一眼。

> 附：`plans/motion.md` 已同步更新为实测版本，并新增了「关键实现约束」与「验收清单」两节，避免下一个人再踩同一个坑。

---

# 第二轮：6 项体验修复（v0.8.0）

## 1. 专注模式胶囊切换"中间那段"异常

**症状**：点「短休息」时，胶囊不是滑过去，而是"啪"地出现在目标位置；切换瞬间新激活的标签还会短暂看不见。

**根因（两个叠在一起）**：

1. `RefreshUi` 在调 `UpdatePhaseSelectionPill` 之前先执行了 `PhaseSwitcherHost.UpdateLayout()`。
   强制布局改变了三个按钮的宽度 → `PhaseSwitcherHost_SizeChanged` 同步触发 →
   此时 `_isPillAnimating` 还是 `false`，于是走 `UpdatePhaseSelectionPill(animate: false)`
   **把胶囊的 X / Width 直接吸附到终点**，并刷新了 `_lastPillX/_lastPillW`。
   紧接着外层真正要动画的那次调用里，`fromX == targetX`、`fromW == targetW` → `moved == false` → 直接 return。
   **动画的起点被自己抹掉了。**
2. 激活样式（`TextOnAccent`）在动画开始前就套上了。深色主题下 on-accent 是黑字，
   胶囊还没到，新标签已经变成黑字落在深色底上 → 约 200ms 不可读。

**探针证据**：

```
修复前  t0   x=56.0 w=65.1 anim=False
        t40  x=56.0 w=65.1 anim=False     ← 完全没动
        t130 x=56.0 w=65.1 anim=False

修复后  t0   x=0.0  w=52.0 anim=True
        t40  x=34.2 w=60.0 anim=True      ← 正在插值
        t130 x=3.8  w=52.9 anim=True
        t330 x=0.0  w=52.6 anim=False     ← 落位，active 前景色此时才生效
```

**修复**：

- 在样式切换与强制布局**之前**捕获胶囊当前 `X / Width`，作为显式起点传入；
- 新增 `_suppressPillLayoutSync`，在强制布局期间屏蔽 `SizeChanged` 的吸附；
- 过渡期间三个分段统一使用常规前景色，`Storyboard.Completed` 里再落 active 样式；
- `PhaseSwitcherHost_SizeChanged` 同时受 `_isPillAnimating` 与 `_suppressPillLayoutSync` 双重保护。

## 2. 冷启动「全部」页没有入场动画

**根因**：`NavigateFrameTo` 里 `int dir = ContentFrame.Content is null ? 0 : Math.Sign(...)`。
冷启动时 `ContentFrame.Content` 为 `null` → `dir == 0` → `if (dir != 0 && ...)` 整段跳过。

**修复**：新增 `_firstPageEntrancePending`，首次导航只打标记，等 `RootContainer.Loaded`
（页面已实现）再播 `Y 14 → 0` + `Opacity 0 → 1`，`240ms`。
同时给 `MotionHelper.RunWhenReady` 加了 900ms 兜底定时器：万一元素始终不触发 `Loaded`，
也不会永远停在 `Opacity 0` 的起始态。

## 3. 7 日块悬停白色遮罩 → 改为上浮

**改动**：`PointerEntered` 不再切 `DayCardHoverStyle`（半透明白色填充 + 描边），
改成 `MotionHelper.AnimateTranslate(tile, 0, -2, 120)`；`PointerExited` 回落 `0`（`160ms`）。
新增的 `AnimateTranslate` 使用独立的 `TranslateToken / TranslateStoryboard`，
不会和按压缩放、落位弹入互相打断。拖拽投放时的强调样式（`DayCardSelectedStyle`）保留，它只在拖任务时出现。

## 4. 「添加任务」栏加宽 + 云母

- 外边距 `16,32,16,24` → `8,32,8,24`，总宽增加 `48px`（不再贴边，左右各留 24px）；
- 圆角 `12 → 14`、内边距 `12,8 → 14,9`；
- 背景从 `AcrylicInAppFillColorDefaultBrush` 换成新增的 `MicaDockBrush`：
  `AcrylicBrush` + 低 `TintOpacity`（Light `0.22` / Dark `0.28`）+ 高 `TintLuminosityOpacity`，
  让窗口的 Mica 壁纸透上来；`FallbackColor` 保证不支持亚克力时仍有正确底色；
- 三套 `ThemeDictionaries`（Light / Dark / HighContrast）都补齐，高对比度下退化为纯色。

## 5. 滑动条压住内容

**根因**：WinUI 3 的滚动条是浮层，默认贴在 `ScrollViewer` 右边缘，而列表内容没有右侧留白，
所以滚动条一出现就压在任务行 / 日期列上。

**修复**：给列表类滚动容器统一加右侧留白 `10–12px`：

| 位置 | 处理 |
| :--- | :--- |
| 项目清单 · 任务列表 | `ScrollViewer Padding="0,0,12,0"`（原 StackPanel 的 4px 让位） |
| 项目清单 · 文件夹列表 | `ScrollViewer Padding="0,0,10,0"` |
| 时间安排 · 议程 | `ScrollViewer Padding="0,0,12,0"` |
| 时间安排 · 待排期 | `ScrollViewer Padding="0,0,10,0"` |
| Deadline · 甘特图 | `ScrollViewer Padding="0,0,12,0"` **且** 表头 `WeekHeaderClipHost` 加 `Margin="0,0,12,0"`，表头与条形列继续逐列对齐 |
| 专注任务选择器 | `ScrollViewer Padding="0,0,10,0"` |
| 标题栏逾期 / 即将截止弹层 | `ScrollViewer Padding="0,0,10,0"` |

## 6. 版本号

`NanoNeuroSchedule.csproj`：`Version 0.7.0 → 0.8.0`，`AssemblyVersion / FileVersion → 0.8.0.0`。
实测产物 `FileVersion=0.8.0.0`。

---

# 第三轮：5 项需求（4 项实现 + 1 项评估不执行）

## 1. Deadline 默认隐藏已完成

`_hideCompleted` 默认值改为 `true`，`HideCompletedToggle.IsChecked="True"`。
实测：`rows=5`（14 个带 DDL 的已完成任务被过滤）。

## 2. 1 周 ↔ 2 周：水平时间轴伸缩（第一版做错了）

**第一版错误**：把整个甘特卡片做了等比 `Scale`（1.04 / 0.96 → 1.0），这是"整块视图缩放"，不是时间轴。

**正确做法**：只动 `ScaleX`，原点放在左边缘 `(0, 0.5)`（时间轴起点）：

```csharp
double ratio = (double)_spanDays / previousSpanDays;   // 14/7 = 2.0，7/14 = 0.5
float fromScaleX = (float)Math.Clamp(ratio, 0.66, 1.5);
MotionHelper.PlayScaleX(GanttContentHost, fromScaleX, 240ms, origin: (0, 0.5));
```

- 1 周 → 2 周：`ScaleX 1.5 → 1.0`，列宽被压窄，时间轴**收缩**；
- 2 周 → 1 周：`ScaleX 0.66 → 1.0`，列宽被拉宽，时间轴**放大**；
- `ScaleY` 恒为 1；比值钳制在 `0.66–1.5`，避免 `2.0 / 0.5` 带来的首帧跳变；
- 卡片 `Border` 加 `Clip`（`GanttCardClipRect` + `SizeChanged`），缩放期间内容不会溢出圆角边框；
- 同时**去掉了切密度时重放逐行展开**（`_animateBarsReveal` 只留给首次加载）。

实测：

```
AXIS 1to2-mid scaleX=1.140 scaleY=1.000   → 1to2-end scaleX=1.000 scaleY=1.000
AXIS 2to1-mid scaleX=0.905 scaleY=1.000   → 2to1-end scaleX=1.000 scaleY=1.000
```

`ScaleY` 全程 1.000，确认是纯水平轴动画。

## 3. 项目清单支持拖拽排序

原有代码里其实已经挂了 `CanDrag`，但：① 没有任何插入位置反馈；② `ReorderTask` 默认 `syncFolder: true`，
拖一下就**把任务挪进目标行所在的列表**——这不像"排序"，更像"误操作"。

改动：

- `DataService.ReorderTask(source, target, insertAfter, syncFolder)`：删除源项后**重新定位锚点**再插入，
  支持"插到目标之前 / 之后"；默认 `syncFolder: false`（纯排序，移动列表请用右键菜单）。
- 每行包一层 `Grid`，内置一条 2px 的 `InsertIndicatorStyle` 指示线（主题色，跟随主题）；
- `DragOver` 按指针在行的上半 / 下半决定插到前面还是后面，并显示 `DragUIOverride` 提示「放到这里」；
- `DragLeave` 只在指针真正离开该行时才隐藏指示线（`DragLeave` 会从子元素冒泡，需判断坐标）；
- 若当前是 `ddl / important / created` 排序，拖拽落位会自动切回「默认排序」，否则排序键会覆盖手动顺序。

## 4. 已完成任务分页加载（每页 10 条）

目标（降低内存/视觉树开销）可以实现：列表本来就只渲染可见行，限制渲染条数即可。

- `CompletedPageSize = 10`，`_completedVisibleCount` 控制当前页大小；
- 「已完成」智能视图：只渲染前 10 条，末尾追加「加载更多（剩余 N）」按钮，点击 `+10` 并刷新；
- 「已完成」折叠分组（我的一天 / 各列表底部）：同样按 10 条分页，避免展开瞬间把整个归档全部实例化；
- 切换视图 / 列表 / 搜索词时（`_lastViewKey` 变化）自动重置为 10 条。

实测：

```
PAGE completed-view children=11  last=加载更多（剩余 5）  visibleCount=10
PAGE after-load-more children=15 last=Grid                visibleCount=20
```

## 5. 任务表改用 MySQL：评估结论 —— 不执行

**能实现，但不该实现。** 理由按重要性排列：

| 维度 | 结论 |
| :--- | :--- |
| **速度** | 反而更慢。当前是启动时读一个 ~20KB JSON（<5ms）后**全量驻留内存**，之后所有读取都是内存操作、零 IO。MySQL 每次都要连接（TCP/命名管道 + 认证握手 5–20ms）+ 查询解析 + 结果集反序列化。21 条数据下差距是数量级反向的。 |
| **稳定性** | 反而更差。MySQL 是**独立服务进程**：服务没启动、端口占用、版本升级、密码轮换、机器休眠后连接失效，任意一条都会让应用直接打不开。当前写入是 `临时文件 → File.Move` 原子替换 + 启动时 `.bak` 备份，崩溃不会写坏数据。 |
| **部署** | 自包含、免安装、单文件目录就能跑的桌面应用，会变成"必须先装一个 MySQL 服务"。 |
| **并发** | 单用户单进程，没有并发写入场景，MySQL 的事务/锁/索引优势用不上。 |
| **同步** | 跨设备同步已有 `WorkCenterSyncService`；把 MySQL 放到**服务端**才合理，塞进客户端没有收益。 |

**如果目标是"更快的读写 + 更稳的存储"**，正确选项是 **SQLite**（`Microsoft.Data.Sqlite`，嵌入式、零安装、单文件、ACID、十万级行仍然轻松）：
它能真正减少大数据量下的启动解析时间，且不引入服务依赖。当前数据量（21 条 / 20KB）下连 SQLite 都不会有可感知提升，
所以本轮**不改存储层**；需要的话可以单独开一轮做 SQLite 迁移（含 JSON→SQLite 一次性导入与回滚方案）。


