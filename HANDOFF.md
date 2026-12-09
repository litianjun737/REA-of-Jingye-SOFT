# Handoff：当前任务交接

**状态日期 2026-12-09（第九轮迭代 · 深冷蓝半透明竖条主控台重构、外挂分类书签、按需透明浮层与独立时间轴窗落地）。** 依据用户选定的核心桌面形态重构了 `Shixu.exe` 主界面与云游浮窗：① **主窗口重构为深冷蓝半透明玻璃竖条**（[Main.xaml](src/Main.xaml)、[Planner.cs](src/Presentation/Planner.cs)、[Palette.cs](src/Presentation/Palette.cs)）：无边框透明玻璃主面板 + 左侧外挂式分类书签耳标（未选中紧凑 2 字带红点提示、当前选中向左延展高亮描边、底部 `＋` 新建自定义分类并持久化至 `DisplayPreference.PinnedCategories`）；② **彻底移除主窗与云游浮窗的常驻透明度滑块**：透明度（`0%–65%`）及嵌入桌面/置顶/锁定开关全部收敛进顶栏 `≡` / 底栏 `⋮` 的按需浮层（`StaysOpen="False"`，失焦自动消失）；③ **高密度单行清单与静默快录**（[AgendaRowBuilder.cs](src/Presentation/AgendaRowBuilder.cs)、[QuickCaptureController.cs](src/Presentation/QuickCaptureController.cs)）：自定义镂空半透明复选框、默认已完成柔灰沉底（`SinkBottom`）、长标题优雅省略号截断，静默「新增待办」按钮点击后就地展开自然语言快录与快捷微面板；④ **极简顶/底线框图标入口 + 独立弹出时间轴窗口**（[Timeline.xaml](src/Timeline.xaml)、[TimelineWindow.cs](src/Presentation/TimelineWindow.cs)）：底栏左侧为「提醒视图 / 事件时间轴与完成历史 / 按需搜索」，右侧为「新建编辑 / 文本提取 / 周视图挂件 / 更多设置」，并在 [Desk.xaml](src/Desk.xaml) / [DeskList.cs](src/Presentation/DeskList.cs) 支持按单一分类云游。全套验证扩充至 **259 / 259 PASS**（模型 18 + CoreTests 93 + WPF 148）。

## 分支与 CI 状态

- 唯一活跃主干：`main`（与 `origin/main` 同步）。
- GitHub Actions CI：[.github/workflows/ci.yml](.github/workflows/ci.yml) 在 `windows-latest` 自动运行三套验证并上传 9 张离屏预览图。

## 当前交付与验证结果（2026-12-09 本机实测）

| 工作项 | 实测命令与结果 | 待验证 / 后续 |
| --- | --- | --- |
| Windows WPF 原型与验收 | `powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify`：**148 / 148 PASS**（新增半透明竖条主控台、外挂分类书签展缩、按需透明度滑块持久化、一键收起、独立 `TimelineWindow` 双页签、单分类云游与静默新增待办展开用例；目视验收 9 张离屏预览图）。 | 多显示器拖拽、系统托盘实机交互、`Win+D` 嵌入桌面手感与声音听感待人工体验。 |
| 跨平台核心层测试（.NET 10 SDK） | `dotnet run --project tests/CoreTests/CoreTests.csproj`：**93 / 93 PASS**（锁定 C# 5.0 语法，含 `Entries + Completions + Timeline` 全量 XML↔SQLite 往返与 `SortEntries` 校验）。 | 已接入 GitHub Actions CI 自动执行。 |
| 概念数据模型（Node.js 24/26 + SQLite） | `node research/verify-model.mjs`：**18 / 18 PASS**（覆盖分类、浮窗、投递去重、覆写、团队 `Any`/`All`、延时 `Snooze`、节假日免打扰与时间轴保护）。 | 已接入 GitHub Actions CI 自动执行。 |
| 敬业签 3.4.2.1 只读基线与黑盒清单 | [research/Measure-JyqData.ps1](research/Measure-JyqData.ps1) 已实测完成 `S0 → S1`（95s 静置 `UNCHANGED`，确认 3 份 4 KiB 页对齐非明文文件分域存储）。 | 实验 1–4（改期/离线补发/云游勾选/周期推进）涉及向敬业签写入虚构待办，按 [AGENTS.md](AGENTS.md) 需由用户在测试账号下人工点按并运行脚本对比 `S2`–`S4`。 |

## 如何复现（全套 259 项自动化校验）

```powershell
# 1. SQLite 概念模型（18 项）
node research/verify-model.mjs

# 2. 跨平台核心层 + XML<->SQLite 全量往返（93 项）
dotnet run --project tests/CoreTests/CoreTests.csproj

# 3. Windows 原生 WPF 构建 + 全量 UI/领域验收 + 9 张离屏快照（148 项）
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Verify

# 4. 敬业签只读脱敏元数据取样与差分
powershell -ExecutionPolicy Bypass -File .\research\Measure-JyqData.ps1 -Label S0 -OutFile "$env:TEMP\jyq-S0.json"
```

## 下一步建议

1. **实机体验新版 `dist\Shixu.exe`**：在桌面实际拖拽主控台、点击左侧书签切换/新建分类、在顶栏 `≡` / 底栏 `⋮` 调透明度、体验 `^` 一键收起与 `☑` 独立时间轴窗，反馈手感微调项。
2. **人工完成实验 1–4 回填（约 10 分钟）**：在敬业签测试账号下按 [docs/orig-3.4.2.1-experiment-checklist.md](docs/orig-3.4.2.1-experiment-checklist.md) 依次点按操作，并用 `Measure-JyqData.ps1` 采集 `S2`/`S3`/`S4` 差分表贴回清单，即可闭环原版行为校准。
3. **可选原型演进方向**：
   - **月历/周视图挂件透明度同样收纳进右上角浮层**：使所有窗口零常驻透明度滑块；
   - **内置 SQLite 存储后端（`SqliteAgendaStore : IAgendaStore`）**：与当前 XML 后端平行可切换。

阅读顺序见 [项目约定](AGENTS.md)、[决策背景](CONTEXT.md)、[架构规范](docs/ARCHITECTURE.md) 与 [竞品录屏分析](docs/COMPETITOR_ANALYSIS_3.4.2.1.md)。
