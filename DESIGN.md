---
version: alpha
name: Mist Slate & Quiet Cerulean
description: Soft organic calm meets high-density desktop command console for NanoNeuro WorkBench (WinUI 3).
---

# NanoNeuro WorkBench Design System

## Overview

**Mist Slate & Quiet Cerulean** defines the visual, spatial, typographic, and behavioral foundation for **NanoNeuro WorkBench**, a Windows native task, schedule, focus timer, and deadline console built on .NET 10 and WinUI 3.

The system pairs **soft organic calm** with **high-density workspace efficiency**:

- **Direct-to-workspace entry**: Every launch opens directly into live tasks, schedules, focus controls, or deadlines with zero marketing banner or decorative hero strip.
- **Calm, de-carded surfaces**: Instead of heavy drop shadows, bordered card cages, or bright category pills, interfaces use tonal layering over a subtle Windows 11 Mica backdrop (`window-backdrop`), clean `1px` hairlines (`outline-subtle`), and gentle mist-blue hover tints.
- **Equal first-class Light & Dark themes**: Both Daylight Mist (`light`) and Night Slate (`dark`) themes are tuned side by side for prolonged daytime and late-night work, meeting WCAG AA contrast (`>= 4.5:1` for text, `>= 3:1` for UI outlines and focus indicators).
- **Organic micro-spring feedback**: Controls respond within `140ms-240ms` using compositor-friendly transforms and opacity, accented by restrained damped spring settle curves on rail selection, completion checks, toggles, and trigger-anchored popovers.

For the complete per-view layout architecture, WinUI 3 Composition animation mapping, and multi-channel user feedback matrix, see `@docs/UI_MOTION_FEEDBACK_BLUEPRINT.md`.

## Colors

The palette avoids warm beige defaults and neon-dark tropes in favor of cool **Mist Slate** neutrals anchored by a single **Quiet Cerulean** interactive accent. Semantic colors (`danger`, `warning`, `success`) are strictly reserved for genuine task urgency, timer warnings, and auth/sync health.

- **Quiet Cerulean (`primary`)**: `#1D638A` in light mode and `#6BB6DB` in dark mode. Used for primary actions, active navigation indicators, active timer arcs, and focus rings.
- **Mist Slate Neutrals (`light` / `dark`)**: Cool blue-slate surfaces that eliminate glare in light mode (`#F7F9FB` primary canvas on `#EDF1F5` Mica frame) and maintain deep ink readability in dark mode (`#131A22` primary canvas on `#0E141B` Mica frame).
- **Semantic Status**: Muted crimson (`danger`) for overdue deadlines and destructive confirmations; warm amber (`warning`) for tasks due within 24 hours; mineral sage-teal (`success`) for completed states, active WebAuthn Passkeys, and paired sync connections.
- **Deep Sea Mist Night (`lock`)**: Dedicated low-luminance oceanic slate (`#091119` to `#0F1D2B`) used exclusively during forced full-screen focus lock so peripheral visual noise disappears.
- **Mineral Folder Dots (`folder`)**: Eight desaturated organic pigments used strictly as `6px` circular dots next to plain folder names. Never render folder colors as filled capsules or pill badges.

