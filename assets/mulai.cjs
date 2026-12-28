// Dibuat VM Control. Dibaca Node sebelum skrip apa pun, dan hanya melewati "npm ci" saat container menyala.
(() => {
  const args = process.argv.slice(2);
  if (!/(^|\/)(npm|npm-cli\.js)$/.test(process.argv[1] || '') || args.filter((a) => !a.startsWith('-')).join(' ') !== 'ci' ||
      process.env.VMCONTROL_DALAM || !(process.env.VMCONTROL_LEWATI || '').split(',').includes('paket') || args.some((a) => /^(-C|--prefix|--dry-run|-h|--help|-g|--global|-w|--workspace)/.test(a))) return;
  const fs = require('fs');
  const read = (f) => { try { return fs.readFileSync(f, 'utf8'); } catch { return ''; } };

  // Proses dari "docker exec" berinduk 0, sedangkan milik skrip start berujung di proses 1.
  let pid = process.pid;
  if (pid === 1) return;
  while (pid > 1) pid = Number((/^PPid:\s+(\d+)/m.exec(read(`/proc/${pid}/status`)) || [])[1] || 0);
  if (pid !== 1) return;

  // Yang tidak pasti aman dilewati dibiarkan berjalan seperti biasa.
  const json = read('package.json');
  const lock = read('package-lock.json');
  let root;
  try { root = JSON.parse(json); } catch { return; }
  const scripts = root.scripts || {};
  if (!lock || fs.existsSync('npm-shrinkwrap.json') || root.workspaces || /"link": true/.test(lock) ||
      ['preinstall', 'install', 'postinstall', 'prepublish', 'preprepare', 'prepare', 'postprepare'].some((s) => scripts[s])) return;

  const hash = (text) => require('crypto').createHash('sha256').update(text).digest('hex');
  const state = () => { const s = read('node_modules/.package-lock.json'); return s && hash(s); };
  const settings = Object.keys(process.env).filter((k) => /^(npm_config_|NODE_ENV$)/i.test(k)).sort().map((k) => k + '=' + process.env[k]);
  const wanted = hash(JSON.stringify([json, lock, read('.npmrc'), process.version, process.arch, args, settings]));
  const mark = 'node_modules/.vmcontrol';
  if (state() && read(mark) === wanted + ' ' + state()) {
    console.log('VM Control: npm ci dilewati, daftar paketnya tidak berubah.');
    process.exit(0);
  }
  try { fs.unlinkSync(mark); } catch { }
  const run = require('child_process').spawnSync(process.execPath, [...process.execArgv, ...process.argv.slice(1)], { stdio: 'inherit', env: { ...process.env, VMCONTROL_DALAM: '1' } });
  if (run.status === 0 && state()) {
    try { fs.writeFileSync(mark, wanted + ' ' + state()); } catch { }
  }
  process.exit(run.status === null ? 1 : run.status);
})();
