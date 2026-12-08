# Handoff：当前任务交接

**状态日期 2026-12-08（第二轮迭代）。** 本轮完成四项核心工作：① 补跑本机 Node.js `v24.14.0` 概念模型验收（`research/verify-model.mjs` **14 / 14 PASS**）并修复 `tools/migrate-xml-sqlite.mjs` Windows CLI 入口判定与 `Important`/`ColorTag` 往返支持；② 对用户提供的敬业签 Windows `v3.4.2.1` 完整原始录屏（`388.8 秒`、脱敏提取）做二次逐屏校验，补齐 **7 项遗漏功能细节（新增 M12 隐私保护与审计开关、内联双页签提醒/色标/重要度微面板、提醒中心 4 维筛选与直接回写、启动补发/60s 自动关闭/节假日免打扰、桌面嵌入/吸顶隐藏、双层快捷键及四视图实时联动）**，并在 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md) 与 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 校正六大低耦合边界（偏好域三分 + 共享 `HolidayCalendar` + `Entry` 重要度与色标）；③ 落地第一阶段核心交互演进：**纯函数本地中文自然语言时间解析器**（[src/Capture/NaturalTimeParser.cs](src/Capture/NaturalTimeParser.cs)）、**主窗口与桌面浮窗内联待办快录 + 可取消识别时间胶囊 + 快捷日期/时间/7色标/重要度微面板**，以及编辑窗/导出/SQLite 迁移同步；④ 通过 `.\build.ps1 -Verify` **79 / 79 项 PASS** 与 3 张离屏预览图目视验收。

## 分支决策记录（为什么这样融合）

- **旧 `main`（`e192e95`）的优点与局限**：`Domain / Storage / Capture / Presentation` 分层和独立 `EditorDialog` / `Toast` / `Labels` / `Palette` 非常清晰；但采用无模板平表 7 天预展开模型，存在每日重复 400 期静默断更、`Skipped`/`Completed` 状态机冲突、不支持锚点改期与农历/分类/团队指派等结构性瓶颈。
- **原 `feat/core-audit-and-recurrence`（`9acd905`）的优点与局限**：领域模型与敬业签实测录屏高度一致（活跃条目 + 独立完成历史时间轴、单次覆写、农历、分类搜索、团队指派、v1–v4 XML 兼容与 SQLite 桥接）；但代码平铺在 `src/`，存在 528 行高耦合 `Planner.cs`、窗口互调、缺少跳过本期、非周期团队勾选成员态不同步、编辑保存非原子两次写盘等问题，且未在 Windows 原生 WPF 上跑通。
- **融合结果**：统一到 `main` 单主干，保留完整领域能力与严格分层边界，并补齐跳过本期（`SkipOccurrence`）、单次原子 `SaveWithAssignment`、非周期团队状态同步、跨日轮询异常隔离与全量回归测试。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 / 后续 |
| --- | --- | --- |
| 竞品界面录屏分析 | 基于完整 388.8s 脱敏录屏二次校验更新 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)（12 模块、六大低耦合边界：补齐 M12 隐私保护/审计开关、策略域三分与共享 `HolidayCalendar`）。 | 改期提醒次数、离线补发与浮窗写回仍待受控黑盒实测（清单见 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)）。 |
| 架构规范 | 更新 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 同步 `Entry.Important`/`ColorTag`、`NaturalTimeParser`、策略域三分与核心快照保护不变量。 | 随下一阶段延时提醒（Snooze）/策略域落地同步更新。 |
| 本地 WPF 原型（`src/`） | Windows `csc.exe` 零依赖构建通过；[tests/Verify.cs](tests/Verify.cs) **79 / 79 项 PASS**（涵盖原有 62 项全量回归 + 17 项新增：中文自然语言时间解析、`Important`/`ColorTag` 持久化与导出、主窗内联快录/取消胶囊/微面板预设、浮窗内联快录同步与 3 张离屏快照目视验收）。 | 本机未安装 `.NET SDK`，`tests/CoreTests` 需在含 SDK 环境或 CI 复跑；声音听感、多显示器与混合 DPI 待实机人工体验。 |
| 概念模型与迁移桥接 | 本机 Node.js `v24.14.0` 实测 `research/verify-model.mjs` **14 / 14 PASS**；修复 `tools/migrate-xml-sqlite.mjs` Windows CLI 入口并实测含 `Important`/`ColorTag` 的 XML↔SQLite 往返通过。 | 后续引入 `ReminderPolicy`/`Snooze` 时同步扩展概念模型用例。 |
| 交付与分支治理 | 本机大体积 `录屏.mp4` 及 `*.mp4` 写入 `.git/info/exclude` 避免误传公开仓库；本机 SSH 认证与 `origin/main` 已打通。 | 视需要提交并推送本轮改动至 `origin/main`。 |

## 如何复现

在 Windows 仓库根目录运行（零外部 SDK 依赖，直接调用系统 .NET Framework / WPF）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

预期输出 `TOTAL PASSED: 79`，并在 `dist/` 生成 `Shixu.exe` 及 `preview.png`、`desktop-preview.png`、`editor-preview.png` 三张离屏预览图。

（本机 Node.js 22+ 环境下可同步运行 `node research/verify-model.mjs` 与 `node tools/migrate-xml-sqlite.mjs roundtrip <in.xml> <out.xml>`；在含 .NET SDK 环境下可运行 `dotnet run --project tests/CoreTests/CoreTests.csproj`。）

## 下一步建议

1. **提醒延时（Snooze）与 `ReminderPolicy` 投递策略（第二阶段首选）**：
   - 将 `Toast` 升级为带动作按钮（`延时 5 分 / 15 分 / 1 小时`、`直接完成`）的提醒卡片；
   - 基于本次校验补齐的 `Entry.Important`，实现重要事项间隔追提醒与普通提醒自动关闭策略，并预留「启动补发 / 节假日免打扰」开关。
2. **显示偏好与桌面驻留解耦（`DisplayPreference`）**：
   - 独立存储完成态显示效果（划线 / 隐藏 / 置底）、桌面浮窗透明度与位置持久化、主面板嵌入桌面 / 吸顶隐藏及全局热键（快速呼出、快速新建）。
3. **统一审计时间轴与受控黑盒校准**：
   - 在保护周期撤回 `CompletionRecord` 的前提下演进本地事件时间轴；按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 改期、离线补发与浮窗写回实测。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
