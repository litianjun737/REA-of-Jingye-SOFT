# Handoff：当前任务交接

**状态日期 2026-12-08（第六轮迭代 · 桌面驻留/日历挂件与 Apple HIG UI 升级完成）。** 第四阶段（统一时间轴）已推送至 `origin/main`（`6fc6ecf`）；本轮完成两大升级：① **核心桌面能力补齐**：新增主面板嵌入桌面底层控制器（[src/Presentation/DesktopEmbed.cs](src/Presentation/DesktopEmbed.cs)，`HWND_BOTTOM` + `WS_EX_TOOLWINDOW` 免疫 `Win+D` 最小化，支持左下角一键开关与托盘切换）、系统托盘后台常驻宿主（[src/Presentation/TrayHost.cs](src/Presentation/TrayHost.cs)，零外部依赖程序化图标 + 右键快捷菜单 + 关闭最小化到托盘）、透明月历挂件（[src/MonthCalendar.xaml](src/MonthCalendar.xaml) / [src/Presentation/MonthCalendarWidget.cs](src/Presentation/MonthCalendarWidget.cs)，6×7 公历/农历/节假日/日程投影 + 点击联动主窗）与半透明桌面周挂件（[src/WeekBar.xaml](src/WeekBar.xaml) / [src/Presentation/WeekBarWidget.cs](src/Presentation/WeekBarWidget.cs)）；② **Apple macOS HIG 全局 UI 视觉重构**：参照 Apple Human Interface Guidelines 及开源 macOS Reminders/Calendar 桌面设计体系，全面统一字体栈（`Segoe UI Variable Text / Microsoft YaHei UI` + `Cascadia Mono`）、浅色通透侧边栏（`#F2F4F7` + System Blue `#007AFF` 选中胶囊）、纯净画布卡片（`#F8F9FB` / `#FFFFFF` + `12px` 同心圆角）及深色磨砂桌面挂件基色（`#1C1E24` + `14px` 圆角）；③ 全量验收跃升至 **130 / 130 PASS** 并完成 9 张离屏预览图目视精修。

## 分支决策记录（为什么这样融合）

- **旧 `main`（`e192e95`）的优点与局限**：`Domain / Storage / Capture / Presentation` 分层和独立 `EditorDialog` / `Toast` / `Labels` / `Palette` 非常清晰；但采用无模板平表 7 天预展开模型，存在每日重复 400 期静默断更、`Skipped`/`Completed` 状态机冲突、不支持锚点改期与农历/分类/团队指派等结构性瓶颈。
- **原 `feat/core-audit-and-recurrence`（`9acd905`）的优点与局限**：领域模型与敬业签实测录屏高度一致（活跃条目 + 独立完成历史时间轴、单次覆写、农历、分类搜索、团队指派、v1–v4 XML 兼容与 SQLite 桥接）；但代码平铺在 `src/`，存在 528 行高耦合 `Planner.cs`、窗口互调、缺少跳过本期、非周期团队勾选成员态不同步、编辑保存非原子两次写盘等问题，且未在 Windows 原生 WPF 上跑通。
- **融合结果**：统一到 `main` 单主干，保留完整领域能力与严格分层边界，并补齐跳过本期（`SkipOccurrence`）、单次原子 `SaveWithAssignment`、非周期团队状态同步、跨日轮询异常隔离与全量回归测试。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 / 后续 |
| --- | --- | --- |
| 竞品界面录屏分析 | 基于完整 388.8s 脱敏录屏二次校验更新 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)（12 模块、六大低耦合边界：补齐 M12 隐私保护/审计开关、策略域三分与共享 `HolidayCalendar`）。 | 改期提醒次数、离线补发与浮窗写回仍待受控黑盒实测（清单见 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)）。 |
| 架构规范 | 更新 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 同步 `DesktopEmbed`、`TrayHost`、`MonthCalendarWidget`、`WeekBarWidget` 与 Apple HIG 视觉体系。 | 随实测校准或新模块扩展同步更新。 |
| 本地 WPF 原型（`src/`） | Windows `csc.exe` 零依赖构建通过；[tests/Verify.cs](tests/Verify.cs) **135 / 135 项 PASS**（涵盖原有 121 项全量回归 + 14 项新增：主面板嵌入桌面切换与互斥/任务栏隐藏、`WindowSnapGuard` 防 Aero Snap 最大化与平滑拖动、桌面清单吸顶自动收起/鼠标移入展开/移离解除、`MonthCalendarWidget` 42 格与 `WeekBarWidget` 7 列周条联动 + 9 张离屏快照目视验收）。 | 本机未安装 `.NET SDK`，`tests/CoreTests` 需在含 SDK 环境或 CI 复跑；嵌入桌面多显示器、`Win+D` 实机手感与系统托盘交互建议实机体验。 |
| 概念模型与迁移桥接 | 本机 Node.js `v24.14.0` 实测 `research/verify-model.mjs` **14 / 14 PASS**；修复 `tools/migrate-xml-sqlite.mjs` Windows CLI 入口并实测含 `Important`/`ColorTag` 的 XML↔SQLite 往返通过。 | 后续引入 `ReminderPolicy`/`Snooze` 时同步扩展概念模型用例。 |
| 交付与分支治理 | 本机大体积 `录屏.mp4` 及 `*.mp4` 写入 `.git/info/exclude` 避免误传公开仓库；本机 SSH 认证与 `origin/main` 已打通。 | 视需要提交并推送本轮改动至 `origin/main`。 |

## 如何复现

在 Windows 仓库根目录运行（零外部 SDK 依赖，直接调用系统 .NET Framework / WPF）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

预期输出 `TOTAL PASSED: 135`，并在 `dist/` 生成 `Shixu.exe` 及 `preview.png`、`desktop-preview.png`、`editor-preview.png`、`toast-preview.png`、`settings-preview.png`、`display-settings-preview.png`、`timeline-preview.png`、`month-preview.png`、`week-preview.png` 九张离屏预览图。

（本机 Node.js 22+ 环境下可同步运行 `node research/verify-model.mjs` 与 `node tools/migrate-xml-sqlite.mjs roundtrip <in.xml> <out.xml>`；在含 .NET SDK 环境下可运行 `dotnet run --project tests/CoreTests/CoreTests.csproj`。）

## 下一步建议

1. **受控黑盒实测校准**：
   - 按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 改期、离线补发与浮窗写回的受控黑盒实测记录。
2. **可选进阶形态（按实机体验反馈决定优先级）**：
   - **透明月历 / 桌面周历挂件**（复用已有 `HolidayCalendar` 与按提醒日期投影）；
   - **系统托盘常驻与主面板嵌入桌面 / 吸顶自动隐藏**。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
