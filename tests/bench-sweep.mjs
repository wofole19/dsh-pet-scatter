// Benchmark: drive the native helper with a synthetic pet sweep (port 47839).
import { spawn, execFileSync } from 'node:child_process';
import { copyFileSync, mkdirSync, rmSync } from 'node:fs';
import dgram from 'node:dgram';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..');
const work = path.join(os.tmpdir(), 'dsh-pet-scatter-bench');
mkdirSync(work, { recursive: true });
const helper = path.join(work, 'PetScatter.exe');
copyFileSync(path.join(root, 'native', 'PetScatter.exe'), helper);
const stateFile = path.join(work, 'originals.txt');
rmSync(stateFile, { force: true });
const PORT = 47839;

const child = spawn(helper, ['--state', stateFile, '--port', String(PORT)], { stdio: ['pipe', 'pipe', 'pipe'] });
let buffer = '';
const waiters = [];
child.stdout.on('data', (chunk) => {
  buffer += chunk.toString('utf8');
  let idx;
  while ((idx = buffer.indexOf('\n')) >= 0) {
    const line = buffer.slice(0, idx).trim();
    buffer = buffer.slice(idx + 1);
    if (!line) continue;
    let obj;
    try { obj = JSON.parse(line); } catch { continue; }
    const w = waiters.shift();
    if (w) w(obj); else console.log('event:', line);
  }
});
child.stderr.on('data', (c) => process.stderr.write('[helper-err] ' + c.toString('utf8')));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
function expectLine(ms = 4000) {
  return new Promise((resolve, reject) => {
    const t = setTimeout(() => reject(new Error('timeout')), ms);
    waiters.push((o) => { clearTimeout(t); resolve(o); });
  });
}
function send(cmd) {
  child.stdin.write(JSON.stringify({ cmd }) + '\n');
  return expectLine();
}
const udp = dgram.createSocket('udp4');
function petPacket(x, y) {
  const w = 170, h = 200;
  const payload = JSON.stringify({ t: 'pets', ts: Date.now(), pets: { test: { size: 462, bottomPad: 20, hit: { l: x - w / 2, t: y - h / 2, r: x + w / 2, b: y + h / 2 } } } });
  udp.send(payload, PORT, '127.0.0.1');
}

await expectLine(4000);
await sleep(300);
console.log('enable:', JSON.stringify(await send('enable')));
console.log('sweep-start ' + Date.now());
for (let i = 0; i <= 130; i++) {
  const t = i / 130;
  petPacket(80 + 600 * t, 80 + 1250 * t);
  if (i === 60 || i === 115) {
    console.log('during ' + i + ': ' + JSON.stringify(await send('status')));
  }
  await sleep(14);
}
console.log('sweep-end ' + Date.now());
console.log('mid:', JSON.stringify(await send('status')));
await sleep(1400);
console.log('restore:', JSON.stringify(await send('restore')));
await sleep(200);
console.log('disable:', JSON.stringify(await send('disable')));
child.stdin.write(JSON.stringify({ cmd: 'exit' }) + '\n');
await sleep(300);
udp.close();
child.kill();
