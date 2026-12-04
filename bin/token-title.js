#!/usr/bin/env node
// The human title the user sees for a session in TokenChat, for agents.
//
//   node token-title.js <ListAgents name | sid | sid prefix>   -> "Project · Title"
//   node token-title.js --all                                   -> name <TAB> sid8 <TAB> Project · Title, one per open tab
//
// ListAgents names (managerinstance-8a) are the CLI's: they change on every handoff or reload and the user never
// sees them. Write this title in anything the user reads; keep the ListAgents name only as a SendMessage address.
// Source: ~/.claude/session-titles.tsv, rewritten by TokenChat whenever a tab's title changes (SessionTitle.cs).
// A ListAgents name may carry a " [ref]" suffix; it is ignored. Exit 1 when nothing matches.
'use strict';
const fs = require('fs');
const path = require('path');
const os = require('os');

const file = process.env.SESSION_TITLES || path.join(os.homedir(), '.claude', 'session-titles.tsv');

function rows() {
  let text = '';
  try { text = fs.readFileSync(file, 'utf8'); } catch { return []; }
  return text.split(/\r?\n/).filter(l => l && !l.startsWith('#')).map(l => {
    const [sid = '', name = '', project = '', title = ''] = l.split('\t');
    return { sid, name, project, title };
  }).filter(r => r.sid && r.title);
}

const show = r => (r.project ? r.project + ' · ' : '') + r.title;

const arg = (process.argv[2] || '').replace(/\s*\[[^\]]*\]\s*$/, '').trim();
if (!arg || arg === '-h' || arg === '--help') {
  console.log('usage: token-title.js <ListAgents name | sid> | --all');
  process.exit(arg ? 0 : 2);
}
const all = rows();
if (arg === '--all') {
  if (!all.length) { console.error(`no titles in ${file} (is TokenChat running?)`); process.exit(1); }
  for (const r of all) console.log(`${r.name || '-'}\t${r.sid.slice(0, 8)}\t${show(r)}`);
  process.exit(0);
}
const key = arg.toLowerCase();
const hit = all.find(r => r.name.toLowerCase() === key)
  || (key.length >= 6 ? all.find(r => r.sid.toLowerCase().startsWith(key)) : undefined);
if (!hit) { console.error(`no title for ${arg} in ${file}`); process.exit(1); }
console.log(show(hit));
