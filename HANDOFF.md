# Handoff：当前任务交接

**状态日期 2026-12-03。** 已完成首轮可构建 WPF 源码审核与缺陷修复，抽离无 UI 依赖的核心层，并落地个人周期事项（`RecurrenceRule` / `CompletionRecord` / 跨窗口完成与撤回 / 旧版 XML 兼容）。跨平台核心层在 Linux `.NET 10`（锁定 C# 5.0 语法）下 54 项检查全部通过；Windows WPF 构建与离屏预览待在 Windows 本机运行 `.\build.ps1 -Verify` 复验。

## 当前交付与验证结果

| 工作项 | 已完成 | 待验证 |
| --- | --- | --- |
| 功能拆解 | 37 个功能组已对照官方手册，本轮复核个人 99 个主题、团队 48 个主题。 | 特定账号和版本的实际功能权限。 |
| 概念数据模型 | 独立 SQLite 样例 10 项通过，覆盖分类隔离、浮窗引用、周期历史、成员聚合和投递去重。 | 与原版物理存储的对应。 |
| 核心引擎（跨平台） | 抽离 [Recurrence.cs](src/Recurrence.cs)、[TodoExtractor.cs](src/TodoExtractor.cs)、[Agenda.cs](src/Agenda.cs)，锁定 C# 5.0 语法；新增 [CoreTests](tests/CoreTests/)，**54 项核心检查实测通过**（覆盖单次提醒修复、旧版 `<ArrayOfEntry>` 读取迁移、相对路径写盘、个人周期推进、月末/闰年锚定、过期堆积追平、完成历史与安全撤回）。 | 无（本层已脱离 WPF，跨平台可复现）。 |
| WPF 原型与 UI | 已接入周期编辑（[Editor.xaml](src/Editor.xaml)）、完成历史与撤回（[Planner.cs](src/Planner.cs)）、浮窗周期展示与单次刷新（[DeskList.cs](src/DeskList.cs)），并修复 `CheckDue` 重试后 UI 刷新、午夜排期默认时间与多 Toast 重叠；全部 9 个 `.cs` 通过 Roslyn C# 5.0 语法检查，4 个 `.xaml` 通过格式与 `FindName` 校验。[Verify.cs](tests/Verify.cs) 扩充至 44 项检查。 | **待在 Windows 本机运行 `.\build.ps1 -Verify` 完成 WPF 编译、44 项验收与离屏截图**；声音听感、多显示器、混合 DPI 待实机验证。 |
| 原版 3.4.2.1 研究 | 已完成两次静置只读取样；新增免注入人工黑盒清单 [orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md)。 | 改期、离线补发、浮窗联动与周期推进的原版受控实测。 |
| 仓库治理 | 新增 [.gitignore](.gitignore) 屏蔽编译产物与 `.jyq`/本地数据文件。 | 本地 Windows 工作区的 `research/` 脱敏资料与设计说明待按需同步。 |

## 如何复现

**1. 跨平台纯核心层验证（Linux / macOS / Windows，需 .NET SDK）**

```bash
dotnet run --project tests/CoreTests/CoreTests.csproj
```

**2. Windows 完整 WPF 构建与验收（需 Windows 原生 .NET Framework / WPF）**

```powershell
.\build.ps1 -Verify
```

## 本轮审核修复与周期事项落地要点

- **存储与旧版兼容**：`Agenda` 升级为 `AgendaBook`（分离 `Entries` 与 `Completions`），读取时按根节点自动兼容旧版 `<ArrayOfEntry>`，不改变已有条目 ID 与已提醒标记；修复无目录相对路径写盘异常、补充 `Save` 的 180 字符上限校验与空/损坏 XML 拒绝。
- **个人周期事项**：支持每天、工作日、每周、每月、每年与自定义间隔（1–366），预留 `Calendar` 字段（当前校验仅允许 `Gregorian`）；每月/每年保留 `AnchorDay` 防止 1/31 → 2/28 后永久漂移；跨多期过期完成自动追平至下一未来周期避免弹窗风暴；`UndoCompletion` 在撤回最近一期且未手动改期时原子回滚 `At` 与 `PreviousNotified`，否则仅移除历史不覆盖手动改期。
- **UI 缺陷修复**：`CheckDue` 在弹窗成功但首次落盘失败、后续重试成功后会正确刷新界面并清除失败提示；修复 23:50–23:59 为未排期待办排期落入过去时刻；修复周视图圆点漏过滤未排期条目；消除浮窗勾选时的双重重绘；多个连续 Toast 纵向错开排布。

## 下一步

1. 在 Windows 本机拉取本分支并运行 `.\build.ps1 -Verify`，确认 WPF 编译、44 项验收与 `dist/preview.png`、`dist/desktop-preview.png` 预览通过。
2. 方便时按 [orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 在测试账号下完成 10 分钟人工黑盒实测并回填结果，用于校准周期推进与浮窗交互细节。
3. 待 Windows 验收闭环后，推进下一步架构演进：抽象 `IAgendaStore` 存储接口（规划 SQLite 主存储 + XML 兼容导入）及农历重复/团队指派设计。

阅读顺序见 [项目约定](AGENTS.md) 和 [决策背景](CONTEXT.md)。