```yaml
colors:
  primary: "#1D638A"
  on-primary: "#FFFFFF"
  danger: "#B83834"
  warning: "#9A6012"
  success: "#26735B"
  light:
    window-backdrop: "#EDF1F5"
    surface: "#F7F9FB"
    surface-elevated: "#FFFFFF"
    surface-subtle: "#EEF2F6"
    surface-hover: "#E4EBF2"
    surface-pressed: "#D8E2EC"
    surface-selected: "#DCE9F2"
    outline: "#6D808F"
    outline-subtle: "#DCE3EA"
    on-surface: "#16202A"
    on-surface-secondary: "#4A5B6B"
    on-surface-muted: "#5B6D7D"
    primary: "#1D638A"
    primary-hover: "#175375"
    primary-pressed: "#12435F"
    on-primary: "#FFFFFF"
    primary-container: "#D9EBF5"
    on-primary-container: "#0F3D57"
    danger: "#B83834"
    danger-surface: "#FCECEB"
    on-danger-surface: "#7A1F1D"
    warning: "#9A6012"
    warning-surface: "#FAF2E4"
    on-warning-surface: "#6B4108"
    success: "#26735B"
    success-surface: "#E7F4EF"
    on-success-surface: "#154D3C"
  dark:
    window-backdrop: "#0E141B"
    surface: "#131A22"
    surface-elevated: "#1B242E"
    surface-subtle: "#17202A"
    surface-hover: "#222E3B"
    surface-pressed: "#2B3948"
    surface-selected: "#1D3242"
    outline: "#6F8294"
    outline-subtle: "#24303D"
    on-surface: "#E6EEF5"
    on-surface-secondary: "#9FB0C0"
    on-surface-muted: "#7E91A3"
    primary: "#6BB6DB"
    primary-hover: "#82C4E3"
    primary-pressed: "#54A3CA"
    on-primary: "#081B26"
    primary-container: "#1A3A4D"
    on-primary-container: "#C9E8F7"
    danger: "#EE837D"
    danger-surface: "#3B1E20"
    on-danger-surface: "#FCDAD8"
    warning: "#E5B567"
    warning-surface: "#362A17"
    on-warning-surface: "#F7E3BE"
    success: "#6BC4A6"
    success-surface: "#17332A"
    on-success-surface: "#CBEFE2"
  lock:
    backdrop: "#091119"
    backdrop-glow: "#0F1D2B"
    surface: "#121E2A"
    outline: "#26384A"
    on-surface: "#EAF2F8"
    on-surface-muted: "#8EA4B8"
    arc-active: "#6BB6DB"
    arc-track: "#1E3040"
  folder:
    cerulean: "#3B82A6"
    sage: "#4D8B74"
    slate: "#60758A"
    ochre: "#B07D3B"
    terracotta: "#B85F54"
    wisteria: "#766B9E"
    pine: "#3A7668"
    steel-teal: "#3D7F8C"
```

## Typography

Typography strictly limits the system to **two bundled Google Fonts families** plus a system CJK fallback chain, avoiding a third monospace family by enforcing `tabular-nums` (`"tnum" 1`) across all countdowns, dates, counts, and timelines.

- **Display & Timer Numerals (`Plus Jakarta Sans`)**: Geometric warmth with crisp apertures, used for the brand wordmark, view titles (`22px`), focus stage countdown (`64px`), and full-screen lock countdown (`88px`).
- **Workspace UI & Dense Data (`Inter`)**: High x-height clarity for task lists, schedules, settings, and Gantt timelines.
- **CJK Fallback Chain**: `Plus Jakarta Sans` / `Inter` fall back smoothly to `HarmonyOS Sans SC`, `MiSans`, and finally `Microsoft YaHei UI` on Windows machines without those fonts installed.
- **Scale Discipline**: Below the display/wordmark tier, the workspace uses the permitted 4-tier high-density cockpit scale (`16px` section heading, `14px` primary body with weight contrast, `13px` secondary metadata/controls, and `12px` compact data strictly for Gantt labels, rail counters, and dense timestamps). No `< 13px` text appears as primary reading copy above the fold.

```yaml
typography:
  timer-lock:
    fontFamily: Plus Jakarta Sans
    fontSize: 88px
    fontWeight: 600
    lineHeight: 1.0
    letterSpacing: -0.04em
    fontFeature: '"tnum" 1'
  timer-stage:
    fontFamily: Plus Jakarta Sans
    fontSize: 64px
    fontWeight: 600
    lineHeight: 1.0
    letterSpacing: -0.04em
    fontFeature: '"tnum" 1'
  page-title:
    fontFamily: Plus Jakarta Sans
    fontSize: 22px
    fontWeight: 600
    lineHeight: 1.25
    letterSpacing: -0.02em
  brand-wordmark:
    fontFamily: Plus Jakarta Sans
    fontSize: 14px
    fontWeight: 700
    lineHeight: 1.2
    letterSpacing: -0.02em
  section-heading:
    fontFamily: Inter
    fontSize: 16px
    fontWeight: 600
    lineHeight: 1.35
    letterSpacing: -0.01em
  body:
    fontFamily: Inter
    fontSize: 14px
    fontWeight: 400
    lineHeight: 1.45
  body-strong:
    fontFamily: Inter
    fontSize: 14px
    fontWeight: 500
    lineHeight: 1.45
  body-sm:
    fontFamily: Inter
    fontSize: 13px
    fontWeight: 400
    lineHeight: 1.4
    fontFeature: '"tnum" 1'
  compact-data:
    fontFamily: Inter
    fontSize: 12px
    fontWeight: 500
    lineHeight: 1.3
    fontFeature: '"tnum" 1'
```

