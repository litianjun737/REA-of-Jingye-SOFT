# 「时序」桌面日程管理软件架构与数据模型规范

> 本文档作为仓库内**单一事实源（Source of Truth）**，汇总实体关系、提醒与周期状态机、跨窗口共享写路径、分层代码结构、存储抽象及团队指派规则。竞品界面实测补充见 [COMPETITOR_ANALYSIS_3.4.2.1.md](COMPETITOR_ANALYSIS_3.4.2.1.md)；所有结论按 [AGENTS.md](../AGENTS.md) 严格标明证据来源。

---

## 1. 证据分层矩阵

| 能力域 | 敬业签原版 3.4.2.1 | 概念模型（`research/verify-model.mjs` SQLite） | 「时序」原型（`src/` C# 5.0 / WPF） |
| --- | --- | --- | --- |
| 界面功能块与数据域边界 | ✅ 完整 388.8s 脱敏录屏二次校验（12 模块、六大边界，见 [竞品分析](COMPETITOR_ANALYSIS_3.4.2.1.md)） | ✅ 内存 SQLite 18/18 通过 | ✅ 聚焦核心日程域，剔除外围杂项 |
| 内联快录、中文时间解析与重要度/色标 | ✅ 录屏实测 `[AI]` 胶囊 + 4 快捷时间 + 7 色标 + 重要事项 | 拟议扩展 | ✅ `NaturalTimeParser` + 静默「新增待办」点击展开快录 + 浮窗快录 + `Entry.Important/ColorTag` |
| 单次提醒改期与重开去重 | 待受控实测（注：设置实测含「启动时显示提醒」「60s 自动关闭」「节假日免打扰」开关） | ✅ 内存 SQLite 验通过 | ✅ `Verify.cs` 实机通过 |
| 弹窗前崩溃防漏提醒（At-least-once） | 待受控实测 | ✅ 投递日志去重验通过 | ✅ `DeliverDue` 先展示后原子落盘 |
| 提醒延时（Snooze）与投递策略 | ✅ 录屏实测 4 类预设 + 启动补发 / 60s 自动关闭 / 节假日免打扰 | 拟议扩展 | ✅ `Agenda.Snooze` + `ReminderPolicy` + `HolidayCalendar` + 可交互 `Toast` |
| 显示偏好与双层快捷键 | ✅ 录屏实测完成划线/隐藏、一周起始日、置顶、全局热键与软件内快捷键 | 正交表现域 | ✅ `DisplayPreference`（含 `MainTransparency`/`PinnedCategories`/`SortMode`）+ `XmlDisplayPreferenceStore` + `GlobalHotkeys` + 浮窗位置/透明度持久化 |
| 统一本地事件时间轴与审计保护 | ✅ 录屏实证 `F6`/`F7` 同源 + 修改记录隐私开关 + 清理日志 | 独立审计流 | ✅ `TimelineEvent` + 独立按需弹出 `TimelineWindow`（时间轴 4 维筛选 + 完成历史双页签）+ `ClearTimeline` 严格保护 `CompletionRecord` |
| 主面板嵌入桌面、系统托盘与双形态透明日历挂件 | ✅ 录屏实测主面板嵌入桌面、透明月历与周视图 | 共享只读投影 | ✅ `DesktopEmbed` + `TrayHost` + `MonthCalendarWidget` + `WeekBarWidget` |
| 深冷蓝半透明竖条主控台视觉体系 | ✅ 参照敬业签 Windows 核心竖条截图（外挂分类书签 + 顶/底极简图标 + 按需透明调节） | 无关数据域 | ✅ 深冷蓝玻璃主控台 `#0E223A→#09172A` + 左侧外挂分类耳标 + 镂空复选框 + 取消常驻滑块改按需浮层 + 浅色弹窗表单 |
| 主窗口与桌面浮窗共享条目 ID | 录屏可见「云游」入口及提醒中心快捷勾选；写入联动待实测 | ✅ `desk_pins` 引用同一 `entry_id` | ✅ `Planner` 与 `DeskList` 共享 `Agenda` |
| 个人周期事项（公历 + 农历 + 历史 + 撤回 + 跳过本期） | 录屏印证 `F6` 完成与 `F7` 时间轴同源（修改记录受隐私开关控制）；细节待实测 | ✅ 共享 `tests/spec-vectors.json` | ✅ `Recurrence.cs` + `CompletionRecord` + `SkipOccurrence` |
| 单次实例改期覆写（仅改本次） | 待受控实测 | ✅ `occurrences` 覆写记录 | ✅ `Entry.BaseAt` + `RescheduleOccurrence` |
| 分类隔离与快捷搜索 | 录屏实测多分类页签、分类密码复锁与全局搜索窗 | ✅ `categories` 外键隔离 | ✅ `Entry.Category` + `Agenda.Search` |
| 团队指派（任一完成 / 全员完成） | 官方手册已载明规则 | ✅ SQLite 成员聚合验通过 | ✅ `TeamAssignment.cs` + 周期重置 + 成员胶囊 + 主框同步 |
| 导入导出与跨存储迁移 | 手册支持导出/云同步 | ✅ `tests/spec-vectors.json` 共用 | ✅ `AgendaTransfer.cs`（MD/JSON）+ `tools/migrate-xml-sqlite.mjs` |
| 本地物理存储格式 | 设置实测默认路径 `%AppData%\jingyeqian`；3 份 `.jyq` 非标准 SQLite 头 | 内存 SQLite（关系验证） | `IAgendaStore` → `XmlAgendaStore`（兼容 v1–v4 XML）+ SQLite 桥接 |

