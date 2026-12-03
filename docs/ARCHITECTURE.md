# 「时序」桌面日程管理软件架构与数据模型规范

> 本文档作为仓库内**单一事实源（Source of Truth）**，汇总实体关系、提醒与周期状态机、跨窗口共享写路径、存储抽象及团队指派目标规则。所有结论按 [AGENTS.md](../AGENTS.md) 严格标明证据来源。

---

## 1. 证据分层矩阵

| 能力域 | 敬业签原版 3.4.2.1 | 概念模型（`research/verify-model.mjs` SQLite） | 「时序」原型（`src/` C# 5.0 / WPF） |
| --- | --- | --- | --- |
| 单次提醒改期与重开去重 | 待实测（清单见 [orig-3.4.2.1-experiment-checklist.md](orig-3.4.2.1-experiment-checklist.md)） | ✅ 内存 SQLite 验通过 | ✅ 核心测试 + WPF 验通过 |
| 弹窗前崩溃防漏提醒（At-least-once） | 待实测 | ✅ 投递日志去重验通过 | ✅ `DeliverDue` 先展示后落盘 |
| 主窗口与桌面浮窗共享条目 ID | 手册与截图可见云游浮窗；联动待实测 | ✅ `desk_pins` 引用同一 `entry_id` | ✅ `Planner` 与 `DeskList` 共享 `Agenda` |
| 个人周期事项（公历 + 农历 + 历史 + 撤回） | 手册支持公历/农历周期；细节待实测 | ✅ 共享 `tests/spec-vectors.json` | ✅ `Recurrence.cs` + `CompletionRecord` |
| 单次实例改期覆写（仅改本次） | 待实测 | ✅ `occurrences` 覆写记录 | ✅ `Entry.BaseAt` + `RescheduleOccurrence` |
| 分类隔离与快捷搜索 | 手册支持多分类 | ✅ `categories` 外键隔离 | ✅ `Entry.Category` + `Agenda.Search` |
| 团队指派（任一完成 / 全员完成） | 手册已载明规则 | ✅ SQLite 成员聚合验通过 | ✅ `TeamAssignment.cs` + 周期重置 + 主窗口成员胶囊 |
| 导入导出与跨存储迁移 | 手册支持导出/云同步 | ✅ `tests/spec-vectors.json` 共用 | ✅ `AgendaTransfer.cs`（MD/JSON/XML）+ `tools/migrate-xml-sqlite.mjs` 双向无损回环 |
| 本地物理存储格式 | 3 份 `.jyq` 未匹配标准 SQLite 头（用途待证） | 内存 SQLite（关系验证） | `IAgendaStore` → `XmlAgendaStore`（兼容 v1–v4 XML）+ SQLite 双向迁移桥接 |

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
    }
    TEAM_ASSIGNMENT {
        string entry_id FK
        string member_id
        string completion_mode
        bool member_completed
    }
```

---

## 3. 周期实例、提醒投递与完成撤回状态机

```mermaid
stateDiagram-v2
    [*] --> Pending : 新建排期条目
    Pending --> Pending : 改期 / 单次实例覆写 (Notified=false)
    Pending --> Delivering : At <= Now 且 Reminder=true 且 !Notified
    Delivering --> Pending : 弹窗显示失败 (磁盘保持未提醒，重开补发)
    Delivering --> NotifiedPendingSave : 弹窗成功打开 (内存 Notified=true)
    NotifiedPendingSave --> Notified : 原子落盘成功 (HasPendingSave=false)
    NotifiedPendingSave --> NotifiedPendingSave : 写盘失败 (下次 Tick 仅重试落盘不重弹)

    Pending --> CompletedOneOff : 单次条目勾选完成
    Notified --> CompletedOneOff : 单次条目勾选完成
    CompletedOneOff --> Pending : 取消勾选恢复待办

    Pending --> AdvancedNext : 周期条目完成本期 (写入 CompletionRecord + 推进下期)
    Notified --> AdvancedNext : 周期条目完成本期 (按 BaseAt 或 At 推进 + 过期追平)
    AdvancedNext --> Pending : 周期保持活跃 (BaseAt清空, Notified=false)
    AdvancedNext --> RollbackPrev : 撤回最近一期完成 (且未被手动改期)
    RollbackPrev --> Pending : 恢复 ScheduledAt / BaseAt / PreviousNotified
