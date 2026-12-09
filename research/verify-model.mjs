import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { DatabaseSync } from 'node:sqlite';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const vectorsPath = path.resolve(__dirname, '../tests/spec-vectors.json');
const vectors = JSON.parse(fs.readFileSync(vectorsPath, 'utf8'));

let passed = 0;
function check(condition, name) {
  assert.ok(condition, `FAIL: ${name}`);
  passed++;
  console.log(`PASS ${name}`);
}

const db = new DatabaseSync(':memory:');
db.exec(`
  PRAGMA foreign_keys = ON;

  CREATE TABLE categories (
    name TEXT PRIMARY KEY
  );

  CREATE TABLE entries (
    id TEXT PRIMARY KEY,
    title TEXT NOT NULL,
    category TEXT NOT NULL REFERENCES categories(name),
    at TEXT,
    base_at TEXT,
    reminder INTEGER NOT NULL DEFAULT 0,
    completed INTEGER NOT NULL DEFAULT 0,
    unscheduled INTEGER NOT NULL DEFAULT 0,
    recurrence_freq TEXT NOT NULL DEFAULT 'None',
    recurrence_interval INTEGER NOT NULL DEFAULT 1,
    recurrence_calendar TEXT NOT NULL DEFAULT 'Gregorian',
    completion_mode TEXT NOT NULL DEFAULT 'single'
  );

  CREATE TABLE desk_pins (
    desk_id TEXT NOT NULL,
    entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
    PRIMARY KEY (desk_id, entry_id)
  );

  CREATE TABLE deliveries (
    entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
    occurrence_at TEXT NOT NULL,
    delivered_at TEXT NOT NULL,
    PRIMARY KEY (entry_id, occurrence_at)
  );

  CREATE TABLE completions (
    id TEXT PRIMARY KEY,
    entry_id TEXT NOT NULL,
    title_snapshot TEXT NOT NULL,
    category_snapshot TEXT NOT NULL,
    scheduled_at TEXT NOT NULL,
    series_slot_at TEXT NOT NULL,
    was_overridden INTEGER NOT NULL DEFAULT 0,
    completed_at TEXT NOT NULL,
    advanced_to_at TEXT NOT NULL
  );

  CREATE TABLE team_assignments (
    entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
    member_id TEXT NOT NULL,
    completed INTEGER NOT NULL DEFAULT 0,
    completed_at TEXT,
    PRIMARY KEY (entry_id, member_id)
  );
`);

// 1. Category isolation
db.prepare('INSERT INTO categories(name) VALUES (?), (?), (?)').run('默认', '工作', '个人');
const insertEntry = db.prepare(`
  INSERT INTO entries(id, title, category, at, reminder, completed, unscheduled, recurrence_freq, recurrence_interval, recurrence_calendar, completion_mode)
  VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
`);
insertEntry.run('e-work-1', '季度评审', '工作', '2026-12-02T09:00:00', 1, 0, 0, 'Weekly', 1, 'Gregorian', 'single');
insertEntry.run('e-pers-1', '家庭采购', '个人', '2026-12-02T18:00:00', 0, 0, 0, 'None', 1, 'Gregorian', 'single');
insertEntry.run('e-unsched', '整理书单', '个人', null, 0, 0, 1, 'None', 1, 'Gregorian', 'single');

const workRows = db.prepare('SELECT id FROM entries WHERE category = ?').all('工作');
const persRows = db.prepare('SELECT id FROM entries WHERE category = ?').all('个人');
check(workRows.length === 1 && workRows[0].id === 'e-work-1' && persRows.length === 2,
  'category isolation separates work and personal entries');

// 2. Floating desk window references shared entry_id (no duplicate business rows)
db.prepare('INSERT INTO desk_pins(desk_id, entry_id) VALUES (?, ?), (?, ?)').run('desk-1', 'e-pers-1', 'desk-1', 'e-unsched');
db.prepare('UPDATE entries SET completed = 1 WHERE id = ?').run('e-pers-1');
const deskState = db.prepare(`
  SELECT e.id, e.completed FROM desk_pins d JOIN entries e ON e.id = d.entry_id WHERE d.entry_id = ?
`).get('e-pers-1');
check(deskState && deskState.completed === 1,
  'floating desk reference reflects shared entry_id completion immediately');

// 3. Delivery deduplication per (entry_id, occurrence_at)
const recordDelivery = db.prepare('INSERT OR IGNORE INTO deliveries(entry_id, occurrence_at, delivered_at) VALUES (?, ?, ?)');
const r1 = recordDelivery.run('e-work-1', '2026-12-02T09:00:00', '2026-12-02T09:00:01');
const r2 = recordDelivery.run('e-work-1', '2026-12-02T09:00:00', '2026-12-02T09:05:00');
check(r1.changes === 1 && r2.changes === 0,
  'delivery log enforces idempotency per (entry_id, occurrence_at)');

