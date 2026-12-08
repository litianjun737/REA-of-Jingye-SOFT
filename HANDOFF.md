# Handoff：当前任务交接

**状态日期 2026-12-08（第五轮迭代 · 四大核心阶段全部完成）。** 紧接前三阶段（`d7de557` 内联快录与中文时间解析、`c7f63c1` 延时卡片与投递策略、`6d38f46` 显示偏好与双层快捷键，均已推送 `origin/main`），本轮完成第四阶段「统一本地事件时间轴与审计保护」：① 新增独立审计事件模型 [src/Domain/TimelineEvent.cs](src/Domain/TimelineEvent.cs)（`Create/Complete/Edit/Delete/Skip/Snooze`），与支撑周期撤回的 `CompletionRecord` 严格分离；② 在 `Agenda` 中实现所有业务操作单次原子追加时间轴、`QueryTimeline` 4 维筛选（操作/分类/关键词/日期段）、默认关闭的 `RecordEditsInTimeline` 隐私修改开关以及 `ClearTimeline` 安全清理（严格保护活跃条目与周期完成快照不被破坏），并同步至 `AgendaBook` XML 与 Markdown/JSON 导出及幂等合并；③ 在主窗口落地「事件时间轴」视图（`F7` 快捷键）、顶部 4 维筛选栏、按年月分组与彩色操作徽章时间轴卡片；④ 全量回归测试跃升至 **121 / 121 PASS** 并通过 7 张离屏预览图目视验收。

## 分支决策记录（为什么这样融合）

- **旧 `main`（`e192e95`）的优点与局限**：`Domain / Storage / Capture / Presentation` 分层和独立 `EditorDialog` / `Toast` / `Labels` / `Palette` 非常清晰；但采用无模板平表 7 天预展开模型，存在每日重复 400 期静默断更、`Skipped`/`Completed` 状态机冲突、不支持锚点改期与农历/分类/团队指派等结构性瓶颈。
- **原 `feat/core-audit-and-recurrence`（`9acd905`）的优点与局限**：领域模型与敬业签实测录屏高度一致（活跃条目 + 独立完成历史时间轴、单次覆写、农历、分类搜索、团队指派、v1–v4 XML 兼容与 SQLite 桥接）；但代码平铺在 `src/`，存在 528 行高耦合 `Planner.cs`、窗口互调、缺少跳过本期、非周期团队勾选成员态不同步、编辑保存非原子两次写盘等问题，且未在 Windows 原生 WPF 上跑通。
- **融合结果**：统一到 `main` 单主干，保留完整领域能力与严格分层边界，并补齐跳过本期（`SkipOccurrence`）、单次原子 `SaveWithAssignment`、非周期团队状态同步、跨日轮询异常隔离与全量回归测试。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 / 后续 |
| --- | --- | --- |
| 竞品界面录屏分析 | 基于完整 388.8s 脱敏录屏二次校验更新 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)（12 模块、六大低耦合边界：补齐 M12 隐私保护/审计开关、策略域三分与共享 `HolidayCalendar`）。 | 改期提醒次数、离线补发与浮窗写回仍待受控黑盒实测（清单见 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)）。 |
| 架构规范 | 更新 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 同步 `TimelineEvent`、4 维审计查询与周期快照保护不变量。 | 随实测校准或新模块扩展同步更新。 |
| 本地 WPF 原型（`src/`） | Windows `csc.exe` 零依赖构建通过；[tests/Verify.cs](tests/Verify.cs) **121 / 121 项 PASS**（涵盖原有 111 项全量回归 + 10 项新增：6 类时间轴事件原子写入、修改审计开关默认关闭与持久化、4 维筛选与导出、清理时间轴不破坏 `CompletionRecord` 与 `UndoCompletion`、WPF 时间轴视图渲染验收 + 7 张离屏快照目视验收）。 | 本机未安装 `.NET SDK`，`tests/CoreTests` 需在含 SDK 环境或 CI 复跑；声音听感、全局热键实机体验与混合 DPI 待人工验证。 |
| 概念模型与迁移桥接 | 本机 Node.js `v24.14.0` 实测 `research/verify-model.mjs` **14 / 14 PASS**；修复 `tools/migrate-xml-sqlite.mjs` Windows CLI 入口并实测含 `Important`/`ColorTag` 的 XML↔SQLite 往返通过。 | 后续引入 `ReminderPolicy`/`Snooze` 时同步扩展概念模型用例。 |
| 交付与分支治理 | 本机大体积 `录屏.mp4` 及 `*.mp4` 写入 `.git/info/exclude` 避免误传公开仓库；本机 SSH 认证与 `origin/main` 已打通。 | 视需要提交并推送本轮改动至 `origin/main`。 |

## 如何复现

在 Windows 仓库根目录运行（零外部 SDK 依赖，直接调用系统 .NET Framework / WPF）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

预期输出 `TOTAL PASSED: 121`，并在 `dist/` 生成 `Shixu.exe` 及 `preview.png`、`desktop-preview.png`、`editor-preview.png`、`toast-preview.png`、`settings-preview.png`、`display-settings-preview.png`、`timeline-preview.png` 七张离屏预览图。

（本机 Node.js 22+ 环境下可同步运行 `node research/verify-model.mjs` 与 `node tools/migrate-xml-sqlite.mjs roundtrip <in.xml> <out.xml>`；在含 .NET SDK 环境下可运行 `dotnet run --project tests/CoreTests/CoreTests.csproj`。）

## 下一步建议

1. **受控黑盒实测校准**：
   - 按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 改期、离线补发与浮窗写回的受控黑盒实测记录。
2. **可选进阶形态（按实机体验反馈决定优先级）**：
   - **透明月历 / 桌面周历挂件**（复用已有 `HolidayCalendar` 与按提醒日期投影）；
   - **系统托盘常驻与主面板嵌入桌面 / 吸顶自动隐藏**。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
