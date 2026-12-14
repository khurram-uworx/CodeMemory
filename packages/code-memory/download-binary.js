const { platform, arch } = process;
const https = require('https');
const fs = require('fs');
const path = require('path');
const AdmZip = require('adm-zip');

const REPO = 'khurram-uworx/CodeMemory';

const RID_MAP = {
  'win32-x64': 'win-x64',
  'linux-x64': 'linux-x64',
  // Future: 'darwin-x64': 'osx-x64',
  // Future: 'darwin-arm64': 'osx-arm64',
};

function getRid() {
  const key = `${platform}-${arch}`;
  const rid = RID_MAP[key];
  if (!rid) {
    const err = new Error(
      `@uworx/code-memory does not support ${platform}-${arch} yet.\n` +
      `Supported platforms: ${Object.keys(RID_MAP).join(', ') || '(none configured)'}`
    );
    err.code = 'UNSUPPORTED_PLATFORM';
    throw err;
  }
  return rid;
}

function getBinaryName() {
  return platform === 'win32' ? 'CodeMemory.Mcp.exe' : 'CodeMemory.Mcp';
}

function getZipName(rid) {
  return `code-memory-${rid}.zip`;
}

function getDownloadUrl(version, rid) {
  return `https://github.com/${REPO}/releases/download/v${version}/${getZipName(rid)}`;
}

function downloadFile(url, destPath, onProgress) {
  return new Promise((resolve, reject) => {
    const request = (currentUrl) => {
      const req = https.get(currentUrl, (res) => {
        if (res.statusCode >= 300 && res.statusCode < 400 && res.headers.location) {
          res.resume();
          request(res.headers.location);
          return;
        }
        if (res.statusCode !== 200) {
          res.resume();
          reject(new Error(`HTTP ${res.statusCode} ${res.statusMessage} for ${currentUrl}`));
          return;
        }

        const file = fs.createWriteStream(destPath);
        const total = parseInt(res.headers['content-length'], 10);
        let downloaded = 0;

        res.on('data', (chunk) => {
          downloaded += chunk.length;
          if (onProgress) onProgress(downloaded, total);
        });

        res.pipe(file);
        file.on('finish', () => file.close(resolve));
        file.on('error', (err) => {
          try { file.close(); } catch { /* ignore */ }
          reject(err);
        });
      });
      req.on('error', reject);
    };
    request(url);
  });
}

async function downloadAndExtract({ version, destDir, rid = getRid(), log = console.log, showProgress = true }) {
  const zipName = getZipName(rid);
  const url = getDownloadUrl(version, rid);
  const tmpPath = path.join(destDir, zipName + '.tmp.' + process.pid);

  fs.mkdirSync(destDir, { recursive: true });

  log(`Downloading CodeMemory v${version} for ${rid}...`);
  log(`  ${url}`);

  let lastPct = -1;
  try {
    await downloadFile(url, tmpPath, (downloaded, total) => {
      if (!showProgress || !total) return;
      const pct = Math.floor((downloaded / total) * 100);
      if (pct === lastPct) return;
      lastPct = pct;
      process.stderr.write(`\r  Downloaded ${(downloaded / 1024 / 1024).toFixed(1)}MB / ${(total / 1024 / 1024).toFixed(1)}MB (${pct}%)`);
    });
    if (showProgress && lastPct >= 0) process.stderr.write('\n');

    const zip = new AdmZip(tmpPath);
    zip.extractAllTo(destDir, true);

    if (process.platform !== 'win32') {
      try {
        fs.chmodSync(path.join(destDir, 'CodeMemory.Mcp'), 0o755);
      } catch { /* best effort */ }
    }

    try { fs.unlinkSync(tmpPath); } catch { /* ok */ }
    log(`  Extracted to ${destDir}`);
    return { version, rid, destDir, url };
  } catch (err) {
    try { fs.unlinkSync(tmpPath); } catch { /* ok */ }
    throw err;
  }
}

async function main() {
  const pkg = require('./package.json');
  const rid = getRid();
  const destDir = path.join(__dirname, 'bin');
  try {
    await downloadAndExtract({ version: pkg.version, destDir, rid, log: console.log, showProgress: true });
    console.log('Done.');
  } catch (err) {
    console.error(`Download failed: ${err.message}`);
    process.exit(1);
  }
}

module.exports = { REPO, RID_MAP, getRid, getBinaryName, getZipName, getDownloadUrl, downloadFile, downloadAndExtract };

if (require.main === module) {
  main().catch((err) => {
    console.error(err.message);
    process.exit(1);
  });
}
