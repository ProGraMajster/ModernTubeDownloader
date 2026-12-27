'use strict';

const assert = require('node:assert/strict');
const { execFileSync, spawnSync } = require('node:child_process');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const test = require('node:test');

const source = path.resolve(__dirname, '../..');
const scanner = 'scripts/Test-PublicRepository.cjs';
const certificate = 'ModernTubeDownloader.Tests/ClientCertificateSelectionTests.cs';
const controls = 'ModernTubeDownloader.Tests/Stage3UControlsTests.cs';

// Read the reviewed versions from Git, without duplicating test values in this file.
// The scanner checks the whole file, not just the text that matched the rule.
const versions = [
  [certificate, 'b16a5dfb8cce409bff3c4fc64e87002f484d9db8'],
  [controls, 'cd01cf9957064e84c61c2176950480a90179e049'],
  [controls, '796cc055423eb65869fa3e2d8c7f3500c6c12073'],
  [controls, 'a0c82b41abbf497f53ff83e8a93277e15c2f2b4c'],
  [certificate, '1ffc5a4976119504ec1536c78f2eb37f81ad5a96'],
  [controls, 'f8912662d3b8dc29c3d70874938d19a8b04c5320'],
];

function repository(t) {
  const temp = fs.realpathSync(os.tmpdir());
  const cwd = fs.mkdtempSync(path.join(temp, 'mtd-hygiene-'));
  t.after(() => {
    assert.equal(path.dirname(fs.realpathSync(cwd)), temp);
    assert.equal(fs.realpathSync(cwd), cwd);
    fs.rmSync(cwd, { recursive: true, force: true });
  });
  const env = { ...process.env };
  for (const key of Object.keys(env)) if (key.startsWith('GIT_')) delete env[key];
  const options = { cwd, env, encoding: 'utf8', windowsHide: true };
  const git = (...args) => execFileSync('git', args, options).trim();
  git('init', '-q', '-b', 'main');
  git('config', 'user.name', 'Scanner regression');
  git('config', 'user.email', 'scanner@example.invalid');
  git('config', 'commit.gpgsign', 'false');
  git('config', 'core.hooksPath', path.join(cwd, 'no-hooks'));
  git('config', 'core.autocrlf', 'false');
  function write(name, text) {
    fs.mkdirSync(path.dirname(path.join(cwd, name)), { recursive: true });
    fs.writeFileSync(path.join(cwd, name), text);
  }
  write(scanner, fs.readFileSync(path.join(source, scanner)));
  git('add', scanner);
  git('commit', '-qm', 'Start fixture');
  function scan(status) {
    const run = spawnSync(process.execPath, [scanner], options);
    assert.equal(run.status, status, run.stderr || run.stdout);
    return JSON.parse(run.stdout);
  }
  return { git, write, scan };
}

test('reviewed sources survive LF/CRLF checkout and retain all six historical versions', t => {
  const { git, write, scan } = repository(t);
  const initial = scan(0);
  const current = new Map();
  for (const [file, blob] of versions) {
    const bytes = execFileSync('git', ['cat-file', 'blob', blob], { cwd: source, windowsHide: true });
    write(file, bytes);
    git('add', file);
    git('commit', '-qm', 'Record reviewed source');
    current.set(file, bytes.toString('utf8').replace(/\r\n/g, '\n'));
  }
  for (const newline of ['\n', '\r\n']) {
    for (const [file, text] of current) write(file, text.replace(/\n/g, newline));
    const result = scan(0);
    assert.deepEqual(result.findings, []);
    assert.equal(result.commits, 7);
    assert.equal(result.historicalBlobs, initial.historicalBlobs + versions.length);
    // Two header cases, four pairs of proxy addresses, three matches in the checkout.
    assert.equal(result.reviewedFixtureCount, initial.reviewedFixtureCount + 2 + 8 + 3);
  }
});

test('edits, other paths and violations on a non-current branch are still reported', t => {
  const { git, write, scan } = repository(t);
  const pem = fs.readFileSync(path.join(source, certificate), 'utf8');
  const proxy = fs.readFileSync(path.join(source, controls), 'utf8');
  git('switch', '-qc', 'historical');
  write(certificate, pem + '\n// unrelated change\n');
  git('add', certificate);
  git('commit', '-qm', 'Unreviewed source');
  const history = 'history:' + git('rev-parse', 'HEAD').slice(0, 12);
  git('switch', '-q', 'main');
  const other = 'ModernTubeDownloader.Tests/Other.cs';
  write(other, pem);
  write(controls, '\n' + proxy);
  const result = scan(1);
  assert.deepEqual(result.findings, [
    { scope: 'working-tree', path: other, line: 130, rule: 'private-key' },
    ...Array(2).fill({ scope: 'working-tree', path: controls, line: 90, rule: 'private-lan-url' }),
    { scope: history, path: certificate, line: 130, rule: 'private-key' },
  ]);
});