---

## 2. 实体关系图（ER Diagram）

```mermaid
erDiagram
    CATEGORY ||--o{ ENTRY : groups
    ENTRY ||--o| RECURRENCE_RULE : defines
    ENTRY ||--o{ COMPLETION_RECORD : logs
    ENTRY ||--o{ DELIVERY_ATTEMPT : triggers
    ENTRY ||--o{ TEAM_ASSIGNMENT : assigns
    ENTRY ||--o{ DESK_VIEW_REF : pins

    CATEGORY {
        string name PK
    }
    ENTRY {
        string id PK
        string title
        string category FK
        datetime at
        datetime base_at
        bool reminder
        bool important
        string color_tag
        bool completed
        bool notified
        bool unscheduled
    }
    RECURRENCE_RULE {
        string frequency
        int interval
        int anchor_day
        string calendar
    }
    COMPLETION_RECORD {
        string id PK
        string entry_id FK
        string title_snapshot
        string category_snapshot
        datetime scheduled_at
        datetime series_slot_at
        bool was_overridden
        datetime completed_at
        datetime advanced_to_at
        bool previous_notified
        string completed_by
    }
    TEAM_ASSIGNMENT {
        string entry_id FK
        string member_id
        string completion_mode
        bool member_completed
    }
```

---

## 3. 周期实例、跳过、提醒投递与完成撤回状态机

```mermaid
stateDiagram-v2
    [*] --> Pending : 新建排期条目
    Pending --> Pending : 改期 / 单次实例覆写 (BaseAt留存, Notified=false)
    Pending --> Pending : 跳过本期 SkipOccurrence (推进至下期, 不写CompletionRecord, 重置团队进度)
    Pending --> Delivering : At <= Now 且 Reminder=true 且 !Notified
    Delivering --> Pending : 弹窗显示失败 (磁盘保持未提醒，重开补发)
    Delivering --> NotifiedPendingSave : 弹窗成功打开 (内存 Notified=true)
    NotifiedPendingSave --> Notified : 原子落盘成功 (HasPendingSave=false)
    NotifiedPendingSave --> NotifiedPendingSave : 写盘失败 (下次 Tick 仅重试落盘不重弹)

    Pending --> CompletedOneOff : 单次条目勾选完成 (团队非周期同步成员态)
    Notified --> CompletedOneOff : 单次条目勾选完成
    CompletedOneOff --> Pending : 取消勾选恢复待办 (同步重置成员态)

    Pending --> AdvancedNext : 周期条目完成本期 (写入 CompletionRecord + 推进下期)
    Notified --> AdvancedNext : 周期条目完成本期 (按 BaseAt 或 At 推进 + 过期追平)
    AdvancedNext --> Pending : 周期保持活跃 (BaseAt清空, Notified=false, 团队成员重置)
    AdvancedNext --> RollbackPrev : 撤回最近一期完成 (且未被手动改期)
    RollbackPrev --> Pending : 恢复 ScheduledAt / BaseAt / PreviousNotified
```

### 关键不变量
1. **单次实例改期覆写**：`RescheduleOccurrence(id, newAt)` 将原排期槽位暂存于 `Entry.BaseAt`，当前显示与提醒按 `Entry.At` 生效；完成或跳过本期后以 `BaseAt` 为基准计算下一期，随后清空 `BaseAt`，使后续周期自动回到原规律。
2. **跳过本期不污染完成历史**：`SkipOccurrence(id, asOf)` 推进到下一期、清空 `BaseAt`、重置 `Notified` 与团队成员当期进度，但**不产生** `CompletionRecord`。
3. **非周期团队条目状态一致性**：`Complete(id, completed)` 与 `CompleteMember(...)` 共同维护 `entry.Completed == entry.Assignment.IsSatisfied()`，避免勾选主框与成员进度胶囊出现矛盾态。
4. **原子保存与旧版兼容**：`SaveWithAssignment` 在单次 `Commit` 中完成条目与指派写入；`XmlAgendaStore` 兼容读取 v1 `<ArrayOfEntry>`（包括早期平表扩展字段）并无损保留条目 ID，写入时升级为 v4 `<AgendaBook>`（新增的 `Important` 与 `ColorTag` 采用可选默认零值字段，旧 XML 零迁移成本加载）。
5. **策略域三分与核心完成快照保护**：后续引入偏好与审计能力时，须分离 `DisplayPreference`（仅表现层）、`ReminderPolicy`（投递层，含启动补发/60s自动关闭/节假日免打扰/延时预设）与 `PrivacyPolicy`（分类锁与修改审计开关），并确保共享只读 `HolidayCalendar` 同时服务日历与免打扰判定，且日志清理绝不破坏支撑周期撤回的 `CompletionRecord`。