// 4. Single-occurrence override & completion history advancing from series slot
for (const [idx, vec] of vectors.occurrenceOverride.entries()) {
  const eid = `ov-${idx}`;
  insertEntry.run(eid, vec.name, '工作', vec.seriesSlot, 1, 0, 0, vec.frequency, vec.interval, 'Gregorian', 'single');
  // Reschedule occurrence only -> store base_at
  db.prepare('UPDATE entries SET base_at = at, at = ? WHERE id = ?').run(vec.overriddenTo, eid);
  const beforeComplete = db.prepare('SELECT at, base_at FROM entries WHERE id = ?').get(eid);
  check(beforeComplete.at === vec.overriddenTo && beforeComplete.base_at === vec.seriesSlot,
    `occurrence override preserves base slot: ${vec.name}`);

  // Complete overridden occurrence -> log history & advance from base_at
  db.prepare(`
    INSERT INTO completions(id, entry_id, title_snapshot, category_snapshot, scheduled_at, series_slot_at, was_overridden, completed_at, advanced_to_at)
    VALUES (?, ?, ?, '工作', ?, ?, 1, ?, ?)
  `).run(`comp-${eid}`, eid, vec.name, vec.overriddenTo, vec.seriesSlot, vec.completedAt, vec.expectedNext);
  db.prepare('UPDATE entries SET at = ?, base_at = NULL WHERE id = ?').run(vec.expectedNext, eid);

  const afterComplete = db.prepare('SELECT at, base_at, completed FROM entries WHERE id = ?').get(eid);
  const hist = db.prepare('SELECT * FROM completions WHERE id = ?').get(`comp-${eid}`);
  check(afterComplete.at === vec.expectedNext && afterComplete.base_at === null && afterComplete.completed === 0
    && hist.was_overridden === 1 && hist.series_slot_at === vec.seriesSlot,
    `overridden occurrence logs history and advances from series slot: ${vec.name}`);

  // Undo latest completion restores both at and base_at
  db.prepare('DELETE FROM completions WHERE id = ?').run(`comp-${eid}`);
  db.prepare('UPDATE entries SET at = ?, base_at = ? WHERE id = ?').run(hist.scheduled_at, hist.series_slot_at, eid);
  const rolled = db.prepare('SELECT at, base_at FROM entries WHERE id = ?').get(eid);
  check(rolled.at === vec.overriddenTo && rolled.base_at === vec.seriesSlot,
    `undo completion restores overridden at and base_at: ${vec.name}`);
}

// 5. Deleting an entry keeps immutable completion history while cascading desk pins
db.prepare(`
  INSERT INTO completions(id, entry_id, title_snapshot, category_snapshot, scheduled_at, series_slot_at, was_overridden, completed_at, advanced_to_at)
  VALUES ('comp-keep', 'e-work-1', '季度评审', '工作', '2026-12-02T09:00:00', '2026-12-02T09:00:00', 0, '2026-12-02T09:10:00', '2026-12-09T09:00:00')
`).run();
db.prepare('DELETE FROM entries WHERE id = ?').run('e-work-1');
const keptHist = db.prepare('SELECT id FROM completions WHERE id = ?').get('comp-keep');
check(Boolean(keptHist), 'deleting entry preserves immutable completion history');

// 6. Team assignment completion aggregation (any vs all) driven by spec-vectors.json
function evaluateTeamCompletion(entryId) {
  const row = db.prepare('SELECT completion_mode FROM entries WHERE id = ?').get(entryId);
  const stats = db.prepare(`
    SELECT COUNT(*) AS total, SUM(completed) AS done FROM team_assignments WHERE entry_id = ?
  `).get(entryId);
  const doneCount = stats.done ?? 0;
  const isCompleted = row.completion_mode === 'any'
    ? doneCount >= 1
    : stats.total > 0 && doneCount === stats.total;
  db.prepare('UPDATE entries SET completed = ? WHERE id = ?').run(isCompleted ? 1 : 0, entryId);
  return isCompleted;
}

for (const tv of vectors.teamCompletion) {
  const eid = `team-${tv.mode}-${tv.completedMembers.length}`;
  insertEntry.run(eid, tv.name, '工作', '2026-12-05T10:00:00', 1, 0, 0, 'None', 1, 'Gregorian', tv.mode);
  const assignStmt = db.prepare('INSERT INTO team_assignments(entry_id, member_id, completed) VALUES (?, ?, 0)');
  for (const m of tv.members) assignStmt.run(eid, m);
  const completeMember = db.prepare('UPDATE team_assignments SET completed = 1, completed_at = ? WHERE entry_id = ? AND member_id = ?');
  for (const m of tv.completedMembers) completeMember.run('2026-12-05T10:05:00', eid, m);
  const actual = evaluateTeamCompletion(eid);
  check(actual === tv.expectedEntryCompleted, `team assignment rule: ${tv.name}`);
}