```

### 关键不变量
1. **单次实例改期覆写**：`RescheduleOccurrence(id, newAt)` 将原排期槽位暂存于 `Entry.BaseAt`，当前显示与提醒按 `Entry.At` 生效；完成本期后以 `BaseAt` 为基准计算下一期，随后清空 `BaseAt`，使后续周期自动回到原规律。
2. **月末与农历锚定**：公历 `AnchorDay` 保证 `1/31 → 2/28 → 3/31` 及闰日 `2/29` 不漂移；农历基于 .NET 内置 `ChineseLunisolarCalendar` 按逻辑月（自动跳过闰月插入的偏移）与农历锚定日计算，保证大月三十在小月自动回退廿九、下个大月恢复三十。
3. **跨多期过期追平**：若停机跨过多个周期，传入完成时刻 `completedAt` 时自动推进至严格大于 `completedAt` 的下一期，避免完成瞬间连续补弹多条历史过期提醒。
4. **安全撤回（`UndoCompletion`）**：仅当撤回记录是该条目最新一条完成记录、条目仍为周期项且当前 `At == record.AdvancedToAt` 时，才回滚 `At`、`BaseAt` 与 `PreviousNotified`；若用户此后已手动改期或已完成更新一期，则仅删除该历史记录而不破坏当前排期。

---

## 4. 跨窗口共享写入与防双刷链路

```mermaid
sequenceDiagram
    participant Desk as DeskList (桌面浮窗)
    participant Core as Agenda (单一领域入口)
    participant Store as IAgendaStore (XmlAgendaStore)
    participant Main as Planner (主窗口)

    Desk->>Core: Complete(entryId, true, DateTime.Now)
    Core->>Core: 校验 + 写 CompletionRecord / 推进下期
    Core->>Store: Save(AgendaBook v3, 临时文件 + File.Replace)
    Store-->>Core: 落盘成功
    Core-->>Desk: 返回
    Desk->>Main: changed() -> Paint(syncDesk: false)
    Main->>Main: 刷新主列表 / 历史视图 (不回调 Desk.Refresh)
    Desk->>Desk: Refresh() (单次重建浮窗行)
```

---

## 5. 存储演进与旧版 XML 兼容路线

```mermaid
flowchart LR
    V1["旧版 XML (<ArrayOfEntry>)"] --> Loader["XmlAgendaStore.Load()"]
    V2["新版 XML (<AgendaBook> v2/v3)"] --> Loader
    Loader --> Domain["Agenda 领域引擎"]
    Domain --> Interface["IAgendaStore 接口"]
    Interface --> XmlImpl["XmlAgendaStore (当前默认，零外部依赖)"]
    Interface --> MemImpl["InMemoryAgendaStore (纯内存单测/故障注入)"]
    Interface -.-> SqliteImpl["SqliteAgendaStore (后续迁移目标)"]
```

---

## 6. 团队指派完成规则（目标设计，已在 SQLite 概念模型验证）

```mermaid
flowchart TD
    Action["成员 M 勾选完成指派条目 E"] --> Mode{"E.completion_mode"}
    Mode -- "any (任一成员完成)" --> MarkDone["条目标记已完成 + 记录完成人 M"]
    Mode -- "all (全员完成)" --> CheckAll{"所有指派成员是否均已完成？"}
    CheckAll -- "否" --> KeepPending["条目保持待办，仅更新成员 M 状态"]
    CheckAll -- "是" --> MarkDoneAll["条目标记已完成 + 聚合全部成员完成时间"]
```

---

## 7. 模块清单与验证命令

| 路径 | 职责 | 平台依赖 |
| --- | --- | --- |
| `src/Recurrence.cs` | 公历/农历周期规则、锚定日计算与农历日期格式化 | 纯 C# 5.0（无 UI） |
| `src/TeamAssignment.cs` | 团队指派（`Any`/`All` 成员聚合、成员列表解析与校验） | 纯 C# 5.0（无 UI） |
| `src/TodoExtractor.cs` | 文本逐行待办提取与行动项识别 | 纯 C# 5.0（无 UI） |
| `src/AgendaStore.cs` | `IAgendaStore` 接口、`XmlAgendaStore`、`InMemoryAgendaStore` | 纯 C# 5.0（无 UI） |
| `src/Agenda.cs` | 核心领域状态机（条目、分类、搜索、改期覆写、团队指派、完成历史、合并与投递去重） | 纯 C# 5.0（无 UI） |
| `src/AgendaTransfer.cs` | 零依赖 Markdown / JSON 导出与跨 `IAgendaStore` 幂等迁移 | 纯 C# 5.0（无 UI） |
| `src/Planner.cs` / `DeskList.cs` / `CaptureDialog.cs` / `App.cs` | Windows WPF 主窗口、透明浮窗、提取弹窗、成员交互与导出备份 | Windows WPF |
| `tools/migrate-xml-sqlite.mjs` | `AgendaBook` XML ↔ 磁盘 SQLite `.db` 双向无损迁移桥接工具 | Node.js 22+ |
| `tests/spec-vectors.json` | 跨语言机器可读规范向量（C# 核心与 Node 模型共用） | 无 |
| `tests/CoreTests/` | 跨平台核心层测试（锁定 C# 5.0，含 XML→SQLite→XML 实测回环） | 任意平台 .NET SDK |
| `research/verify-model.mjs` | 独立 SQLite 概念关系验证（分类、浮窗、周期、团队聚合、投递去重） | Node.js 22+ |
| `tests/Verify.cs` + `build.ps1` | Windows 原生编译、WPF 验收与离屏截图 | Windows .NET Framework |