## Layout

The application shell maximizes vertical and horizontal working area on standard desktop displays (`1100x800` DIP default) using a compact chrome budget and a `4px`/`8px` spacing rhythm:

- **Minimal Chrome Frame**: A `36px` borderless title bar holds only the brand mark, wordmark, and native Windows caption buttons. All legacy title bar status capsules and timer pills are removed.
- **Fixed `60px` Icon Navigation Rail**: Anchored on the left with top-aligned workspace views (Tasks, Schedule, Focus, Deadline) and bottom-anchored Settings. Each rail button supports keyboard focus, hover/focus tooltips, and quiet `6px` dot or `compact-data` badge cues for urgent deadlines or an active timer.
- **Content-First Panes**: Tasks view uses a collapsible `220px` folder sub-rail beside the primary task workspace. Settings constrains line length to `<= 760px` (`~65ch` comfortable reading width). Detail editing opens in a `360px` right-anchored slide-over drawer without leaving the active tab.

```yaml
spacing:
  unit: 4px
  xs: 4px
  sm: 8px
  md: 12px
  lg: 16px
  xl: 24px
  xxl: 32px
  titlebar-height: 36px
  rail-width: 60px
  subnav-width: 220px
  drawer-width: 360px
  row-height: 40px
  row-height-compact: 32px
```

## Elevation & Depth

Hierarchy relies on **tonal surface stepping and `1px` hairlines** rather than drop-shadow stacking or card-within-card framing:

- **Level 0 (Window Frame)**: Win11 Mica backdrop tinted by `window-backdrop` behind the `36px` title bar and `60px` navigation rail.
- **Level 1 (Secondary Rail & Sub-Panes)**: Solid `surface-subtle` used for the collapsible folder list, weekly backlog rail, and weekend timeline bands.
- **Level 2 (Primary Workspace Canvas)**: High-contrast solid `surface` hosting task rows, weekly agenda, focus stage, and Gantt rows, bounded by a `1px` `outline-subtle` seam.
- **Level 3 (Elevated Overlays & Auxiliary Windows)**: `surface-elevated` with a crisp `1px` `outline-subtle` border and soft ambient shadow for `TaskDetailDrawer`, trigger-anchored flyouts/popovers, `ToastHost`, `MiniTimerWindow`, `BreakEndPromptWindow`, and `TrayMenuWindow`.

## Shapes

Corners follow an **organic precision curve** that softens desktop geometry without introducing bloated pill clutter:

- **Micro (`4px`)**: Gantt timeline bars, segment progress cells, and small focus indicators.
- **Control (`6px` / `8px`)**: Segmented thumbs (`6px`), standard buttons, inputs, rail buttons, and interactive row highlights (`8px`).
- **Pane (`10px`)**: Main workspace canvas and inset container edges.
- **Elevated Surface (`14px`)**: Slide-over drawer, popovers, and standalone floating utility windows (`MiniTimerWindow`, `BreakEndPromptWindow`, `TrayMenuWindow`).
- **Full (`9999px`)**: Circular task checkboxes, focus timer progress rings, `6px` folder dots, and status indicator dots.

```yaml
rounded:
  none: 0px
  xs: 4px
  sm: 6px
  md: 8px
  lg: 10px
  xl: 14px
  full: 9999px
```

## Motion & Micro-interaction

Motion adopts an **organic micro-spring** physical feel while keeping high-frequency workflows crisp and compositor-bound:

- **What moves**: Rail active indicator sliding (`rail-indicator`), circular checkbox spring pop (`check-confirm`), segmented thumb glide, trigger-origin popover expansion (`popover-reveal`), global detail drawer slide (`drawer-enter`/`drawer-exit`), bottom toast entrance/exit, and invalid PIN horizontal shake (`pin-error-shake`).
- **What stays still**: Idle elements never bob, pulse, or loop continuously. High-frequency `1Hz` timer ticks update numeric text and ring progress in place without restarting entrance animations.
- **Timing & curves**: Interactive press and hover states resolve in `140ms-160ms`; damped micro-spring settles run `220ms-280ms` via `linear(...)` (CSS) and `SpringScalarNaturalMotionAnimation` / `SpringVector3NaturalMotionAnimation` (WinUI 3 Composition).
- **Reduced motion compliance**: Both Windows `UISettings.AnimationsEnabled` and the in-app animation toggle gate all translations, scales, and spring overshoots. When disabled, elements snap cleanly to their final state or use a brief `120ms` opacity crossfade so nothing remains stuck at `opacity: 0`.

