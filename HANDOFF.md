# Handoff：当前任务交接

**状态日期 2026-12-08（第三轮迭代 · 第二阶段完成）。** 在第一阶段（内联快录 + 中文时间解析 + `Important`/`ColorTag`，已提交 `d7de557`）基础上，本轮完成第二阶段核心提醒引擎升级：① 落地共享只读历法服务 [src/Domain/HolidayCalendar.cs](src/Domain/HolidayCalendar.cs) 与独立投递策略域 [src/Domain/ReminderPolicy.cs](src/Domain/ReminderPolicy.cs) / [src/Storage/XmlPolicyStore.cs](src/Storage/XmlPolicyStore.cs)（持久化至同目录 `reminder-policy.xml`，不污染业务日程簿）；② 在 `Agenda` 实现 `Snooze` 延时（单次重装 + 周期任务保护原 `BaseAt` 锚点不漂移）与策略化 `DeliverDue`（启动离线补发开关、节假日免打扰、重要事项按间隔循环追提醒，严格保持 At-least-once）；③ 升级 [src/Presentation/Toast.cs](src/Presentation/Toast.cs) 为可交互提醒卡片（动态延时预设按钮 + 直接完成 + 重要事项常驻 / 普通提醒自动关闭），并新增「提醒设置」弹窗（[src/ReminderSettings.xaml](src/ReminderSettings.xaml) / [src/Presentation/ReminderSettingsDialog.cs](src/Presentation/ReminderSettingsDialog.cs)）；④ 全量回归测试跃升至 **100 / 100 PASS** 并通过 5 张离屏预览图目视验收。

## 分支决策记录（为什么这样融合）

- **旧 `main`（`e192e95`）的优点与局限**：`Domain / Storage / Capture / Presentation` 分层和独立 `EditorDialog` / `Toast` / `Labels` / `Palette` 非常清晰；但采用无模板平表 7 天预展开模型，存在每日重复 400 期静默断更、`Skipped`/`Completed` 状态机冲突、不支持锚点改期与农历/分类/团队指派等结构性瓶颈。
- **原 `feat/core-audit-and-recurrence`（`9acd905`）的优点与局限**：领域模型与敬业签实测录屏高度一致（活跃条目 + 独立完成历史时间轴、单次覆写、农历、分类搜索、团队指派、v1–v4 XML 兼容与 SQLite 桥接）；但代码平铺在 `src/`，存在 528 行高耦合 `Planner.cs`、窗口互调、缺少跳过本期、非周期团队勾选成员态不同步、编辑保存非原子两次写盘等问题，且未在 Windows 原生 WPF 上跑通。
- **融合结果**：统一到 `main` 单主干，保留完整领域能力与严格分层边界，并补齐跳过本期（`SkipOccurrence`）、单次原子 `SaveWithAssignment`、非周期团队状态同步、跨日轮询异常隔离与全量回归测试。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 / 后续 |
| --- | --- | --- |
| 竞品界面录屏分析 | 基于完整 388.8s 脱敏录屏二次校验更新 [docs/COMPETITOR_ANALYSIS_3.4.2.1.md](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)（12 模块、六大低耦合边界：补齐 M12 隐私保护/审计开关、策略域三分与共享 `HolidayCalendar`）。 | 改期提醒次数、离线补发与浮窗写回仍待受控黑盒实测（清单见 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)）。 |
| 架构规范 | 更新 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) 同步 `HolidayCalendar`、`ReminderPolicy`、`XmlPolicyStore`、`Snooze` 与可交互 `Toast`。 | 随第三阶段显示偏好/全局热键与统一时间轴演进同步更新。 |
| 本地 WPF 原型（`src/`） | Windows `csc.exe` 零依赖构建通过；[tests/Verify.cs](tests/Verify.cs) **100 / 100 项 PASS**（涵盖原有 79 项全量回归 + 21 项新增：单次/周期 `Snooze` 锚点保护、重要事项间隔追提醒、启动离线补发开关、节假日免打扰、`XmlPolicyStore` 独立读写、可交互 `Toast` 卡片与 `ReminderSettings` 弹窗验收 + 5 张离屏快照目视验收）。 | 本机未安装 `.NET SDK`，`tests/CoreTests` 需在含 SDK 环境或 CI 复跑；声音听感、多显示器与混合 DPI 待实机人工体验。 |
| 概念模型与迁移桥接 | 本机 Node.js `v24.14.0` 实测 `research/verify-model.mjs` **14 / 14 PASS**；修复 `tools/migrate-xml-sqlite.mjs` Windows CLI 入口并实测含 `Important`/`ColorTag` 的 XML↔SQLite 往返通过。 | 后续引入 `ReminderPolicy`/`Snooze` 时同步扩展概念模型用例。 |
| 交付与分支治理 | 本机大体积 `录屏.mp4` 及 `*.mp4` 写入 `.git/info/exclude` 避免误传公开仓库；本机 SSH 认证与 `origin/main` 已打通。 | 视需要提交并推送本轮改动至 `origin/main`。 |

## 如何复现

在 Windows 仓库根目录运行（零外部 SDK 依赖，直接调用系统 .NET Framework / WPF）：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify
```

预期输出 `TOTAL PASSED: 100`，并在 `dist/` 生成 `Shixu.exe` 及 `preview.png`、`desktop-preview.png`、`editor-preview.png`、`toast-preview.png`、`settings-preview.png` 五张离屏预览图。

（本机 Node.js 22+ 环境下可同步运行 `node research/verify-model.mjs` 与 `node tools/migrate-xml-sqlite.mjs roundtrip <in.xml> <out.xml>`；在含 .NET SDK 环境下可运行 `dotnet run --project tests/CoreTests/CoreTests.csproj`。）

## 下一步建议

1. **显示偏好与桌面驻留解耦（`DisplayPreference`，第三阶段首选）**：
   - 独立存储完成态显示效果（划线 / 隐藏 / 置底）、桌面浮窗透明度与位置持久化、一周起始日、主面板置顶/嵌入桌面与基础全局热键（快速呼出、快速新建）。
2. **统一本地审计时间轴与受控黑盒校准**：
   - 在严格保护周期撤回 `CompletionRecord` 的前提下演进本地事件时间轴（按日期/分类/操作筛选与历史搜索）；
   - 按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 补齐原版 3.4.2.1 改期、离线补发与浮窗写回的受控黑盒实测。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
