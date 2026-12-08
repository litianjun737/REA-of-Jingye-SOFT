# Handoff：当前任务交接

**状态日期 2026-12-08。** 本轮完成三项核心工作：① 对用户提供的敬业签 Windows v3.4.2.1 实机界面录屏（脱敏）完成逐屏分析，补全 11 个功能块并重新梳理五大低耦合数据边界（见 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)）；② 完成 `main` 与 `feat/core-audit-and-recurrence`（PR #2）两分支的深度架构评审与统一融合——采纳 PR #2 更贴合实测数据关系的领域模型（模板推进周期 + 公历/农历 + `BaseAt` 单次覆写 + 独立 `CompletionRecord` + 分类/搜索/删除 + 团队指派 + 导出合并），并彻底重构为 `main` 的高内聚低耦合分层目录结构，同时修复两分支审核出的全部缺陷；③ 在 Windows 本机通过 `.\build.ps1 -Verify` 实测编译、62 项验收及 3 张离屏预览图验收，并清理已合入的冗余分支 `feat/core-audit-and-recurrence`。

## 分支决策记录（为什么这样融合）

- **旧 `main`（`e192e95`）的优点与局限**：`Domain / Storage / Capture / Presentation` 分层和独立 `EditorDialog` / `Toast` / `Labels` / `Palette` 非常清晰；但采用无模板平表 7 天预展开模型，存在每日重复 400 期静默断更、`Skipped`/`Completed` 状态机冲突、不支持锚点改期与农历/分类/团队指派等结构性瓶颈。
- **原 `feat/core-audit-and-recurrence`（`9acd905`）的优点与局限**：领域模型与敬业签实测录屏高度一致（活跃条目 + 独立完成历史时间轴、单次覆写、农历、分类搜索、团队指派、v1–v4 XML 兼容与 SQLite 桥接）；但代码平铺在 `src/`，存在 528 行高耦合 `Planner.cs`、窗口互调、缺少跳过本期、非周期团队勾选成员态不同步、编辑保存非原子两次写盘等问题，且未在 Windows 原生 WPF 上跑通。
- **融合结果**：统一到 `main` 单主干，保留完整领域能力与严格分层边界，并补齐跳过本期（`SkipOccurrence`）、单次原子 `SaveWithAssignment`、非周期团队状态同步、跨日轮询异常隔离与全量回归测试。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 / 后续 |
| --- | --- | --- |
| 竞品界面录屏分析 | 基于 2026-12-08 脱敏录屏产出 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)，补全 AI 创作、待办 NLP 快录、双形态透明日历、统一审计时间轴、多渠道与 4 类提醒预设、显示偏好解耦及小工具域隔离分析。 | 改期提醒次数、离线补发与浮窗写回仍待受控黑盒实测（清单见 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)）。 |
| 架构规范 | 更新 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 同步新分层目录、状态机与证据矩阵。 | 随下一阶段内联快录/延时提醒同步更新。 |
| 本地 WPF 原型（`src/`） | Windows `csc.exe` 零依赖构建通过；[tests/Verify.cs](tests/Verify.cs) **62 / 62 项 PASS**（涵盖单次改期恢复、v1 与旧平表 XML 兼容升级、无 400 期上限日/周/工作日/月锚点/农历重复、单次覆写、跳过本期、完成历史撤回、团队 `Any`/`All` 聚合与非周期状态同步、原子保存、分类搜索、MD/JSON 导出、跨存储幂等合并、浮窗联动与 3 张离屏快照目视验收）。 | 本机未安装 `.NET SDK` 与 `Node.js`，`tests/CoreTests` 与 `research/verify-model.mjs` 需在含 SDK/Node 环境或 CI 复跑；声音听感、多显示器与混合 DPI 待实机人工体验。 |
| 交付与分支治理 | 统一推送至 `origin/main`；本机大体积 `录屏.mp4` 写入 `.git/info/exclude` 避免误传公开仓库；删除已融合完毕的远端 `feat/core-audit-and-recurrence` 分支。 | `origin/shixu-wpf-source` 为早期已合入的 PR #1 历史分支（视需要可保留或后续清理）。 |

## 如何复现

在 Windows 仓库根目录运行（零外部 SDK 依赖，直接调用系统 .NET Framework / WPF）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

预期输出 `TOTAL PASSED: 62`，并在 `dist/` 生成 `Shixu.exe` 及 `preview.png`、`desktop-preview.png`、`editor-preview.png` 三张离屏预览图。

（在装有 .NET SDK 与 Node.js 22+ 的环境中，可额外运行 `dotnet run --project tests/CoreTests/CoreTests.csproj` 与 `node research/verify-model.mjs`。）

## 下一步建议

1. **受控黑盒校准**：按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐敬业签 3.4.2.1 改期、离线补发、浮窗联动的黑盒实测记录。
2. **高价值交互演进（源自本次录屏分析）**：
   - **内联待办快录 + 本地中文自然语言时间解析**（参考敬业签输入「明天」自动识别提醒胶囊）；
   - **提醒预设与延时（Snooze）**：在 `Toast` 与提醒设置中支持 5/15/60 分钟延时提醒与重要事项间隔重提醒；
   - **统一审计时间轴视图**：将 `CompletionRecord` 扩展为轻量的本地事件时间轴（按日期/分类/操作筛选）；
   - **桌面透明度与显示偏好解耦**：支持全局快捷键（如呼出/隐藏、快速新建）及「完成显示效果（划线/隐藏）」独立配置。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
