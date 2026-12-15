/**
 * dsh-pet-scatter — host half.
 *
 * Runs a small native helper that moves the real Windows desktop icons when
 * the dsh-pet desktop fish touches them. Because the items are the genuine
 * Explorer desktop ListView items, double-clicking a scattered icon still
 * launches the application.
 *
 * The helper is copied into $DSH_HOME/pet-scatter before it is started: the
 * DSH workspace can carry a Low integrity label, and a Low-integrity process
 * is not allowed to talk to the Medium-integrity Explorer desktop ListView.
 */
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

export const name = 'dsh-pet-scatter';
export const inject = ['webServer'];

const PLUGIN_DIR = dirname(fileURLToPath(import.meta.url));
const IS_WIN = process.platform === 'win32';
const DSH_HOME = process.env.DSH_HOME || join(homedir(), '.dsh');
const RUNTIME_DIR = join(DSH_HOME, 'pet-scatter');
const EXE_PATH = join(RUNTIME_DIR, 'PetScatter.exe');
const HASH_PATH = join(RUNTIME_DIR, 'PetScatter.sha256');
const STATE_PATH = join(RUNTIME_DIR, 'originals.txt');
const PREFS_PATH = join(RUNTIME_DIR, 'prefs.json');
const SOURCE_EXE = join(PLUGIN_DIR, 'native', 'PetScatter.exe');
const ROUTE = '/pet-scatter';

function readJson(file, fallback) {
  try {
    return JSON.parse(readFileSync(file, 'utf8'));
  } catch {
    return fallback;
  }
}

function ensureRuntimeExe() {
  mkdirSync(RUNTIME_DIR, { recursive: true });
  const source = readFileSync(SOURCE_EXE);
  const hash = createHash('sha256').update(source).digest('hex');
  let installed = '';
  try {
    installed = readFileSync(HASH_PATH, 'utf8').trim();
  } catch {
    /* first run */
  }
  if (installed === hash && existsSync(EXE_PATH)) return;
  // Write new bytes into a fresh file. A plain copy would keep the workspace's
  // Low integrity label and break cross-process ListView messages.
  const tmp = EXE_PATH + '.new';
  writeFileSync(tmp, source);
  let replaced = false;
  try {
    renameSync(tmp, EXE_PATH);
    replaced = true;
  } catch (error) {
    try {
      rmSync(tmp, { force: true });
    } catch {
      /* ignore */
    }
    if (!existsSync(EXE_PATH)) throw error;
    // Running helper holds the old exe; keep it and retry on the next start
    // (do not record the new hash, or the retry would be skipped).
  }
  if (replaced) writeFileSync(HASH_PATH, hash);
}

function detectBridge() {
  const candidates = [];
  if (process.env.DSH_PROFILE_DIR) {
    candidates.push(join(process.env.DSH_PROFILE_DIR, 'node_modules', 'dsh-pet', 'runtime', 'electron-helper'));
  }
  candidates.push(
    join(DSH_HOME, 'profiles', process.env.DSH_PROFILE || 'desktop', 'node_modules', 'dsh-pet', 'runtime', 'electron-helper'),
  );
  for (const dir of candidates) {
    try {
      if (!existsSync(dir)) continue;
      const windows = readFileSync(join(dir, 'main', 'windows.js'), 'utf8');
      const preload = readFileSync(join(dir, 'preload.js'), 'utf8');
      const renderer = readFileSync(join(dir, 'renderer.js'), 'utf8');
      return (
        windows.includes('dsh-pet-scatter-bridge') &&
        windows.includes('dsh-pet-scatter-control') &&
        preload.includes('dsh-pet-scatter-control') &&
        renderer.includes('dsh-pet-scatter-control')
      );
    } catch {
      /* try the next candidate */
    }
  }
  return null;
}

function readPrefs() {
  const prefs = readJson(PREFS_PATH, {});
  return { enabled: prefs.enabled !== false };
}

function savePrefs(prefs) {
  try {
    mkdirSync(RUNTIME_DIR, { recursive: true });
    writeFileSync(PREFS_PATH, JSON.stringify({ enabled: prefs.enabled !== false }, null, 2));
  } catch {
    /* preference persistence is best-effort */
  }
}

function readBody(req, limit = 8192) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (chunk) => {
      size += chunk.length;
      if (size > limit) {
        reject(new Error('body-too-large'));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => {
      try {
        const text = Buffer.concat(chunks).toString('utf8');
        resolve(text ? JSON.parse(text) : {});
      } catch {
        reject(new Error('bad-json'));
      }
    });
    req.on('error', reject);
  });
}

function sendJson(res, status, value) {
  if (res.writableEnded || res.destroyed) return;
  const body = JSON.stringify(value);
  res.statusCode = status;
  res.setHeader('Cache-Control', 'no-store');
  res.setHeader('Content-Type', 'application/json; charset=utf-8');
  res.setHeader('Content-Length', Buffer.byteLength(body));
  res.end(body);
}

