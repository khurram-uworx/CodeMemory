#!/usr/bin/env node
const { spawnSync, spawn } = require('child_process');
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
        state.message = `Binary v${version} is ready at ${target}.`;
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
    state.message = `CodeMemory v${version} binary downloaded to ${target}.`;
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
    payload.message = state.message || `CodeMemory v${pkg.version} binary is ready.`;
  }
  if (state.proxyMode === 'starting') {
    payload.handover = 'starting';
    payload.message = state.message || `CodeMemory v${pkg.version} binary is ready. Starting real MCP server...`;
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
      if (params && params.protocolVersion) state.clientProtocolVersion = params.protocolVersion;
      writeJson(jsonRpcResult(id, {
        protocolVersion: (params && params.protocolVersion) || '2024-11-05',
        capabilities: {
          tools: { listChanged: true },
        },
        serverInfo: {
          name: 'CodeMemory.Mcp',
          version: pkg.version,
        },
        instructions: 'CodeMemory native binary is being bootstrapped. The launcher will hand off to the real MCP server in this same session once the binary is ready. Poll ping for status.',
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
            description: 'Ping the server. During first-run binary bootstrap, reports download/startup status until the real CodeMemory server takes over.',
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
          error: state.proxyMode === 'starting'
            ? `Tool '${name}' is unavailable while CodeMemory is starting. Retry shortly.`
            : `Tool '${name}' is unavailable while CodeMemory native binary is being bootstrapped.`,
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

function isResponse(msg) {
  return !!msg && Object.prototype.hasOwnProperty.call(msg, 'id') && !Object.prototype.hasOwnProperty.call(msg, 'method');
}

async function startProxy(state) {
  if (state.proxyMode === 'starting' || state.proxyMode === 'active') return;
  if (state.child) return;

  const binaryPath = resolveBinaryPath();
  if (!binaryPath) {
    state.phase = 'error';
    state.error = state.error || `CodeMemory v${pkg.version} binary could not be resolved after download.`;
    state.message = state.error;
    return;
  }

  state.proxyMode = 'starting';
  state.message = `CodeMemory v${pkg.version} binary is ready. Starting real MCP server...`;
  console.error(`[code-memory] ${state.message}`);

  const child = spawn(binaryPath, process.argv.slice(2), {
    stdio: ['pipe', 'pipe', 'inherit'],
  });
  state.child = child;

  const initId = '__codememory_bootstrap_init__';

  const childRl = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });
  childRl.on('line', (line) => {
    const trimmed = line.trim();
    if (!trimmed) return;
    let msg;
    try {
      msg = JSON.parse(trimmed);
    } catch {
      if (state.proxyMode === 'active') process.stdout.write(line + '\n');
      return;
    }

    if (state.proxyMode === 'starting') {
      if (isResponse(msg) && msg.id === initId) {
        state.proxyMode = 'active';
        state.phase = 'ready';
        state.message = `CodeMemory v${pkg.version} is running.`;
        writeJson({ jsonrpc: '2.0', method: 'notifications/tools/list_changed', params: {} });
        console.error(`[code-memory] Handed off to real MCP server: ${binaryPath}`);
        return;
      }
      // Drop unexpected messages until synthetic init completes.
      return;
    }

    // Proxy mode: forward child -> client.
    process.stdout.write(line + '\n');
  });

  child.on('error', (err) => {
    state.proxyMode = 'failed';
    state.phase = 'error';
    state.error = err.message;
    state.message = `Failed to start real CodeMemory binary: ${err.message}`;
    console.error(`[code-memory] ${state.message}`);
  });

  child.on('exit', (code, signal) => {
    if (state.shuttingDown) return;
    if (state.proxyMode !== 'failed') {
      console.error(`[code-memory] Real MCP server exited (code=${code}, signal=${signal || 'none'})`);
    }
    process.exit(code ?? 1);
  });

  const initParams = {
    protocolVersion: state.clientProtocolVersion || '2024-11-05',
    capabilities: {},
    clientInfo: { name: 'code-memory-bootstrap-proxy', version: pkg.version },
  };

  try {
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id: initId, method: 'initialize', params: initParams }) + '\n');
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', method: 'notifications/initialized', params: {} }) + '\n');
  } catch (err) {
    state.proxyMode = 'failed';
    state.phase = 'error';
    state.error = err.message;
    state.message = `Failed to initialize real CodeMemory binary: ${err.message}`;
    console.error(`[code-memory] ${state.message}`);
    try { child.kill(); } catch { /* ignore */ }
  }
}

async function bootstrapAndHandover(state) {
  await downloadBinaryToCache(state);
  if (state.phase === 'ready') {
    await startProxy(state);
  }
}

function handleClientLine(line, state) {
  const trimmed = line.trim();
  if (!trimmed) return;

  let msg;
  try {
    msg = JSON.parse(trimmed);
  } catch {
    if (state.proxyMode === 'active' && state.child && state.child.stdin.writable) {
      try { state.child.stdin.write(trimmed + '\n'); } catch { /* ignore */ }
    }
    return;
  }

  if (state.proxyMode === 'active') {
    if (state.child && state.child.stdin.writable) {
      try {
        state.child.stdin.write(trimmed + '\n');
      } catch (err) {
        console.error(`[code-memory] Failed to forward message to real MCP server: ${err.message}`);
      }
    }
    return;
  }

  if (state.proxyMode === 'starting') {
    // Buffer only requests/notifications that should reach the real server after init.
    // While startup is in-flight, respond locally to keep the session responsive.
    if (Object.prototype.hasOwnProperty.call(msg, 'id') && msg.id !== null && msg.id !== undefined) {
      handleRequest(msg, state);
    }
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
}

async function runBootstrapShim() {
  const state = {
    phase: 'starting',
    message: `CodeMemory v${pkg.version} native binary is missing. Starting download...`,
    error: null,
    url: null,
    proxyMode: 'shim',
    child: null,
    clientProtocolVersion: '2024-11-05',
    shuttingDown: false,
  };

  console.error(`[code-memory] ${state.message}`);
  console.error(`[code-memory] The MCP handshake will stay responsive while the binary downloads.`);

  bootstrapAndHandover(state).catch((err) => {
    state.phase = 'error';
    state.error = err && err.message ? err.message : String(err);
    state.message = `CodeMemory binary bootstrap failed: ${state.error}`;
    console.error(`[code-memory] ${state.message}`);
  });

  const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
  rl.on('line', (line) => {
    handleClientLine(line, state);
  });

  const shutdown = () => {
    if (state.shuttingDown) return;
    state.shuttingDown = true;
    if (state.child) {
      try { state.child.stdin.end(); } catch { /* ignore */ }
      try { state.child.kill(); } catch { /* ignore */ }
    }
  };

  rl.on('close', () => {
    shutdown();
    process.exit(0);
  });
  process.stdin.on('end', () => {
    shutdown();
  });
  process.stdin.on('error', () => {
    shutdown();
  });
  process.on('SIGTERM', () => { shutdown(); process.exit(0); });
  process.on('SIGINT', () => { shutdown(); process.exit(0); });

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