```yaml
motion:
  control-press:
    duration: 140ms
    delay: 0ms
    timingFunction: cubic-bezier(0.22, 1, 0.36, 1)
  state-change:
    duration: 160ms
    delay: 0ms
    timingFunction: cubic-bezier(0.22, 1, 0.36, 1)
  rail-indicator:
    duration: 240ms
    delay: 0ms
    timingFunction: linear(0, 0.32 14%, 0.89 34%, 1.06 52%, 1.01 74%, 1)
  check-confirm:
    duration: 260ms
    delay: 0ms
    timingFunction: linear(0, 0.45 15%, 1.12 38%, 0.97 62%, 1.01 82%, 1)
  popover-reveal:
    duration: 200ms
    delay: 0ms
    timingFunction: linear(0, 0.42 16%, 1.05 42%, 0.99 70%, 1)
  drawer-enter:
    duration: 240ms
    delay: 0ms
    timingFunction: cubic-bezier(0.16, 1, 0.3, 1)
  drawer-exit:
    duration: 180ms
    delay: 0ms
    timingFunction: cubic-bezier(0.4, 0, 1, 1)
  toast-enter:
    duration: 220ms
    delay: 0ms
    timingFunction: linear(0, 0.4 18%, 1.04 48%, 1)
  toast-exit:
    duration: 160ms
    delay: 0ms
    timingFunction: cubic-bezier(0.4, 0, 1, 1)
  view-switch:
    duration: 200ms
    delay: 0ms
    timingFunction: cubic-bezier(0.22, 1, 0.36, 1)
  pin-error-shake:
    duration: 320ms
    delay: 0ms
    timingFunction: cubic-bezier(0.36, 0.07, 0.19, 0.97)
```

## Voice & Content Strategy

- **Tone of voice**: Calm, direct, and utilitarian. Never use exclamation marks, motivational filler, or decorative subtitles with middot separators.
- **Capitalization and labels**: Use sentence case for English identifiers and labels; use crisp, natural Chinese phrases for localized UI controls (`项目清单`, `时间安排`, `专注模式`, `Deadline`, `设置`).
- **Canonical terminology**: Consistently use `任务` (task), `列表` (folder/list), `截止` (deadline), `排期` (scheduled date), `专注` (focus session), `分段计划` (custom segmented plan), and `锁定` (screen lock).
- **Button and action labels**: Name the concrete outcome (`开始专注`, `删除任务`, `完成任务`, `同步`, `导出诊断`), never vague prompts like `确定` or `提交` where a clearer verb fits.
- **Empty, loading, and error states**: Empty lists state concisely what belongs there and point directly to the quick-add input or picker. Errors state what failed and the exact recovery action (`PIN 错误，请重试` or `Passkey 验证取消`).
- **Numbers, dates, and units**: Use `24h` time (`HH:mm`), `MM/dd` compact timeline headers, and space-separated units (`25 分`, `2 小时`) formatted with `tabular-nums`. Avoid em-dashes and spaced en-dashes in all generated UI strings.

## Components

Every component is defined to stay flat, scannable, and keyboard-accessible, eliminating decorative capsules and nested card borders. See `@docs/UI_MOTION_FEEDBACK_BLUEPRINT.md` for full interactive states, WinUI 3 XAML style keys, and multi-channel feedback behavior.

- **Primary & Quiet Buttons**: Primary buttons (`button-primary`) reserve Quiet Cerulean strictly for the single primary action per region (`开始专注`, `保存`, `立即同步`). Secondary actions use borderless `button-quiet` with mist-tint hover feedback (`140ms`).
- **Segmented Controls**: Mode and span switches (`番茄钟 | 分段计划`, `专注 | 短休息 | 长休息`, `日 | 周`, `1周 | 2周`) use a shared `surface-subtle` track (`segmented-track`) with an animated `segmented-thumb` indicator instead of separate bordered button clusters.
- **Navigation Rail Items**: `44px x 44px` hit targets inside the `60px` rail (`rail-item`, `rail-item-active`), paired with a left `3px` spring-gliding cerulean bar and keyboard/hover tooltips.
- **Hairline Task Rows**: `40px` height (`32px` compact mode), transparent rest state separated by `1px` `outline-subtle` bottom hairlines, circular checkbox on the left, `6px` folder dot + plain text metadata, and hover/focus-within action buttons (`开始专注`, `标星`).
- **Trigger-Origin Popovers & Global Detail Drawer**: Popovers open adjacent to their trigger; `TaskDetailDrawer` slides over from the right edge at `360px` width (`drawer-panel`) with instant auto-save and silent inline `"已保存"` status.
- **Compact Bottom Toast**: Floating bottom pill-rectangle (`toast-bar`) reserved strictly for undoable deletes, cross-context URI triggers, and timer completion notices.

