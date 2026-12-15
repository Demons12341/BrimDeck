// Trial for issue #559: draws every emoji of the picker with Segoe UI Emoji in headless Edge (Chromium's own COLRv1 drawing),
// cuts each picture to its ink and packs them into src/BrimDeck/Assets/EmojiPng.bin, which BrimDeck embeds.
//   node scripts/emoji-png/export.mjs <scratch folder>
// File: "BDEP", int32 font size, int32 count, then per emoji: uint16 UTF-8 length, the text, int32 PNG length, the PNG.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const scratch = resolve(process.argv[2] ?? join(root, 'artifacts', 'tmp', 'emoji-png'));
mkdirSync(scratch, { recursive: true });
const FONT = 64, SIDE = 192;

const data = JSON.parse(readFileSync(join(root, 'src/BrimDeck.Core/Picker/PickerData.json'), 'utf8'));
const texts = [...new Set(data.emoji.flatMap(group => group.items.map(item => item[0])))];

const page = `<!DOCTYPE html><meta charset="utf-8"><body><pre id="out"></pre><script>
const texts = ${JSON.stringify(texts)};
const c = document.createElement('canvas'); c.width = c.height = ${SIDE};
const x = c.getContext('2d', { willReadFrequently: true });
const cut = document.createElement('canvas'); const y = cut.getContext('2d');
const lines = [];
for (const t of texts) {
  x.clearRect(0, 0, ${SIDE}, ${SIDE});
  x.font = '${FONT}px "Segoe UI Emoji"'; x.textAlign = 'center'; x.textBaseline = 'middle'; x.fillStyle = '#fff';
  x.fillText(t, ${SIDE / 2}, ${SIDE / 2});
  const d = x.getImageData(0, 0, ${SIDE}, ${SIDE}).data;
  let l = ${SIDE}, tp = ${SIDE}, r = -1, b = -1;
  for (let j = 0; j < ${SIDE}; j++) for (let i = 0; i < ${SIDE}; i++) if (d[(j * ${SIDE} + i) * 4 + 3]) { if (i < l) l = i; if (i > r) r = i; if (j < tp) tp = j; if (j > b) b = j; }
  if (r < 0) { lines.push(encodeURIComponent(t) + '\\t'); continue; }
  cut.width = r - l + 1; cut.height = b - tp + 1;
  y.clearRect(0, 0, cut.width, cut.height);
  y.drawImage(c, l, tp, cut.width, cut.height, 0, 0, cut.width, cut.height);
  lines.push(encodeURIComponent(t) + '\\t' + cut.toDataURL('image/png').slice(22));
}
document.getElementById('out').textContent = lines.join('\\n');
</script>`;
const html = join(scratch, 'page.html');
writeFileSync(html, page, 'utf8');

const edge = ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Google/Chrome/Application/chrome.exe'].find(existsSync);
const started = Date.now();
const dom = execFileSync(edge, ['--headless=new', '--disable-gpu', '--no-first-run', `--user-data-dir=${join(scratch, 'profile')}`,
  '--virtual-time-budget=60000', '--dump-dom', pathToFileURL(html).href], { maxBuffer: 1 << 28, encoding: 'utf8' });
const text = dom.slice(dom.indexOf('<pre id="out">') + 14, dom.indexOf('</pre>'));
const rows = text.split('\n').filter(Boolean).map(line => { const [t, png] = line.split('\t'); return [decodeURIComponent(t), png ? Buffer.from(png, 'base64') : null]; });
if (rows.length !== texts.length) throw new Error(`got ${rows.length} of ${texts.length}`);

const parts = [];
const head = Buffer.alloc(12); head.write('BDEP', 0, 'ascii'); head.writeInt32LE(FONT, 4);
let count = 0;
for (const [t, png] of rows) {
  if (!png) continue;
  const name = Buffer.from(t, 'utf8'), n = Buffer.alloc(2), p = Buffer.alloc(4);
  n.writeUInt16LE(name.length); p.writeInt32LE(png.length);
  parts.push(n, name, p, png); count++;
}
head.writeInt32LE(count, 8);
const out = Buffer.concat([head, ...parts]);
mkdirSync(join(root, 'src/BrimDeck/Assets'), { recursive: true });
writeFileSync(join(root, 'src/BrimDeck/Assets/EmojiPng.bin'), out);
console.log(`${count} of ${texts.length} emoji, ${(out.length / 1024 / 1024).toFixed(2)} MB, ${((Date.now() - started) / 1000).toFixed(1)} s in the browser`);
