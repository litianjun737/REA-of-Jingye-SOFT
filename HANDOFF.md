# Handoff：当前任务交接

**状态日期 2026-12-03。** 已按审核建议完成架构演进与核心能力落地：抽离 `IAgendaStore` 存储接口（兼容旧版 XML 并在内存中支持确定性故障注入）、实现公历与内置农历周期（`ChineseLunisolarCalendar`）、单次实例改期覆写（`RescheduleOccurrence`）、分类隔离/搜索/删除，并建立跨语言共享规范向量 `tests/spec-vectors.json`、独立 Node.js SQLite 概念模型验证 `research/verify-model.mjs` 及 Markdown/Mermaid 单一事实源文档 `docs/ARCHITECTURE.md`。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 |
| --- | --- | --- |
| 架构与设计文档 | 新增 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)（含证据矩阵 + 5 张 Mermaid 关系/状态/时序/存储/团队规则图）与原版人工黑盒清单 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)。 | 无 |
| 概念数据模型（SQLite） | [research/verify-model.mjs](research/verify-model.mjs) 使用 Node.js 22 内置 `node:sqlite` + [tests/spec-vectors.json](tests/spec-vectors.json)，**14 / 14 项实测通过**（覆盖分类隔离、浮窗引用、投递幂等、单次实例覆写与撤回、删除保留历史、团队 `any`/`all` 成员聚合）。 | 与原版 `.jyq` 物理存储的对应（可选佐证）。 |
| 核心引擎（跨平台 C# 5.0） | 抽离 [AgendaStore.cs](src/AgendaStore.cs)、[Recurrence.cs](src/Recurrence.cs)、[TodoExtractor.cs](src/TodoExtractor.cs)、[Agenda.cs](src/Agenda.cs)；[tests/CoreTests/](tests/CoreTests/) 锁定 C# 5.0 并消费共享 `tests/spec-vectors.json`，**65 / 65 项实测通过**（覆盖公历/农历锚定与闰月跳过、单次实例改期覆写与回滚、v1/v2 XML 无缝迁移、`FaultInjectingStore` 写盘重试、分类/搜索/删除）。 | 无（已脱离 WPF，跨平台可复现）。 |
| WPF 原型与 UI | [Main.xaml](src/Main.xaml)、[Editor.xaml](src/Editor.xaml)、[Planner.cs](src/Planner.cs)、[DeskList.cs](src/DeskList.cs) 已接入分类筛选、搜索框、公历/农历周期选择、「仅修改本次时间」、条目删除与完成历史撤回；全部 **10 / 10 个 `.cs`** 通过 Roslyn `LanguageVersion.CSharp5` 语法校验，**4 / 4 个 `.xaml`** 通过结构与 `FindName` 校验；[tests/Verify.cs](tests/Verify.cs) 扩充至 51 项断言。 | **待在 Windows 本机运行 `.\build.ps1 -Verify` 完成 WPF 编译、51 项验收与离屏预览**；声音听感、多显示器、混合 DPI 待实机验证。 |
| 敬业签原版 3.4.2.1 实测 | 已完成两次静置只读取样；已备好免注入人工清单。 | 改期、离线补发、浮窗联动与周期推进的原版受控实测。 |

## 如何复现

**1. 跨平台核心层验证（Linux / macOS / Windows，需 .NET SDK）**

```bash
dotnet run --project tests/CoreTests/CoreTests.csproj
```

**2. 独立 SQLite 概念模型验证（需 Node.js 22+）**

```bash
node research/verify-model.mjs
```

**3. Windows 完整 WPF 构建与验收（需 Windows 原生 .NET Framework / WPF）**

```powershell
.\build.ps1 -Verify
```

## 本轮核心技术演进要点

- **存储解耦（`IAgendaStore`）**：`Agenda` 通过接口读写 `AgendaBook`（v3），`XmlAgendaStore` 保持零外部依赖、原子替换及 v1 `<ArrayOfEntry>` / v2 `<AgendaBook>` 无缝兼容；`InMemoryAgendaStore` 支持确定性故障注入单测，并为后续 `SqliteAgendaStore` 做好接口隔离。
- **公历 + 农历周期**：基于 .NET 内置 `ChineseLunisolarCalendar`（零第三方包，.NET Framework 4.x 与 .NET 10 通用）实现农历按月/按年重复，正确处理 2025 闰六月逻辑月映射与 30/29 天小月自动回退及恢复，支持列表展示农历日期（如 `农历每月 (正月初一)`）。
- **单次实例改期覆写**：`RescheduleOccurrence(id, newAt)` 将原排期槽位暂存至 `Entry.BaseAt`，完成本期后按 `BaseAt` 推进下期并自动回归原规律；`UndoCompletion` 可原子回滚 `At`、`BaseAt` 与 `PreviousNotified`。
- **分类、搜索与删除**：支持 `Entry.Category`（默认 `"默认"`）、`Agenda.Search(keyword, category)` 及 `Agenda.Delete(id)`（删除条目不破坏历史 `CompletionRecord`）。

## 下一步

1. 在 Windows 本机检出 `feat/core-audit-and-recurrence`（或审阅合并 PR #2），运行 `.\build.ps1 -Verify` 完成 51 项 WPF 端到端验收与预览图检查。
2. 推进存储层进一步演进（评估在 `.NET 8+ WPF` 或 Windows 本地实现 `SqliteAgendaStore` + XML 导入导出迁移工具），以及团队指派视图与快捷全局热键。
3. 方便时按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 黑盒记录用于校准交互细节。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md) 与 [架构规范](docs/ARCHITECTURE.md)。
