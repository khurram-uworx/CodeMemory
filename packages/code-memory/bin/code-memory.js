#!/usr/bin/env node
const { spawnSync } = require('child_process');
const fs = require('fs');
const path = require('path');
const readline = require('readline');

const os = require('os');

const pkg = require('../package.json');

const isWin = process.platform === 'win32';
const binaryName = isWin ? 'CodeMemory.Mcp.exe' : 'CodeMemory.Mcp';
const binDir = __dirname;
const localBinaryPath = path.join(binDir, binaryName);

function getVersionsDir() {
  let base;
  if (process.platform === 'win32') {
    base = process.env.LOCALAPPDATA;
  } else if (process.platform === 'darwin') {
    base = path.join(os.homedir(), 'Library', 'Application Support');
  } else {
    base = path.join(os.homedir(), '.local', 'share');
  }
  return path.join(base, 'uworx', 'code-memory', 'versions');
}

function getCacheDir(version) {
  return path.join(getVersionsDir(), `v${version}`);
}

function getCacheBinaryPath(version) {
  return path.join(getCacheDir(version), binaryName);
}

function resolveBinaryPath() {
  if (fs.existsSync(localBinaryPath)) return localBinaryPath;
  try {
    const cached = getCacheBinaryPath(pkg.version);
    if (fs.existsSync(cached)) return cached;
  } catch {
    // Cache dir resolution failed; ignore and fall through to bootstrap.
  }
  return null;
}

function spawnBinary(binaryPath) {
  const result = spawnSync(binaryPath, process.argv.slice(2), {
    stdio: 'inherit',
  });
  if (result.error) {
    console.error(`Failed to start CodeMemory binary: ${result.error.message}`);
    process.exit(1);
  }
  process.exit(result.status ?? 1);
}

function writeJson(msg) {
  process.stdout.write(JSON.stringify(msg) + '\n');
}

function jsonRpcResult(id, result) {
  return { jsonrpc: '2.0', id, result };
}

function jsonRpcError(id, code, message) {
  return { jsonrpc: '2.0', id, error: { code, message } };
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

function isPidAlive(pid) {
  if (!pid || typeof pid !== 'number') return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

async function acquireDownloadLock(lockPath) {
  fs.mkdirSync(path.dirname(lockPath), { recursive: true });
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      const fd = fs.openSync(lockPath, 'wx');
      fs.writeFileSync(fd, JSON.stringify({ pid: process.pid, startedAt: new Date().toISOString() }), 'utf8');
      return fd;
    } catch (err) {
      if (err.code !== 'EEXIST') throw err;
      try {
        const raw = fs.readFileSync(lockPath, 'utf8');
        const info = JSON.parse(raw);
        const ageMs = Date.now() - Date.parse(info.startedAt || 0);
        const stale = !isPidAlive(info.pid) || ageMs > 30 * 60 * 1000;
        if (stale) {
          fs.rmSync(lockPath, { force: true });
          continue;
        }
      } catch {
        try { fs.rmSync(lockPath, { force: true }); } catch { /* ignore */ }
        continue;
      }
      return null;
    }
  }
  return null;
}

function releaseDownloadLock(lockPath, fd) {
  try { if (fd != null) fs.closeSync(fd); } catch { /* ignore */ }
  try { fs.rmSync(lockPath, { force: true }); } catch { /* ignore */ }
}

async function downloadBinaryToCache(state) {
  const { getRid, getDownloadUrl, downloadAndExtract } = require('../download-binary.js');

  let rid;
  try {
    rid = getRid();
  } catch (err) {
    state.error = err.message;
    state.phase = 'error';
    return;
  }

  const version = pkg.version;
  const cacheDir = getCacheDir(version);
  const lockPath = path.join(getVersionsDir(), `.download-v${version}.lock`);
  const target = path.join(cacheDir, binaryName);

  if (fs.existsSync(target)) {
    state.phase = 'ready';
    state.message = `Binary v${version} is already available at ${target}`;
    return;
  }

  let lockFd;
  try {
    lockFd = await acquireDownloadLock(lockPath);
  } catch (err) {
    state.error = err.message;
    state.phase = 'error';
    return;
  }

  if (lockFd == null) {
    state.phase = 'downloading';
    state.message = `Another CodeMemory process is downloading v${version}. Waiting for it to finish...`;
    for (let i = 0; i < 120; i++) {
      await sleep(3000);
      if (fs.existsSync(target)) {
        state.phase = 'ready';
        state.message = `Binary v${version} is ready at ${target}. Restart the MCP server/client to use it.`;
        return;
      }
      if (!fs.existsSync(lockPath)) {
        return downloadBinaryToCache(state);
      }
    }
    state.phase = 'error';
    state.error = `Timed out waiting for another process to download CodeMemory v${version}.`;
    return;
  }

  state.phase = 'downloading';
  state.message = `Downloading CodeMemory v${version} for ${rid}...`;
  state.url = getDownloadUrl(version, rid);
  try {
    await downloadAndExtract({
      version,
      rid,
      destDir: cacheDir,
      log: (msg) => console.error(msg),
      showProgress: false,
    });
    state.phase = 'ready';
    state.message = `CodeMemory v${version} binary downloaded to ${target}. Restart the MCP server/client to use it.`;
    console.error(state.message);
  } catch (err) {
    state.phase = 'error';
    state.error = err.message;
    state.message = `CodeMemory binary download failed: ${err.message}`;
    console.error(state.message);
    console.error(`Manual fallback: node "${path.join(__dirname, '..', 'download-binary.js')}"`);
  } finally {
    releaseDownloadLock(lockPath, lockFd);
  }
}

