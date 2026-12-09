import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { DatabaseSync } from 'node:sqlite';

function decodeXml(str) {
  if (str == null) return '';
  return str
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'")
    .replace(/&#x([0-9a-fA-F]+);/g, (_, hex) => String.fromCodePoint(parseInt(hex, 16)))
    .replace(/&#(\d+);/g, (_, dec) => String.fromCodePoint(parseInt(dec, 10)))
    .replace(/&amp;/g, '&');
}

function encodeXml(str) {
  if (str == null) return '';
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;');
}

function extractTag(block, tag) {
  const m = new RegExp(`<${tag}(?:\\s[^>]*)?>([\\s\\S]*?)</${tag}>`).exec(block);
  return m ? decodeXml(m[1]) : null;
}

function extractRawBlock(block, tag) {
  const m = new RegExp(`<${tag}(?:\\s[^>]*)?>([\\s\\S]*?)</${tag}>`).exec(block);
  return m ? m[1] : null;
}

function extractAllBlocks(xml, tag) {
  const re = new RegExp(`<${tag}(?:\\s[^>]*)?>([\\s\\S]*?)</${tag}>`, 'g');
  const results = [];
  let match;
  while ((match = re.exec(xml)) !== null) results.push(match[1]);
  return results;
}

function parseBool(v) {
  return String(v).toLowerCase() === 'true';
}

function isMinDate(v) {
  return !v || v.startsWith('0001-01-01');
}

export function parseAgendaXml(xmlText) {
  const isLegacy = /<ArrayOfEntry\b/.test(xmlText);
  const isBook = /<AgendaBook\b/.test(xmlText);
  if (!isLegacy && !isBook) throw new Error('Unrecognized XML root: expected AgendaBook or ArrayOfEntry');

  const entriesBlock = isLegacy ? xmlText : (extractRawBlock(xmlText, 'Entries') || '');
  const completionsBlock = isLegacy ? '' : (extractRawBlock(xmlText, 'Completions') || '');
  const timelineBlock = isLegacy ? '' : (extractRawBlock(xmlText, 'Timeline') || '');

  const entries = extractAllBlocks(entriesBlock, 'Entry').map(block => {
    const recBlock = extractRawBlock(block, 'Recurrence');
    const recurrence = recBlock ? {
      frequency: extractTag(recBlock, 'Frequency') || 'None',
      interval: Number(extractTag(recBlock, 'Interval') || 1),
      anchorDay: Number(extractTag(recBlock, 'AnchorDay') || 0),
      calendar: extractTag(recBlock, 'Calendar') || 'Gregorian'
    } : null;

    const assignBlock = extractRawBlock(block, 'Assignment');
    let assignment = null;
    if (assignBlock) {
      const mode = extractTag(assignBlock, 'Mode') || 'Single';
      const members = extractAllBlocks(assignBlock, 'MemberProgress').map(mb => ({
        memberId: extractTag(mb, 'MemberId') || '',
        completed: parseBool(extractTag(mb, 'Completed')),
        completedAt: extractTag(mb, 'CompletedAt') || '0001-01-01T00:00:00'
      })).filter(m => m.memberId);
      if (mode !== 'Single' && members.length > 0) assignment = { mode, members };
    }

    return {
      id: extractTag(block, 'Id') || '',
      title: extractTag(block, 'Title') || '',
      category: (extractTag(block, 'Category') || '默认').trim() || '默认',
      at: extractTag(block, 'At') || '0001-01-01T00:00:00',
      baseAt: extractTag(block, 'BaseAt') || '0001-01-01T00:00:00',
      reminder: parseBool(extractTag(block, 'Reminder')),
      important: parseBool(extractTag(block, 'Important')),
      colorTag: (extractTag(block, 'ColorTag') || '').trim().toLowerCase(),
      completed: parseBool(extractTag(block, 'Completed')),
      notified: parseBool(extractTag(block, 'Notified')),
      unscheduled: parseBool(extractTag(block, 'Unscheduled')),
      recurrence: recurrence && recurrence.frequency !== 'None' ? recurrence : null,
      assignment
    };
  });

  const completions = extractAllBlocks(completionsBlock, 'CompletionRecord').map(block => ({
    id: extractTag(block, 'Id') || '',
    entryId: extractTag(block, 'EntryId') || '',
    title: extractTag(block, 'Title') || '',
    category: (extractTag(block, 'Category') || '默认').trim() || '默认',
    scheduledAt: extractTag(block, 'ScheduledAt') || '0001-01-01T00:00:00',
    seriesSlotAt: extractTag(block, 'SeriesSlotAt') || '0001-01-01T00:00:00',
    wasOverridden: parseBool(extractTag(block, 'WasOverridden')),
    completedAt: extractTag(block, 'CompletedAt') || '0001-01-01T00:00:00',
    advancedToAt: extractTag(block, 'AdvancedToAt') || '0001-01-01T00:00:00',
    previousNotified: parseBool(extractTag(block, 'PreviousNotified')),
    completedBy: extractTag(block, 'CompletedBy') || null
  }));

  const timeline = extractAllBlocks(timelineBlock, 'TimelineEvent').map(block => ({
    id: extractTag(block, 'Id') || '',
    entryId: extractTag(block, 'EntryId') || '',
    operation: extractTag(block, 'Operation') || 'Create',
    title: extractTag(block, 'Title') || '',
    category: (extractTag(block, 'Category') || '默认').trim() || '默认',
    occurredAt: extractTag(block, 'OccurredAt') || '0001-01-01T00:00:00',
    detail: extractTag(block, 'Detail') || ''
  }));

  return { version: 4, entries, completions, timeline };
}

function initSchema(db) {
  db.exec(`
    PRAGMA foreign_keys = ON;
    CREATE TABLE IF NOT EXISTS categories (
      name TEXT PRIMARY KEY
    );
    CREATE TABLE IF NOT EXISTS entries (
      id TEXT PRIMARY KEY,
      title TEXT NOT NULL,
      category TEXT NOT NULL REFERENCES categories(name),
      at TEXT NOT NULL,
      base_at TEXT NOT NULL,
      reminder INTEGER NOT NULL,
      important INTEGER NOT NULL DEFAULT 0,
      color_tag TEXT NOT NULL DEFAULT '',
      completed INTEGER NOT NULL,
      notified INTEGER NOT NULL,
      unscheduled INTEGER NOT NULL,
      recurrence_frequency TEXT,
      recurrence_interval INTEGER,
      recurrence_anchor_day INTEGER,
      recurrence_calendar TEXT,
      team_mode TEXT
    );
    CREATE TABLE IF NOT EXISTS team_assignments (
      entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,
      member_id TEXT NOT NULL,
      sort_order INTEGER NOT NULL,
      completed INTEGER NOT NULL,
      completed_at TEXT NOT NULL,
      PRIMARY KEY (entry_id, member_id)
    );
    CREATE TABLE IF NOT EXISTS completions (
      id TEXT PRIMARY KEY,
      entry_id TEXT NOT NULL,
      title TEXT NOT NULL,
      category TEXT NOT NULL,
      scheduled_at TEXT NOT NULL,
      series_slot_at TEXT NOT NULL,
      was_overridden INTEGER NOT NULL,
      completed_at TEXT NOT NULL,
      advanced_to_at TEXT NOT NULL,
      previous_notified INTEGER NOT NULL,
      completed_by TEXT
    );
    CREATE TABLE IF NOT EXISTS timeline_events (
      id TEXT PRIMARY KEY,
      entry_id TEXT NOT NULL,
      operation TEXT NOT NULL,
      title TEXT NOT NULL,
      category TEXT NOT NULL,
      occurred_at TEXT NOT NULL,
      detail TEXT NOT NULL
    );
  `);
}

export function writeBookToSqlite(book, dbPath) {
  if (fs.existsSync(dbPath)) fs.unlinkSync(dbPath);
  const db = new DatabaseSync(dbPath);
  try {
    initSchema(db);
    db.exec('BEGIN');
    const insCat = db.prepare('INSERT OR IGNORE INTO categories(name) VALUES (?)');
    const insEntry = db.prepare(`
      INSERT INTO entries(id, title, category, at, base_at, reminder, important, color_tag, completed, notified, unscheduled,
        recurrence_frequency, recurrence_interval, recurrence_anchor_day, recurrence_calendar, team_mode)
      VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
    `);
    const insMember = db.prepare(`
      INSERT INTO team_assignments(entry_id, member_id, sort_order, completed, completed_at)
      VALUES (?, ?, ?, ?, ?)
    `);
    const insComp = db.prepare(`
      INSERT INTO completions(id, entry_id, title, category, scheduled_at, series_slot_at,
        was_overridden, completed_at, advanced_to_at, previous_notified, completed_by)
      VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
    `);
    const insTimeline = db.prepare(`
      INSERT INTO timeline_events(id, entry_id, operation, title, category, occurred_at, detail)
      VALUES (?, ?, ?, ?, ?, ?, ?)
    `);

    insCat.run('默认');
    for (const e of book.entries) {
      insCat.run(e.category);
      insEntry.run(
        e.id, e.title, e.category, e.at, e.baseAt,
        e.reminder ? 1 : 0, e.important ? 1 : 0, e.colorTag || '',
        e.completed ? 1 : 0, e.notified ? 1 : 0, e.unscheduled ? 1 : 0,
        e.recurrence ? e.recurrence.frequency : null,
        e.recurrence ? e.recurrence.interval : null,
        e.recurrence ? e.recurrence.anchorDay : null,
        e.recurrence ? e.recurrence.calendar : null,
        e.assignment ? e.assignment.mode : null
      );
      if (e.assignment) {
        e.assignment.members.forEach((m, idx) => {
          insMember.run(e.id, m.memberId, idx, m.completed ? 1 : 0, m.completedAt);
        });
      }
    }
    for (const c of book.completions) {
      insComp.run(
        c.id, c.entryId, c.title, c.category, c.scheduledAt, c.seriesSlotAt,
        c.wasOverridden ? 1 : 0, c.completedAt, c.advancedToAt, c.previousNotified ? 1 : 0,
        c.completedBy
      );
    }
    for (const t of (book.timeline || [])) {
      insTimeline.run(
        t.id, t.entryId, t.operation, t.title, t.category, t.occurredAt, t.detail || ''
      );
    }
    db.exec('COMMIT');
  } finally {
    db.close();
  }
}

export function readBookFromSqlite(dbPath) {
  const db = new DatabaseSync(dbPath, { readOnly: true });
  try {
    const entryRows = db.prepare('SELECT * FROM entries').all();
    const memberStmt = db.prepare('SELECT member_id, completed, completed_at FROM team_assignments WHERE entry_id = ? ORDER BY sort_order');
    const entries = entryRows.map(r => {
      const members = memberStmt.all(r.id).map(m => ({
        memberId: m.member_id,
        completed: m.completed === 1,
        completedAt: m.completed_at
      }));
      return {
        id: r.id,
        title: r.title,
        category: r.category,
        at: r.at,
        baseAt: r.base_at,
        reminder: r.reminder === 1,
        important: r.important === 1,
        colorTag: r.color_tag || '',
        completed: r.completed === 1,
        notified: r.notified === 1,
        unscheduled: r.unscheduled === 1,
        recurrence: r.recurrence_frequency ? {
          frequency: r.recurrence_frequency,
          interval: r.recurrence_interval,
          anchorDay: r.recurrence_anchor_day,
          calendar: r.recurrence_calendar
        } : null,
        assignment: r.team_mode && members.length > 0 ? { mode: r.team_mode, members } : null
      };
    });
    const completions = db.prepare('SELECT * FROM completions').all().map(c => ({
      id: c.id,
      entryId: c.entry_id,
      title: c.title,
      category: c.category,
      scheduledAt: c.scheduled_at,
      seriesSlotAt: c.series_slot_at,
      wasOverridden: c.was_overridden === 1,
      completedAt: c.completed_at,
      advancedToAt: c.advanced_to_at,
      previousNotified: c.previous_notified === 1,
      completedBy: c.completed_by
    }));
    const hasTimeline = db.prepare("SELECT name FROM sqlite_master WHERE type='table' AND name='timeline_events'").get();
    const timeline = hasTimeline ? db.prepare('SELECT * FROM timeline_events').all().map(t => ({
      id: t.id,
      entryId: t.entry_id,
      operation: t.operation,
      title: t.title,
      category: t.category,
      occurredAt: t.occurred_at,
      detail: t.detail || ''
    })) : [];
    return { version: 4, entries, completions, timeline };
  } finally {
    db.close();
  }
}

export function serializeAgendaXml(book) {
  const lines = ['<?xml version="1.0" encoding="utf-8"?>', '<AgendaBook>', `  <Version>${book.version}</Version>`, '  <Entries>'];
  for (const e of book.entries) {
    lines.push('    <Entry>');
    lines.push(`      <Id>${encodeXml(e.id)}</Id>`);
    lines.push(`      <Title>${encodeXml(e.title)}</Title>`);
    lines.push(`      <Category>${encodeXml(e.category)}</Category>`);
    lines.push(`      <At>${encodeXml(e.at)}</At>`);
    lines.push(`      <BaseAt>${encodeXml(e.baseAt)}</BaseAt>`);
    lines.push(`      <Reminder>${e.reminder ? 'true' : 'false'}</Reminder>`);
    if (e.important) lines.push('      <Important>true</Important>');
    if (e.colorTag) lines.push(`      <ColorTag>${encodeXml(e.colorTag)}</ColorTag>`);
    lines.push(`      <Completed>${e.completed ? 'true' : 'false'}</Completed>`);
    lines.push(`      <Notified>${e.notified ? 'true' : 'false'}</Notified>`);
    lines.push(`      <Unscheduled>${e.unscheduled ? 'true' : 'false'}</Unscheduled>`);
    if (e.recurrence) {
      lines.push('      <Recurrence>');
      lines.push(`        <Frequency>${encodeXml(e.recurrence.frequency)}</Frequency>`);
      lines.push(`        <Interval>${e.recurrence.interval}</Interval>`);
      lines.push(`        <AnchorDay>${e.recurrence.anchorDay}</AnchorDay>`);
      lines.push(`        <Calendar>${encodeXml(e.recurrence.calendar)}</Calendar>`);
      lines.push('      </Recurrence>');
    }
    if (e.assignment) {
      lines.push('      <Assignment>');
      lines.push(`        <Mode>${encodeXml(e.assignment.mode)}</Mode>`);
      lines.push('        <Members>');
      for (const m of e.assignment.members) {
        lines.push('          <MemberProgress>');
        lines.push(`            <MemberId>${encodeXml(m.memberId)}</MemberId>`);
        lines.push(`            <Completed>${m.completed ? 'true' : 'false'}</Completed>`);
        lines.push(`            <CompletedAt>${encodeXml(m.completedAt)}</CompletedAt>`);
        lines.push('          </MemberProgress>');
      }
      lines.push('        </Members>');
      lines.push('      </Assignment>');
    }
    lines.push('    </Entry>');
  }
  lines.push('  </Entries>');
  lines.push('  <Completions>');
  for (const c of book.completions) {
    lines.push('    <CompletionRecord>');
    lines.push(`      <Id>${encodeXml(c.id)}</Id>`);
    lines.push(`      <EntryId>${encodeXml(c.entryId)}</EntryId>`);
    lines.push(`      <Title>${encodeXml(c.title)}</Title>`);
    lines.push(`      <Category>${encodeXml(c.category)}</Category>`);
    lines.push(`      <ScheduledAt>${encodeXml(c.scheduledAt)}</ScheduledAt>`);
    lines.push(`      <SeriesSlotAt>${encodeXml(c.seriesSlotAt)}</SeriesSlotAt>`);
    lines.push(`      <WasOverridden>${c.wasOverridden ? 'true' : 'false'}</WasOverridden>`);
    lines.push(`      <CompletedAt>${encodeXml(c.completedAt)}</CompletedAt>`);
    lines.push(`      <AdvancedToAt>${encodeXml(c.advancedToAt)}</AdvancedToAt>`);
    lines.push(`      <PreviousNotified>${c.previousNotified ? 'true' : 'false'}</PreviousNotified>`);
    if (c.completedBy) lines.push(`      <CompletedBy>${encodeXml(c.completedBy)}</CompletedBy>`);
    lines.push('    </CompletionRecord>');
  }
  lines.push('  </Completions>');
  lines.push('  <Timeline>');
  for (const t of (book.timeline || [])) {
    lines.push('    <TimelineEvent>');
    lines.push(`      <Id>${encodeXml(t.id)}</Id>`);
    lines.push(`      <EntryId>${encodeXml(t.entryId)}</EntryId>`);
    lines.push(`      <Operation>${encodeXml(t.operation)}</Operation>`);
    lines.push(`      <Title>${encodeXml(t.title)}</Title>`);
    lines.push(`      <Category>${encodeXml(t.category)}</Category>`);
    lines.push(`      <OccurredAt>${encodeXml(t.occurredAt)}</OccurredAt>`);
    lines.push(`      <Detail>${encodeXml(t.detail || '')}</Detail>`);
    lines.push('    </TimelineEvent>');
  }
  lines.push('  </Timeline>');
  lines.push('</AgendaBook>');
  return lines.join('\n') + '\n';
}

const isCli = process.argv[1] && path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));
if (isCli) {
  const [cmd, input, output] = process.argv.slice(2);
  if (cmd === 'xml-to-sqlite' && input && output) {
    const book = parseAgendaXml(fs.readFileSync(input, 'utf8'));
    writeBookToSqlite(book, output);
    console.log(`Migrated ${book.entries.length} entries and ${book.completions.length} completions -> ${output}`);
  } else if (cmd === 'sqlite-to-xml' && input && output) {
    const book = readBookFromSqlite(input);
    fs.writeFileSync(output, serializeAgendaXml(book), 'utf8');
    console.log(`Exported ${book.entries.length} entries and ${book.completions.length} completions -> ${output}`);
  } else if (cmd === 'roundtrip' && input && output) {
    const tmpDb = path.join(os.tmpdir(), `shixu-rt-${Date.now()}.db`);
    try {
      const book = parseAgendaXml(fs.readFileSync(input, 'utf8'));
      writeBookToSqlite(book, tmpDb);
      const reloaded = readBookFromSqlite(tmpDb);
      fs.writeFileSync(output, serializeAgendaXml(reloaded), 'utf8');
      console.log(`Round-tripped ${reloaded.entries.length} entries and ${reloaded.completions.length} completions via SQLite`);
    } finally {
      if (fs.existsSync(tmpDb)) fs.unlinkSync(tmpDb);
    }
  } else {
    console.error('Usage: node tools/migrate-xml-sqlite.mjs <xml-to-sqlite|sqlite-to-xml|roundtrip> <input> <output>');
    process.exit(1);
  }
}