```yaml
components:
  button-primary:
    backgroundColor: "{colors.light.primary}"
    textColor: "{colors.light.on-primary}"
    typography: "{typography.body-strong}"
    rounded: "{rounded.md}"
    height: 36px
    padding: 0 16px
  button-primary-hover:
    backgroundColor: "{colors.light.primary-hover}"
  button-quiet:
    backgroundColor: transparent
    textColor: "{colors.light.on-surface-secondary}"
    typography: "{typography.body-sm}"
    rounded: "{rounded.md}"
    height: 32px
    padding: 0 12px
  button-quiet-hover:
    backgroundColor: "{colors.light.surface-hover}"
    textColor: "{colors.light.on-surface}"
  segmented-track:
    backgroundColor: "{colors.light.surface-subtle}"
    rounded: "{rounded.md}"
    padding: 3px
    height: 34px
  segmented-thumb:
    backgroundColor: "{colors.light.surface-elevated}"
    textColor: "{colors.light.on-surface}"
    typography: "{typography.body-sm}"
    rounded: "{rounded.sm}"
    height: 28px
  rail-item:
    backgroundColor: transparent
    textColor: "{colors.light.on-surface-secondary}"
    rounded: "{rounded.md}"
    size: 44px
  rail-item-active:
    backgroundColor: "{colors.light.surface-selected}"
    textColor: "{colors.light.primary}"
    rounded: "{rounded.md}"
    size: 44px
  task-row:
    backgroundColor: transparent
    textColor: "{colors.light.on-surface}"
    typography: "{typography.body}"
    rounded: "{rounded.md}"
    height: "{spacing.row-height}"
    padding: 0 12px
  task-row-hover:
    backgroundColor: "{colors.light.surface-hover}"
  input-field:
    backgroundColor: "{colors.light.surface-elevated}"
    textColor: "{colors.light.on-surface}"
    typography: "{typography.body}"
    rounded: "{rounded.md}"
    height: 36px
    padding: 0 12px
  drawer-panel:
    backgroundColor: "{colors.light.surface-elevated}"
    textColor: "{colors.light.on-surface}"
    rounded: "{rounded.xl}"
    width: "{spacing.drawer-width}"
    padding: "{spacing.lg}"
  toast-bar:
    backgroundColor: "{colors.light.surface-elevated}"
    textColor: "{colors.light.on-surface}"
    typography: "{typography.body-sm}"
    rounded: "{rounded.lg}"
    height: 40px
    padding: 0 16px
  focus-ring-timer:
    textColor: "{colors.light.on-surface}"
    typography: "{typography.timer-stage}"
    size: 256px
```

## Do's and Don'ts

- **Do** use tonal surface separation (`window-backdrop` -> `surface-subtle` -> `surface` -> `surface-elevated`) and `1px` `outline-subtle` hairlines instead of stacking bordered cards inside cards.
- **Do** show folder membership with a `6px` dot (`folder.*`) and plain text, and keep all numeric columns, timers, and badges set in `tabular-nums`.
- **Do** reveal hover-only row actions on `:focus-within` / keyboard focus as well as pointer hover, keeping focus indicators at `>= 3:1` contrast.
- **Do** keep `ThemeDictionaries` at the top of `Colors.xaml`, assign WinUI 3 transition objects in code/templates rather than shared `Style` Setters, and re-resolve Composition brushes on `ActualThemeChanged`.
- **Don't** place status pills, eyebrow kickers, decorative numbering (`01 / 04`), or alert capsules inside the `36px` title bar or section headers.
- **Don't** trigger global Toasts for routine auto-saves, sorting, filtering, or theme switches; keep routine feedback inline and silent.
- **Don't** animate layout-triggering properties (`Width`, `Height`, `Margin`) on large lists or reset animations inside the `1Hz` `FocusTimerService.StateChanged` loop.
- **Don't** include em-dashes, spaced en-dashes, or explanatory filler text in UI copy.