function statusPayload(state) {
  const payload = {
    status: state.phase === 'ready' ? 'ok' : 'degraded',
    name: 'CodeMemory.Mcp',
    version: pkg.version,
    indexingCompleted: false,
    downloading: state.phase === 'downloading',
    downloadPhase: state.phase,
    message: state.message,
    cacheBinaryPath: (() => { try { return getCacheBinaryPath(pkg.version); } catch { return null; } })(),
  };
  if (state.url) payload.downloadUrl = state.url;
  if (state.error) payload.error = state.error;
  if (state.phase === 'ready') {
    payload.message = state.message || `CodeMemory v${pkg.version} is ready. Restart the MCP server/client to launch the real binary.`;
  }
  return payload;
}

function toolResultText(state) {
  const p = statusPayload(state);
  return {
    content: [{ type: 'text', text: JSON.stringify(p) }],
    isError: state.phase === 'error',
  };
}

function handleRequest(msg, state) {
  const { id, method, params } = msg;
  if (id === undefined || id === null) return;

  switch (method) {
    case 'initialize':
      writeJson(jsonRpcResult(id, {
        protocolVersion: (params && params.protocolVersion) || '2024-11-05',
        capabilities: {
          tools: { listChanged: false },
        },
        serverInfo: {
          name: 'CodeMemory.Mcp',
          version: pkg.version,
        },
        instructions: 'CodeMemory native binary is not installed yet. The launcher is downloading it. Poll the ping tool; when downloadPhase is "ready", restart the MCP server/client session.',
      }));
      return;
    case 'ping':
      writeJson(jsonRpcResult(id, {}));
      return;
    case 'tools/list':
      writeJson(jsonRpcResult(id, {
        tools: [
          {
            name: 'ping',
            description: 'Ping the server. During first-run binary bootstrap, reports download status instead of normal indexing status.',
            inputSchema: { type: 'object', properties: {}, additionalProperties: false },
          },
        ],
      }));
      return;
    case 'tools/call': {
      const name = params && params.name;
      if (name === 'ping') {
        writeJson(jsonRpcResult(id, toolResultText(state)));
        return;
      }
      writeJson(jsonRpcResult(id, {
        content: [{ type: 'text', text: JSON.stringify({
          ...statusPayload(state),
          tool: name,
          error: `Tool '${name}' is unavailable while CodeMemory native binary is being bootstrapped.`,
        }) }],
        isError: true,
      }));
      return;
    }
    case 'resources/list':
      writeJson(jsonRpcResult(id, { resources: [] }));
      return;
    case 'resources/templates/list':
      writeJson(jsonRpcResult(id, { resourceTemplates: [] }));
      return;
    case 'prompts/list':
      writeJson(jsonRpcResult(id, { prompts: [] }));
      return;
    default:
      writeJson(jsonRpcError(id, -32601, `Method not found: ${method}`));
      return;
  }
}

async function runBootstrapShim() {
  const state = {
    phase: 'starting',
    message: `CodeMemory v${pkg.version} native binary is missing. Starting download...`,
    error: null,
    url: null,
  };

  console.error(`[code-memory] ${state.message}`);
  console.error(`[code-memory] The MCP handshake will stay responsive while the binary downloads.`);

  downloadBinaryToCache(state).catch((err) => {
    state.phase = 'error';
    state.error = err && err.message ? err.message : String(err);
    state.message = `CodeMemory binary download failed: ${state.error}`;
    console.error(`[code-memory] ${state.message}`);
  });

  const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
  rl.on('line', (line) => {
    const trimmed = line.trim();
    if (!trimmed) return;
    let msg;
    try {
      msg = JSON.parse(trimmed);
    } catch {
      return;
    }
    try {
      handleRequest(msg, state);
    } catch (err) {
      const id = msg && Object.prototype.hasOwnProperty.call(msg, 'id') ? msg.id : null;
      if (id !== null && id !== undefined) {
        writeJson(jsonRpcError(id, -32603, err && err.message ? err.message : String(err)));
      }
    }
  });

  await new Promise((resolve) => {
    rl.on('close', resolve);
    process.stdin.on('end', resolve);
    process.stdin.on('error', resolve);
  });
}

async function main() {
  const existing = resolveBinaryPath();
  if (existing) {
    spawnBinary(existing);
    return;
  }

  await runBootstrapShim();
}

main().catch((err) => {
  console.error(`[code-memory] Fatal: ${err && err.message ? err.message : String(err)}`);
  process.exit(1);
});
