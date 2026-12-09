# Handoff：当前任务交接

**状态日期 2026-12-09（第七轮迭代 · 全栈运行时落地、Planner 高内聚拆解、备份导入合并与全量三套件 247/247 通过）。** 本轮完成四项关键推进：① **本机全套验证环境落地**：安装用户级 `.NET 10.0.405 SDK` 与 `Node.js v26.14.0 LTS`（含内置 `node:sqlite`）并写入用户 `PATH`，在本机一次性跑通全部 3 套自动化测试，期间定位并修复 3 处实机缺陷（`TodoExtractor` 空值异常、150% DPI 屏幕下 `DeskList` 位置断言、以及 `CoreTests` 合并计数，已于 `a801140` 推送）；② **`Planner.cs` 高内聚低耦合拆解**：将膨胀至 1133 行的 [Planner.cs](src/Presentation/Planner.cs) 拆解为 514 行轻协调器 + 三个独立职责模块：[AgendaRowBuilder.cs](src/Presentation/AgendaRowBuilder.cs)（日程/历史/时间轴行视图工厂）、[QuickCaptureController.cs](src/Presentation/QuickCaptureController.cs)（内联自然语言快录与预设微面板）、[BackupController.cs](src/Presentation/BackupController.cs)（Markdown/JSON/XML 导出与**新增幂等 XML「导入合并」**）；③ **UI 与解析细节打磨**：优化 [Main.xaml](src/Main.xaml) 侧边栏紧凑排版（消除 625px 矮窗下的多余滚动条）并接入「导入合并」按钮；扩展 [NaturalTimeParser.cs](src/Capture/NaturalTimeParser.cs) 支持 `重要：` / `重要:` 前缀；④ **跨语言全量追平**：升级 [tools/migrate-xml-sqlite.mjs](tools/migrate-xml-sqlite.mjs) 支持 `Timeline`（`timeline_events` 表）XML↔SQLite 100% 无损往返，扩展 [research/verify-model.mjs](research/verify-model.mjs)（18 项）与 [tests/CoreTests/Program.cs](tests/CoreTests/Program.cs)（92 项）覆盖 `Snooze`、`ReminderPolicy`、`HolidayCalendar`、`TimelineEvent`、`NaturalTimeParser` 与 `DisplayPreference`。

## 分支决策记录

- 已完成 `main` 与原 `feat/core-audit-and-recurrence`（PR #2）的融合并删除远端 `feat/core-audit-and-recurrence`；当前唯一主干为 `main`。
- `origin/shixu-wpf-source` 为早期已合入的 PR #1 历史分支。

## 当前交付与验证结果（2026-12-09 本机实测）

| 工作项 | 本机实测命令与结果 | 待验证 / 后续 |
| --- | --- | --- |
| Windows WPF 原型与验收 | `powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify`：**137 / 137 PASS**，构建 `dist/Shixu.exe` 并目视验收 9 张离屏预览图（含 625px 矮窗无多余侧栏滚动条）。 | 多显示器拖拽、系统托盘实机交互、`Win+D` 嵌入桌面手感与声音听感待人工体验。 |
| 跨平台核心层测试（.NET 10 SDK） | `dotnet run --project tests/CoreTests/CoreTests.csproj`：**92 / 92 PASS**（锁定 C# 5.0 语法，含 `Entries + Completions + Timeline` 完整 XML↔SQLite 真机往返校验）。 | 无阻塞，可直接接入 GitHub Actions CI。 |
| 概念数据模型（Node.js 26 + SQLite） | `node research/verify-model.mjs`：**18 / 18 PASS**（覆盖分类隔离、浮窗共享 ID、投递去重、单次覆写、团队 `Any`/`All`、延时 `Snooze` 保留 `base_at`、节假日免打扰与时间轴清理保护）。 | 与原版 `.jyq` 物理存储字段映射仍待受控实测。 |
| 竞品分析与架构规范 | [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)（脱敏 12 模块/六大边界）与 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 已同步最新分层模块。 | 改期提醒次数、离线补发与浮窗写回待按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐黑盒记录。 |

## 如何复现（全套 247 项自动化校验）

```powershell
# 1. SQLite 概念模型（18 项）
node research/verify-model.mjs

# 2. 跨平台核心层 + XML<->SQLite 全量往返（92 项）
dotnet run --project tests/CoreTests/CoreTests.csproj

# 3. Windows 原生 WPF 构建 + 全量 UI/领域验收 + 9 张离屏快照（137 项）
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

## 下一步建议

1. **受控黑盒实测校准**：在方便时按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版敬业签 3.4.2.1 改期提醒、离线补发与云游浮窗写回记录。
2. **可选下一阶段演进**：
   - **配置 GitHub Actions CI**：在 `windows-latest` 自动运行上述三套 247 项校验，防止后续回归；
   - **分类排序模式与自由排序**：参考竞品待办支持「按时间 / 按重要度 / 按标题」排序切换；
   - **内置 SQLite 存储实现（`SqliteAgendaStore : IAgendaStore`）**：利用已定型的 `IAgendaStore` 边界与表结构，提供与 XML 平行可切换的原生 SQLite 后端。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
