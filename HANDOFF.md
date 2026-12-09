# Handoff：当前任务交接

**状态日期 2026-12-09（第八轮迭代 · GitHub Actions CI 全绿、待办多维排序落地、只读基线取样工具与静置验证完成）。** 在第七轮 247 项本地全绿基础上，按「1 → 2 → 3」顺序逐项跑通并经云端 CI 验证：① **阶段 1（GitHub Actions CI）**：新增 [.github/workflows/ci.yml](.github/workflows/ci.yml) 在 `windows-latest` 自动运行 SQLite 概念模型 + .NET 10 CoreTests（含 XML↔SQLite 往返）+ Windows WPF 构建与验收，并上传 9 张离屏预览图作为 Artifact，首个 Run `48219625198` 一次性全绿通过；② **阶段 2（待办排序模式）**：在 [DisplayPreference.cs](src/Domain/DisplayPreference.cs) 新增 `EntrySortMode`（`ByTime` / `ByImportance` / `ByTitle`）与统一纯函数 `SortEntries`，在 [Main.xaml](src/Main.xaml)、[Planner.cs](src/Presentation/Planner.cs) 与 [DeskList.cs](src/Presentation/DeskList.cs) 打通排序切换、持久化与主窗/浮窗联动，全套验证扩充至 **252 / 252 PASS** 且云端 Run `48261766114` 全绿；③ **阶段 3（只读基线校准准备）**：严守 [AGENTS.md](AGENTS.md) 后台工作红线（不接管键鼠、不向当前账号写入实验数据），落地只读脱敏取样与差分脚本 [research/Measure-JyqData.ps1](research/Measure-JyqData.ps1)，在本机完成 95 秒静置基线 `S0 → S1` 实测（3 份 4 KiB 页对齐 `.jyq` 文件 `0 B` 变化、SHA256 完全一致），并回填至 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)。

## 分支与 CI 状态

- 唯一活跃主干：`main`（与 `origin/main` 同步）。
- GitHub Actions CI：[.github/workflows/ci.yml](.github/workflows/ci.yml) 已在 `main` 连续实跑通过（Run `48219625198`、`48261766114`）。

## 当前交付与验证结果（2026-12-09 本机 + CI 双重实测）

| 工作项 | 实测命令与结果 | 待验证 / 后续 |
| --- | --- | --- |
| Windows WPF 原型与验收 | `powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify`：**141 / 141 PASS**（新增排序模式主窗/浮窗/持久化回归用例与 `BackupController` 幂等导入合并用例；目视验收 9 张离屏预览图）。 | 多显示器拖拽、系统托盘实机交互、`Win+D` 嵌入桌面手感与声音听感待人工体验。 |
| 跨平台核心层测试（.NET 10 SDK） | `dotnet run --project tests/CoreTests/CoreTests.csproj`：**93 / 93 PASS**（锁定 C# 5.0 语法，含 `Entries + Completions + Timeline` 全量 XML↔SQLite 往返与 `SortEntries` 校验）。 | 已接入 GitHub Actions CI 自动执行。 |
| 概念数据模型（Node.js 24/26 + SQLite） | `node research/verify-model.mjs`：**18 / 18 PASS**（覆盖分类、浮窗、投递去重、覆写、团队 `Any`/`All`、延时 `Snooze`、节假日免打扰与时间轴保护）。 | 已接入 GitHub Actions CI 自动执行。 |
| 敬业签 3.4.2.1 只读基线与黑盒清单 | [research/Measure-JyqData.ps1](research/Measure-JyqData.ps1) 已实测完成 `S0 → S1`（95s 静置 `UNCHANGED`，确认 3 份 4 KiB 页对齐非明文文件分域存储）。 | 实验 1–4（改期/离线补发/云游勾选/周期推进）涉及向敬业签写入虚构待办，按 [AGENTS.md](AGENTS.md) 需由用户在测试账号下人工点按并运行脚本对比 `S2`–`S4`。 |

## 如何复现（全套 252 项自动化校验）

```powershell
# 1. SQLite 概念模型（18 项）
node research/verify-model.mjs

# 2. 跨平台核心层 + XML<->SQLite 全量往返（93 项）
dotnet run --project tests/CoreTests/CoreTests.csproj

# 3. Windows 原生 WPF 构建 + 全量 UI/领域验收 + 9 张离屏快照（141 项）
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify

# 4. 敬业签只读脱敏元数据取样与差分
powershell -ExecutionPolicy Bypass -File .\research\Measure-JyqData.ps1 -Label S0 -OutFile "$env:TEMP\jyq-S0.json"
```

## 下一步建议

1. **人工完成实验 1–4 回填（约 10 分钟）**：在敬业签测试账号下按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 依次点按操作，并用 `Measure-JyqData.ps1` 采集 `S2`/`S3`/`S4` 差分表贴回清单，即可闭环原版行为校准。
2. **可选原型演进方向**：
   - **内置 SQLite 存储后端（`SqliteAgendaStore : IAgendaStore`）**：与当前 XML 后端平行可切换；
   - **桌面浮窗快速右键菜单 / 分类过滤**：让「云游」桌面清单也能按指定分类过滤（对齐竞品单分类云游能力）。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