---

## 4. 高内聚、低耦合的分层目录结构

```mermaid
flowchart LR
    APP["src/App.cs<br/>组合根 / 单实例互斥"] --> PRES["src/Presentation/<br/>Planner（深冷蓝半透明竖条主控台）· AgendaRowBuilder · QuickCaptureController · BackupController<br/>TimelineWindow · EditorDialog · DeskList（支持单分类云游）· MonthCalendarWidget · WeekBarWidget<br/>DesktopEmbed · TrayHost · GlobalHotkeys · ReminderSettingsDialog<br/>DisplaySettingsDialog · CaptureDialog · Toast · Labels · Layouts · Palette"]
    APP --> STOR["src/Storage/<br/>XmlAgendaStore · XmlPolicyStore · XmlDisplayPreferenceStore"]
    PRES --> DOM["src/Domain/<br/>Entry · Recurrence · TeamAssignment · CompletionRecord<br/>TimelineEvent · HolidayCalendar · ReminderPolicy · DisplayPreference<br/>AgendaValidator · IAgendaStore · Agenda · AgendaTransfer"]
    PRES --> CAP["src/Capture/<br/>TodoExtractor · NaturalTimeParser"]
    STOR --> DOM
```

| 目录 / 文件 | 单一职责 | 依赖方向 |
| --- | --- | --- |
| `src/Domain/Entry.cs` | 条目实体与自身到期/状态判断 | 无外部依赖 |
| `src/Domain/Recurrence.cs` | 公历/农历周期规则与无上限锚点推算 | 仅 `.NET BCL` |
| `src/Domain/TeamAssignment.cs` | 团队指派模式（`Single/Any/All`）与成员进度聚合 | 仅 `.NET BCL` |
| `src/Domain/CompletionRecord.cs` | 不可变周期完成快照与 `AgendaBook` 聚合根 | `Entry`、`TimelineEvent` |
| `src/Domain/TimelineEvent.cs` | 本地操作审计事件快照（与周期回滚快照分离，防误清） | 无外部依赖 |
| `src/Domain/IAgendaStore.cs` | 存取边界接口与 `InMemoryAgendaStore` | `AgendaBook` |
| `src/Domain/HolidayCalendar.cs` | 共享只读历法与法定节假日服务（供日历与免打扰复用） | 无外部依赖 |
| `src/Domain/ReminderPolicy.cs` | 提醒投递策略模型、延时预设解析与 `IReminderPolicyStore` | 仅 `.NET BCL` |
| `src/Domain/DisplayPreference.cs` | 显示与交互偏好模型（完成效果/周起始日/置顶/热键/浮窗持久化）与 `IDisplayPreferenceStore` | 仅 `.NET BCL` |
| `src/Domain/AgendaValidator.cs` | 集中式加载/合并数据校验与规范化 | `Domain` 实体 |
| `src/Domain/Agenda.cs` | 核心领域服务（增删改、覆写、延时 Snooze、跳过、完成/撤回、团队、搜索、策略化投递） | `Domain` 内部 |
| `src/Domain/AgendaTransfer.cs` | Markdown / JSON 导出与跨存储迁移 | `Domain` 内部 |
| `src/Storage/XmlAgendaStore.cs` | 业务日程文件 IO 层（v1–v4 XML 读写、刷盘原子替换） | 依赖 `Domain` |
| `src/Storage/XmlPolicyStore.cs` | 提醒策略独立 XML 存储（不污染业务日程簿） | 依赖 `Domain` |
| `src/Storage/XmlDisplayPreferenceStore.cs` | 显示偏好独立 XML 存储（不污染业务与投递策略） | 依赖 `Domain` |
| `src/Capture/TodoExtractor.cs` | 自由文本待办候选切分（纯函数） | 无 |
| `src/Capture/NaturalTimeParser.cs` | 本地中文自然语言时间解析与标题清洗（纯函数） | 无 |
| `src/Presentation/` | WPF 视图层；`Planner` 为深冷蓝半透明竖条主控台，行渲染（`AgendaRowBuilder`）、快录（`QuickCaptureController`）、备份导入导出（`BackupController`）与时间轴/完成历史窗口（`TimelineWindow`）各自高内聚拆解，窗口间零互相引用 | 依赖 `Domain`、`Capture` |
| `src/App.cs` | 进程入口与互斥锁 | 组合根 |
| `tests/Verify.cs` + `build.ps1` | Windows 原生 `csc.exe` 递归编译、148 项综合验证与 9 张离屏快照 | Windows .NET Framework / WPF |
| `tests/CoreTests/` + `tests/spec-vectors.json` | 跨平台核心层测试（93 项，含 XML↔SQLite 往返）与共享规范向量 | .NET SDK |
| `research/verify-model.mjs` + `tools/migrate-xml-sqlite.mjs` | SQLite 概念模型验证（18 项）与含 `Timeline` 的 XML↔SQLite 无损迁移桥接 | Node.js 22+ |
