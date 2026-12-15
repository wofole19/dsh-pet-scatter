#!/usr/bin/env node
/**
 * Idempotently add the dsh-pet companion bridge to the installed dsh-pet helper.
 *
 *  - windows.js: publishes live pet hit boxes on UDP 127.0.0.1:47831 and
 *    receives eat / fart / reset commands on UDP 127.0.0.1:47832
 *  - preload.js: exposes onScatterCommand to the renderer
 *  - renderer.js: shows the eat/fart bubble, grows the belly and throws the pet
 *
 * Run after installing or upgrading dsh-pet, then restart DSH (or toggle the
 * dsh-pet plugin) so its desktop helper reloads.
 *
 *   node patch/apply-dsh-pet-bridge.mjs [path/to/electron-helper]
 */
import { readFileSync, writeFileSync, existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';

const dshHome = process.env.DSH_HOME || join(homedir(), '.dsh');
const profileDir = process.env.DSH_PROFILE_DIR || join(dshHome, 'profiles', process.env.DSH_PROFILE || 'desktop');
const arg = process.argv[2];
const helperDir = arg
  ? arg.endsWith('electron-helper')
    ? arg
    : join(arg, 'runtime', 'electron-helper')
  : join(profileDir, 'node_modules', 'dsh-pet', 'runtime', 'electron-helper');
const windowsPath = join(helperDir, 'main', 'windows.js');
const preloadPath = join(helperDir, 'preload.js');
const rendererPath = join(helperDir, 'renderer.js');
for (const file of [windowsPath, preloadPath, rendererPath]) {
  if (!existsSync(file)) {
    console.error('dsh-pet helper file not found: ' + file);
    process.exit(1);
  }
}

const headerAnchor =
  "const { TASKBAR_WATCHDOG_TICK_MS, shouldRunTaskbarWatchdog } = require('../taskbar-watchdog.js');\n";
const headerBlock = `
// dsh-pet-scatter-bridge: publish the live pet body boxes on loopback UDP so
// companion tools (such as the desktop-icon physics plugin) can react to the
// pet in real time. No listener means no effect; the pet itself is unchanged.
const dgram = require('node:dgram');
const SCATTER_BRIDGE_PORT = 47831;
let scatterBridgeSocket = null;
try {
  scatterBridgeSocket = dgram.createSocket('udp4');
  scatterBridgeSocket.on('error', () => {
    try {
      scatterBridgeSocket.close();
    } catch {
      /* already closed */
    }
    scatterBridgeSocket = null;
  });
  scatterBridgeSocket.unref?.();
} catch {
  scatterBridgeSocket = null;
}
`;

const timerAnchor = '  let petStateTimer = null;\n';
const timerBlock = `
  /** dsh-pet-scatter-bridge：外部伴生工具用的节流广播（与窗口内广播相互独立）。 */
  let scatterBridgeTimer = null;

  /** 把每只宠物的身体命中盒以屏幕物理像素发给本机 UDP 订阅者。 */
  function broadcastScatterBridge() {
    scatterBridgeTimer = null;
    if (!scatterBridgeSocket || petStates.size === 0) return;
    const pets = {};
    for (const [pid, s] of petStates) {
      const size = Number(s.size);
      if (!(size > 0)) continue;
      const bottomPad = Number(s.bottomPad) || 0;
      const h = (size * 9) / 16;
      pets[pid] = {
        x: s.x,
        y: s.y,
        size,
        bottomPad,
        vx: s.vx,
        vy: s.vy,
        hit: {
          l: s.x + (200 / 640) * size,
          t: s.y + bottomPad + (50 / 360) * h,
          r: s.x + (440 / 640) * size,
          b: s.y + bottomPad + (335 / 360) * h,
        },
      };
    }
    if (Object.keys(pets).length === 0) return;
    try {
      scatterBridgeSocket.send(
        Buffer.from(JSON.stringify({ t: 'pets', ts: Date.now(), pets })),
        SCATTER_BRIDGE_PORT,
        '127.0.0.1',
      );
    } catch {
      /* 订阅方不在：不影响桌宠 */
    }
  }

  // 静止时没有 set-bounds 更新，用心跳让新启动的订阅者也能拿到当前位置。
  const scatterBridgeHeartbeat = setInterval(() => {
    if (scatterBridgeTimer === null) broadcastScatterBridge();
  }, 400);
  scatterBridgeHeartbeat.unref?.();
`;

const setAnchor = '    petStates.set(petId, next);\n';
const setBlock = `    if (scatterBridgeTimer === null) {
      scatterBridgeTimer = setTimeout(broadcastScatterBridge, 16);
      scatterBridgeTimer.unref?.();
    }
`;

const heartbeatAnchor = `  // 静止时没有 set-bounds 更新，用心跳让新启动的订阅者也能拿到当前位置。
  const scatterBridgeHeartbeat = setInterval(() => {
    if (scatterBridgeTimer === null) broadcastScatterBridge();
  }, 400);
  scatterBridgeHeartbeat.unref?.();
`;
const controlBlock = `
  // dsh-pet-scatter-control: receive tiny loopback commands from the companion
  // desktop-icon plugin (eat / fart / belly reset) and hand them to the
  // renderer so the pet can show a bubble, grow its belly and fly around.
  let scatterControlSocket = null;
  try {
    scatterControlSocket = dgram.createSocket('udp4');
    scatterControlSocket.on('message', (msg) => {
      let cmd;
      try {
        cmd = JSON.parse(msg.toString());
      } catch {
        return;
      }
      if (!cmd || cmd.t !== 'scatter') return;
      const targets = cmd.pet ? [String(cmd.pet)] : [...windows.keys()];
      for (const id of targets) {
        const win = windows.get(id);
        if (win && !win.isDestroyed()) win.webContents.send('pet:scatter', cmd);
      }
    });
    scatterControlSocket.on('error', () => {
      try {
        scatterControlSocket.close();
      } catch {
        /* already closed */
      }
      scatterControlSocket = null;
    });
    scatterControlSocket.bind(47832, '127.0.0.1');
    scatterControlSocket.unref?.();
  } catch {
    scatterControlSocket = null;
  }
`;

const preloadMethod = `  // dsh-pet-scatter-control: eat / fart / belly-reset commands from the
  // companion desktop-icon plugin (delivered by the helper main process).
  onScatterCommand(cb) {
    ipcRenderer.on('pet:scatter', (e, cmd) => cb(cmd));
  },
`;

const rendererBlock = `
// dsh-pet-scatter-control: show "吃掉" bubbles, grow the belly and let the pet
// fly around when the companion desktop-icon plugin feeds it a desktop icon.
(() => {
  const STYLE_ID = 'dsh-pet-scatter-style';
  if (!document.getElementById(STYLE_ID)) {
    const style = document.createElement('style');
    style.id = STYLE_ID;
    style.textContent =
      'video.pet-video { transition: opacity 0.18s ease, scale 0.24s cubic-bezier(0.2, 0.8, 0.3, 1.15); }';
    document.head.appendChild(style);
  }
  const setBelly = (sprite, sx, sy) => {
    for (const el of [sprite.videoA, sprite.videoB]) {
      if (el) el.style.scale = String(sx) + ' ' + String(sy);
    }
  };
  const resetBelly = (sprite) => setBelly(sprite, 1, 1);
  // Never let Chromium navigate to (or open a new window for) a dropped desktop
  // shortcut/folder; the companion native helper detects that drop itself.
  // Image drops still reach dsh-pet's own hit-area drop handler.
  window.addEventListener('dragover', (e) => {
    try {
      const types = e.dataTransfer && e.dataTransfer.types ? Array.from(e.dataTransfer.types) : [];
      if (types.includes('Files')) e.preventDefault();
    } catch {
      /* ignore */
    }
  });
  window.addEventListener('drop', (e) => {
    try {
      if (e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files.length > 0) e.preventDefault();
    } catch {
      /* ignore */
    }
  });
  const say = (sprite, text, duration) => {
    if (typeof text !== 'string' || !text) return;
    try {
      sprite.showWhisper(text, '', '', Number.isFinite(duration) ? duration : 1700, false);
    } catch (error) {
      console.warn('[dsh-pet-scatter] showWhisper failed', error);
    }
  };
  if (window.petBridge && typeof window.petBridge.onScatterCommand === 'function') {
    window.petBridge.onScatterCommand((cmd) => {
      const sprite = sprites[0];
      if (!sprite || !cmd || typeof cmd !== 'object') return;
      if (cmd.action === 'eat') {
        setBelly(sprite, Number(cmd.sx) || 1, Number(cmd.sy) || 1);
        if (typeof cmd.anim === 'string' && cmd.anim && !sprite.sleeping) {
          try {
            sprite.stopMove();
            sprite.playOnce(cmd.anim);
          } catch (error) {
            console.warn('[dsh-pet-scatter] playOnce failed', error);
          }
        }
        say(sprite, cmd.text, Number(cmd.duration) || 1800);
      } else if (cmd.action === 'fart') {
        resetBelly(sprite);
        say(sprite, cmd.text, Number(cmd.duration) || 1500);
        const angle = Number(cmd.angle);
        const power = Number(cmd.power);
        if (Number.isFinite(angle) && Number.isFinite(power)) {
          try {
            sprite.throwWith(angle, power);
          } catch (error) {
            console.warn('[dsh-pet-scatter] throwWith failed', error);
          }
        }
      } else if (cmd.action === 'reset') {
        resetBelly(sprite);
      }
    });
  }
})();
`;

function insertOnce(source, anchor, block, label) {
  const first = source.indexOf(anchor);
  if (first < 0) throw new Error('anchor not found (' + label + '): dsh-pet helper version mismatch');
  if (source.indexOf(anchor, first + anchor.length) >= 0) {
    throw new Error('anchor is not unique (' + label + '): dsh-pet helper version mismatch');
  }
  return source.slice(0, first + anchor.length) + block + source.slice(first + anchor.length);
}

const MARK_BRIDGE = 'dsh-pet-scatter-bridge';
const MARK_CONTROL = 'dsh-pet-scatter-control';
const changed = [];

// ---- windows.js ----
let windowsSrc = readFileSync(windowsPath, 'utf8');
const hadBridge = windowsSrc.includes(MARK_BRIDGE);
const hadControl = windowsSrc.includes(MARK_CONTROL);
let windowsNext = windowsSrc;
if (!hadBridge) {
  windowsNext = insertOnce(windowsNext, headerAnchor, headerBlock, 'header');
  windowsNext = insertOnce(windowsNext, timerAnchor, timerBlock, 'timer');
  windowsNext = insertOnce(windowsNext, setAnchor, setBlock, 'set');
}
if (!windowsNext.includes(MARK_CONTROL)) {
  windowsNext = insertOnce(windowsNext, heartbeatAnchor, controlBlock, 'control');
}
if (windowsNext !== windowsSrc) {
  writeFileSync(windowsPath, windowsNext);
  changed.push(windowsPath);
}

// ---- preload.js ----
let preloadSrc = readFileSync(preloadPath, 'utf8');
if (!preloadSrc.includes(MARK_CONTROL)) {
  const close = preloadSrc.lastIndexOf('});');
  if (close < 0) throw new Error('preload.js closing anchor not found');
  preloadSrc = preloadSrc.slice(0, close) + preloadMethod + preloadSrc.slice(close);
  writeFileSync(preloadPath, preloadSrc);
  changed.push(preloadPath);
}

// ---- renderer.js ----
let rendererSrc = readFileSync(rendererPath, 'utf8');
if (!rendererSrc.includes(MARK_CONTROL)) {
  if (!rendererSrc.endsWith('\n')) rendererSrc += '\n';
  rendererSrc += rendererBlock;
  writeFileSync(rendererPath, rendererSrc);
  changed.push(rendererPath);
}

if (changed.length === 0) {
  console.log('Already patched: ' + helperDir);
} else {
  console.log('Patched:');
  for (const file of changed) console.log('  ' + file);
  console.log('Restart DSH (or toggle the dsh-pet plugin) to reload the desktop helper.');
}
