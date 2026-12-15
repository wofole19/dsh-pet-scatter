// End-to-end test for the native PetScatter helper (run with plain Node.js).
import { spawn, execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readFileSync, rmSync } from 'node:fs';
import dgram from 'node:dgram';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..');
const work = path.join(os.tmpdir(), 'dsh-pet-scatter-test');
mkdirSync(work, { recursive: true });
const helper = path.join(work, 'PetScatter.exe');
const probeExe = path.join(work, 'IconProbe.exe');
copyFileSync(path.join(root, 'native', 'PetScatter.exe'), helper);
if (!existsSync(path.join(here, 'IconProbe.exe'))) {
  execFileSync('C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe', [
    '/nologo', '/platform:x64', '/target:exe', `/out:${path.join(here, 'IconProbe.exe')}`, path.join(here, 'IconProbe.cs'),
  ], { stdio: 'inherit' });
}
copyFileSync(path.join(here, 'IconProbe.exe'), probeExe);
const stateFile = path.join(work, 'originals.txt');

function probe() {
  const out = execFileSync(probeExe, { encoding: 'utf8' });
  const lines = out.trim().split(/\r?\n/);
  const meta = {};
  const icons = [];
  for (const line of lines) {
    if (line.startsWith('icon=')) {
      const [i, x, y] = line.slice(5).split(',').map(Number);
      icons.push({ i, x, y });
    } else if (line.includes('=')) {
      const idx = line.indexOf('=');
      meta[line.slice(0, idx)] = line.slice(idx + 1);
    }
  }
  return { meta, icons };
}

const baseline = probe();
console.log('baseline:', baseline.meta.count, 'snap', baseline.meta.snap, 'autoarrange', baseline.meta.autoarrange);

const TEST_PORT = 47839;
const child = spawn(helper, ['--state', stateFile, '--port', String(TEST_PORT)], { stdio: ['pipe', 'pipe', 'pipe'] });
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
    try { obj = JSON.parse(line); } catch { console.log('raw:', line); continue; }
    const w = waiters.shift();
    if (w) w(obj); else console.log('event:', JSON.stringify(obj));
  }
});
child.stderr.on('data', (c) => process.stderr.write('[helper-err] ' + c.toString('utf8')));
child.on('exit', (code) => console.log('helper exited', code));

function expectLine(timeoutMs = 4000) {
  return new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('timeout waiting for helper output')), timeoutMs);
    waiters.push((obj) => { clearTimeout(timer); resolve(obj); });
  });
}
function send(cmd) {
  child.stdin.write(JSON.stringify({ cmd }) + '\n');
  return expectLine();
}

const udp = dgram.createSocket('udp4');
function petPacket(x, y) {
  const w = 170, h = 200;
  const payload = JSON.stringify({
    t: 'pets', ts: Date.now(),
    pets: { test: { x: x - w / 2, y: y - h / 2, size: 462, bottomPad: 20, vx: 0, vy: 0,
      hit: { l: x - w / 2, t: y - h / 2, r: x + w / 2, b: y + h / 2 } } },
  });
  udp.send(payload, TEST_PORT, '127.0.0.1');
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

await expectLine(4000);
console.log('ready');
await sleep(1300);
let idle = await send('status');
console.log('idle ->', JSON.stringify(idle));

// 1. enable
let st = await send('enable');
console.log('enable ->', JSON.stringify(st));
if (!st.active) throw new Error('helper did not activate');
if (!existsSync(stateFile)) throw new Error('state file was not written');

// 2. sweep a synthetic pet over the first two columns of icons
for (let step = 0; step <= 160; step++) {
  const t = step / 160;
  const x = 20 + 1450 * t;
  petPacket(x, 120 + Math.sin(t * Math.PI * 2) * 70);
  await sleep(16);
}
st = await send('status');
console.log('after sweep ->', JSON.stringify(st));
const scattered = probe();
let moved = 0;
for (const icon of scattered.icons) {
  const b = baseline.icons.find((b) => b.i === icon.i);
  if (b && (Math.abs(b.x - icon.x) > 3 || Math.abs(b.y - icon.y) > 3)) moved++;
}
console.log('visually moved icons:', moved, '(helper reports', st.movedCount + ')', 'snap', scattered.meta.snap);

// 3. let icons settle, then one-click restore
await sleep(1600);
st = await send('restore');
console.log('restore ->', JSON.stringify(st));
await sleep(400);
const restored = probe();
let wrong = 0;
for (const icon of restored.icons) {
  const b = baseline.icons.find((b) => b.i === icon.i);
  if (b && (b.x !== icon.x || b.y !== icon.y)) { wrong++; if (wrong <= 5) console.log('not restored', icon.i, b.x + ',' + b.y, '->', icon.x + ',' + icon.y); }
}
console.log('restored mismatches:', wrong, 'active:', st.active);

// 4. scatter again then disable; view flags must be restored too
for (let step = 0; step <= 90; step++) {
  const t = step / 90;
  petPacket(20 + 900 * t, 180);
  await sleep(16);
}
st = await send('disable');
console.log('disable ->', JSON.stringify(st));
await sleep(400);
const finalState = probe();
let wrong2 = 0;
for (const icon of finalState.icons) {
  const b = baseline.icons.find((b) => b.i === icon.i);
  if (b && (b.x !== icon.x || b.y !== icon.y)) wrong2++;
}
console.log('final mismatches:', wrong2, 'snap', finalState.meta.snap, 'autoarrange', finalState.meta.autoarrange, 'stateExists', existsSync(stateFile));

child.stdin.write(JSON.stringify({ cmd: 'exit' }) + '\n');
await sleep(500);
udp.close();
child.kill();
console.log('done');
