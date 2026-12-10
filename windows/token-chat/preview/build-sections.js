// Builds sections.jsonl for `TokenChat.App --preview`: asks.jsonl with its reply swapped for one that has every
// coloured section (You do with reply chips, Ticker, a warning, Done, Basis) and file paths for the path chips.
// Run: node preview/build-sections.js
const fs = require('fs'), path = require('path');

const reply = [
  '**Step 3 built; the desktop shows sections as cards.**',
  '',
  '**You do**',
  '1. Commit the readability files when happy',
  '2. Restart TokenChat to load the build',
  '',
  '**Ticker**',
  '- -19 step 3 · -18 waiting in tab ba',
  '',
  '**Blocked**',
  'The -18 hunks in `C:/Users/gabri/Documents/claude-token-tools/windows/token-chat/src/TokenChat.App/MainWindow.xaml.cs` wait on their own commit.',
  '',
  'Path in prose: ~/.claude/checkpoints/claude-token-tools.chat-readability.md stays one chip.',
  '',
  '**Done**',
  '- [x] `windows/token-chat/src/TokenChat.Core/Transcript/ReplyBlocks.cs:15` — parser',
  '- [ ] `C:/Users/gabri/Documents/claude-token-tools/windows/token-chat/src/TokenChat.App/ReplyShape.cs:60` — path chips',
  '',
  '**Basis**',
  '- confirmed by `dotnet test`: 442/442',
  '- assumed: scroll speed on long chats',
].join('\n');

const src = path.join(__dirname, 'asks.jsonl');
let swapped = 0;
const out = fs.readFileSync(src, 'utf8').split(/\r?\n/).filter(Boolean).map(l => {
  const o = JSON.parse(l);
  const d = o.event && o.event.delta;
  if (d && d.type === 'text_delta') { d.text = reply; swapped++; }
  for (const c of (o.message && Array.isArray(o.message.content) ? o.message.content : []))
    if (c.type === 'text') { c.text = reply; swapped++; }
  return JSON.stringify(o);
});
if (swapped === 0) throw new Error('asks.jsonl has no reply text to swap');
fs.writeFileSync(path.join(__dirname, 'sections.jsonl'), out.join('\n') + '\n');
console.log(`sections.jsonl: ${swapped} text blocks swapped`);