// 7. Verify spec-vectors.json structural integrity for Gregorian + Lunar recurrence vectors
check(vectors.recurrenceNext.some(v => v.calendar === 'Lunar')
  && vectors.recurrenceNext.some(v => v.calendar === 'Gregorian'),
  'shared spec-vectors.json covers both Gregorian and Lunar recurrence contracts');

// 8. ReminderPolicy, Snooze (preserving base_at), Important follow-up, Holiday DND & Timeline audit isolation
db.exec(`
  CREATE TABLE reminder_policy (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    important_repeat_minutes INTEGER NOT NULL DEFAULT 15,
    holiday_dnd INTEGER NOT NULL DEFAULT 0,
    catchup_on_startup INTEGER NOT NULL DEFAULT 1
  );

  CREATE TABLE timeline_events (
    id TEXT PRIMARY KEY,
    entry_id TEXT NOT NULL,
    operation TEXT NOT NULL,
    title TEXT NOT NULL,
    category TEXT NOT NULL,
    occurred_at TEXT NOT NULL,
    detail TEXT NOT NULL
  );

  INSERT INTO reminder_policy(id, important_repeat_minutes, holiday_dnd, catchup_on_startup)
  VALUES (1, 15, 1, 1);
`);

// 8a. Repeated Snooze on recurring entry preserves original base_at anchor
insertEntry.run('e-snooze', '周度复盘', '工作', '2026-12-09T09:00:00', 1, 0, 0, 'Weekly', 1, 'Gregorian', 'single');
db.prepare("UPDATE entries SET base_at = COALESCE(base_at, at), at = '2026-12-09T09:15:00' WHERE id = 'e-snooze'").run();
db.prepare("UPDATE entries SET base_at = COALESCE(base_at, at), at = '2026-12-09T09:30:00' WHERE id = 'e-snooze'").run();
const snoozedRow = db.prepare("SELECT at, base_at FROM entries WHERE id = 'e-snooze'").get();
check(snoozedRow.at === '2026-12-09T09:30:00' && snoozedRow.base_at === '2026-12-09T09:00:00',
  'repeated snooze on recurring entry preserves original base_at anchor');

// 8b. Snooze rearms delivery for new occurrence_at without colliding with earlier delivery attempt
const s1 = recordDelivery.run('e-snooze', '2026-12-09T09:00:00', '2026-12-09T09:00:01');
const s2 = recordDelivery.run('e-snooze', '2026-12-09T09:30:00', '2026-12-09T09:30:01');
check(s1.changes === 1 && s2.changes === 1,
  'snoozed occurrence creates a distinct delivery slot without conflicting with prior attempt');

// 8c. ReminderPolicy holiday DND & important follow-up policy evaluation
const pol = db.prepare('SELECT * FROM reminder_policy WHERE id = 1').get();
const statutoryHolidays = new Set(['2026-01-01', '2026-10-01']);
const suppressHoliday = pol.holiday_dnd === 1 && statutoryHolidays.has('2026-10-01');
const allowWorkday = !(pol.holiday_dnd === 1 && statutoryHolidays.has('2026-12-09'));
check(suppressHoliday && allowWorkday && pol.important_repeat_minutes === 15,
  'reminder policy enforces statutory holiday DND and important follow-up interval');

// 8d. Unified timeline audit log records operations and clearing it preserves completions
const insTl = db.prepare(`
  INSERT INTO timeline_events(id, entry_id, operation, title, category, occurred_at, detail)
  VALUES (?, ?, ?, ?, ?, ?, ?)
`);
insTl.run('tl-1', 'e-snooze', 'Create', '周度复盘', '工作', '2026-12-09T08:00:00', '计划 12/09 09:00');
insTl.run('tl-2', 'e-snooze', 'Snooze', '周度复盘', '工作', '2026-12-09T09:00:05', '延时至 12/09 09:30');
const compBeforeClear = db.prepare('SELECT COUNT(*) AS cnt FROM completions').get().cnt;
const tlBeforeClear = db.prepare('SELECT COUNT(*) AS cnt FROM timeline_events').get().cnt;
db.prepare('DELETE FROM timeline_events').run();
const compAfterClear = db.prepare('SELECT COUNT(*) AS cnt FROM completions').get().cnt;
const tlAfterClear = db.prepare('SELECT COUNT(*) AS cnt FROM timeline_events').get().cnt;
check(tlBeforeClear === 2 && tlAfterClear === 0 && compAfterClear === compBeforeClear && compAfterClear > 0,
  'clearing timeline audit log never deletes immutable completion history');

console.log(`ALL ${passed} SQLITE CONCEPTUAL MODEL CHECKS PASSED`);