export function apply(ctx) {
  if (!ctx || !ctx.webServer) throw new Error('[dsh-pet-scatter] missing webServer service');

  let disposed = false;
  let stopping = false;
  let child = null;
  let stdoutBuf = '';
  let stderrTail = '';
  let pending = [];
  let chain = Promise.resolve();
  let restartTimer = null;
  let restartDelay = 1000;
  let stableTimer = null;
  const state = {
    ready: false,
    active: false,
    iconCount: 0,
    movedCount: 0,
    petCount: 0,
    eaten: 0,
    error: '',
  };
  let prefs = readPrefs();

  const status = () => {
    const bridge = detectBridge();
    return {
      ok: true,
      platform: process.platform,
      supported: IS_WIN,
      active: !!state.active,
      enabled: prefs.enabled !== false,
      iconCount: state.iconCount,
      movedCount: state.movedCount,
      petCount: state.petCount,
      eaten: state.eaten,
      bridge: bridge === null ? 'unknown' : bridge ? 'ok' : 'missing',
      helperRunning: !!child,
      helperReady: state.ready,
      error: state.error || stderrTail || '',
    };
  };

  const resolvePending = (msg) => {
    const entry = pending.shift();
    if (!entry) return;
    clearTimeout(entry.timer);
    if (!entry.done) {
      entry.done = true;
      entry.resolve(msg);
    }
  };

  const onReady = (msg) => {
    state.ready = true;
    state.active = !!msg.active;
    state.iconCount = Number(msg.iconCount) || 0;
    state.eaten = 0;
    state.error = typeof msg.error === 'string' ? msg.error : '';
    if (msg.ok === false && !state.error) state.error = 'desktop-icons-unavailable';
    restartDelay = 1000;
    // Opening/enabling the plugin is the feature's master switch: activate
    // automatically unless the user switched it off in the control bar.
    if (prefs.enabled !== false && !state.active) void sendCommand('enable').catch(() => {});
  };

  const onStatus = (msg) => {
    state.ready = true;
    state.active = !!msg.active;
    state.iconCount = Number(msg.iconCount) || 0;
    state.movedCount = Number(msg.movedCount) || 0;
    state.petCount = Number(msg.petCount) || 0;
    state.eaten = Number(msg.eatenCount) || 0;
    if (typeof msg.error === 'string') state.error = msg.error;
    resolvePending(msg);
  };

  const onStdout = (chunk) => {
    stdoutBuf += chunk;
    let index;
    while ((index = stdoutBuf.indexOf('\n')) >= 0) {
      const line = stdoutBuf.slice(0, index).trim();
      stdoutBuf = stdoutBuf.slice(index + 1);
      if (!line) continue;
      let msg;
      try {
        msg = JSON.parse(line);
      } catch {
        continue;
      }
      if (msg.type === 'ready') onReady(msg);
      else if (msg.type === 'status') onStatus(msg);
      else if (msg.type === 'error') {
        state.error = typeof msg.error === 'string' ? msg.error : 'helper-error';
        resolvePending(msg);
      }
    }
  };

  const scheduleRestart = () => {
    if (disposed || stopping || restartTimer) return;
    const delay = restartDelay;
    restartDelay = Math.min(restartDelay * 2, 15000);
    restartTimer = setTimeout(() => {
      restartTimer = null;
      if (!disposed && !stopping) startChild();
    }, delay);
    restartTimer.unref?.();
  };

  const attach = (c) => {
    child = c;
    stdoutBuf = '';
    c.stdout.setEncoding('utf8');
    c.stdout.on('data', onStdout);
    c.stderr.setEncoding('utf8');
    c.stderr.on('data', (chunk) => {
      stderrTail = String(chunk).slice(-400);
    });
    c.on('error', (error) => {
      state.error = 'helper-error: ' + (error?.message || String(error));
    });
    c.on('exit', (code) => {
      if (child === c) child = null;
      state.ready = false;
      state.active = false;
      state.movedCount = 0;
      state.eaten = 0;
      if (stableTimer) {
        clearTimeout(stableTimer);
        stableTimer = null;
      }
      const entries = pending.splice(0);
      for (const entry of entries) {
        clearTimeout(entry.timer);
        if (!entry.done) {
          entry.done = true;
          entry.resolve(null);
        }
      }
      if (disposed || stopping) return;
      state.error = 'helper-exited:' + String(code);
      scheduleRestart();
    });
    stableTimer = setTimeout(() => {
      restartDelay = 1000;
    }, 30000);
    stableTimer.unref?.();
  };

  function startChild() {
    if (disposed || stopping || !IS_WIN || child) return;
    try {
      ensureRuntimeExe();
    } catch (error) {
      state.error = 'helper-install-failed: ' + (error?.message || String(error));
      return;
    }
    let c;
    try {
      c = spawn(EXE_PATH, ['--state', STATE_PATH], {
        cwd: RUNTIME_DIR,
        windowsHide: true,
        stdio: ['pipe', 'pipe', 'pipe'],
      });
    } catch (error) {
      state.error = 'helper-spawn-failed: ' + (error?.message || String(error));
      scheduleRestart();
      return;
    }
    attach(c);
  }

  function requestRaw(c, cmd, timeoutMs) {
    return new Promise((resolve) => {
      if (!c || c.exitCode !== null || !c.stdin || !c.stdin.writable) {
        resolve(null);
        return;
      }
      const entry = { done: false, timer: null, resolve };
      entry.timer = setTimeout(() => {
        if (!entry.done) {
          entry.done = true;
          resolve({ ok: false, timeout: true });
        }
      }, timeoutMs);
      entry.timer.unref?.();
      pending.push(entry);
      try {
        c.stdin.write(JSON.stringify({ cmd }) + '\n');
      } catch {
        entry.done = true;
        clearTimeout(entry.timer);
        pending = pending.filter((item) => item !== entry);
        resolve(null);
      }
    });
  }

  function sendCommand(cmd, timeoutMs = 2500) {
    if (!IS_WIN) return Promise.resolve(null);
    if (!child && !disposed && !stopping) startChild();
    const run = () => requestRaw(child, cmd, timeoutMs);
    const next = chain.then(run, run);
    chain = next.then(
      () => undefined,
      () => undefined,
    );
    return next;
  }

  async function act(action) {
    if (!IS_WIN) return status();
    if (action === 'enable') {
      prefs.enabled = true;
      savePrefs(prefs);
    } else if (action === 'disable') {
      prefs.enabled = false;
      savePrefs(prefs);
    }
    await sendCommand(action);
    await sendCommand('status', 800);
    return status();
  }

  const sameOrigin = (req) => {
    const origin = req.headers?.origin;
    if (!origin) return true;
    try {
      return new URL(origin).host === req.headers?.host;
    } catch {
      return false;
    }
  };

  // ---- lifecycle: start helper + routes through the owning context ----
  ctx.effect(() => {
    startChild();
    return () => {
      stopping = true;
      if (restartTimer) {
        clearTimeout(restartTimer);
        restartTimer = null;
      }
      if (stableTimer) {
        clearTimeout(stableTimer);
        stableTimer = null;
      }
      const c = child;
      const shutdown = async () => {
        if (c) {
          await requestRaw(c, 'disable', 1500);
          try {
            c.stdin.end();
          } catch {
            /* already gone */
          }
          await new Promise((resolve) => {
            if (c.exitCode !== null) {
              resolve();
              return;
            }
            const timer = setTimeout(resolve, 600);
            c.once('exit', () => {
              clearTimeout(timer);
              resolve();
            });
          });
          if (c.exitCode === null) {
            try {
              c.kill();
            } catch {
              /* ignore */
            }
          }
        }
        if (child === c) child = null;
        disposed = true;
      };
      void shutdown();
    };
  });

  ctx.effect(() =>
    ctx.webServer.register({
      kind: 'exact',
      path: `${ROUTE}/status`,
      auth: 'required',
      handler: async (req, res) => {
        if (req.method !== 'GET') {
          sendJson(res, 405, { ok: false, error: 'method-not-allowed' });
          return;
        }
        try {
          if (IS_WIN && !child && !disposed) startChild();
          if (child) await sendCommand('status', 900);
          sendJson(res, 200, status());
        } catch (error) {
          sendJson(res, 500, { ok: false, error: error?.message || String(error) });
        }
      },
    }),
  );

  ctx.effect(() =>
    ctx.webServer.register({
      kind: 'exact',
      path: `${ROUTE}/action`,
      auth: 'required',
      handler: async (req, res) => {
        if (req.method !== 'POST') {
          sendJson(res, 405, { ok: false, error: 'method-not-allowed' });
          return;
        }
        if (!sameOrigin(req)) {
          sendJson(res, 403, { ok: false, error: 'cross-origin' });
          return;
        }
        let body;
        try {
          body = await readBody(req);
        } catch {
          sendJson(res, 400, { ok: false, error: 'bad-request' });
          return;
        }
        const action = body && body.action;
        if (action !== 'enable' && action !== 'disable' && action !== 'restore') {
          sendJson(res, 400, { ok: false, error: 'unknown-action' });
          return;
        }
        if (!IS_WIN) {
          sendJson(res, 200, { ...status(), ok: false, error: 'unsupported-platform' });
          return;
        }
        try {
          const result = await act(action);
          sendJson(res, 200, result);
        } catch (error) {
          sendJson(res, 500, { ...status(), ok: false, error: error?.message || String(error) });
        }
      },
    }),
  );
}
