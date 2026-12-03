# Handoff：当前任务交接

**状态日期 2026-12-03。** 已完成架构审核修复与三轮连贯演进：抽离 `IAgendaStore`、落地公历与内置农历周期、单次实例改期覆写、分类/搜索/删除、团队指派（`Any`/`All` 成员聚合与周期重置）、Markdown/JSON/XML 导出与幂等合并，以及真实的 `AgendaBook` XML ↔ SQLite 双向无损迁移工具。跨平台核心层 **81 / 81** 实测通过（含 XML→SQLite→XML 真机回环），SQLite 概念模型 **14 / 14** 通过，全部 **12 / 12** `.cs` 文件通过 Roslyn C# 5.0 语法校验。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 |
| --- | --- | --- |
| 架构与设计文档 | [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)（证据矩阵 + 5 张 Mermaid 图）与原版人工黑盒清单 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)。 | 无 |
| 概念数据模型（SQLite） | [research/verify-model.mjs](research/verify-model.mjs)（Node.js 22 `node:sqlite` + [tests/spec-vectors.json](tests/spec-vectors.json)），**14 / 14 实测通过**。 | 与原版 `.jyq` 物理存储的对应（可选佐证）。 |
| 核心引擎（跨平台 C# 5.0） | [AgendaStore.cs](src/AgendaStore.cs)、[Recurrence.cs](src/Recurrence.cs)、[TeamAssignment.cs](src/TeamAssignment.cs)、[TodoExtractor.cs](src/TodoExtractor.cs)、[Agenda.cs](src/Agenda.cs)、[AgendaTransfer.cs](src/AgendaTransfer.cs)；[tests/CoreTests/](tests/CoreTests/) 锁定 C# 5.0 并消费 `tests/spec-vectors.json`，**81 / 81 实测通过**（含公历/农历、单次覆写、团队 `Any`/`All`、导出/合并与 XML→SQLite→XML 回环）。 | 无（已脱离 WPF，跨平台可复现）。 |
| XML ↔ SQLite 桥接工具 | [tools/migrate-xml-sqlite.mjs](tools/migrate-xml-sqlite.mjs) 支持 `xml-to-sqlite`、`sqlite-to-xml`、`roundtrip`，已在 CoreTests 中验证含特殊 XML 字符、农历锚点、覆写槽位、团队成员进度和完成历史的 100% 无损回环。 | 无 |
| WPF 原型与 UI | [Main.xaml](src/Main.xaml)、[Editor.xaml](src/Editor.xaml)、[Planner.cs](src/Planner.cs)、[DeskList.cs](src/DeskList.cs) 已接入分类筛选、搜索、公历/农历周期、「仅修改本次」、删除、团队指派成员胶囊与导出备份；全部 **12 / 12 个 `.cs`** 通过 Roslyn C# 5.0 语法校验，**4 / 4 个 `.xaml`** 通过结构与 `FindName` 校验；[tests/Verify.cs](tests/Verify.cs) 扩充至 54 项断言。 | **待在 Windows 本机运行 `.\build.ps1 -Verify` 完成 WPF 编译、54 项验收与离屏预览**；声音听感、多显示器、混合 DPI 待实机验证。 |
| 敬业签原版 3.4.2.1 实测 | 已完成两次静置只读取样；已备好免注入人工清单。 | 改期、离线补发、浮窗联动与周期推进的原版受控实测。 |

## 如何复现

**1. 跨平台核心层验证（含 XML → SQLite → XML 回环，需 .NET SDK + Node.js 22+）**

```bash
dotnet run --project tests/CoreTests/CoreTests.csproj
```

**2. 独立 SQLite 概念模型验证（需 Node.js 22+）**

```bash
node research/verify-model.mjs
```

**3. 手动执行 XML ↔ SQLite 迁移（需 Node.js 22+）**

```bash
node tools/migrate-xml-sqlite.mjs xml-to-sqlite agenda.xml agenda.db
node tools/migrate-xml-sqlite.mjs sqlite-to-xml agenda.db restored.xml
```

**4. Windows 完整 WPF 构建与验收（需 Windows 原生 .NET Framework / WPF）**

```powershell
.\build.ps1 -Verify
```

## 下一步

1. 在 Windows 本机检出 `feat/core-audit-and-recurrence`（PR #2）并运行 `.\build.ps1 -Verify`，确认 WPF 编译、54 项验收与预览图无误后合并至 `main`。
2. 方便时按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 黑盒记录用于校准交互细节。
3. 合并后下一阶段可推进：Windows 原生全局快捷键与托盘常驻、桌面浮窗右键快捷编辑、以及 `.NET 8+ WPF` 现代外观（Mica / Per-Monitor V2 DPI）与内置 `SqliteAgendaStore`。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md) 与 [架构规范](docs/ARCHITECTURE.md)。
