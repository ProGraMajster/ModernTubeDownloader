// Bounded publication audit. Reports locations/rules only, never matched values.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { execFileSync } = require('node:child_process');
const root = path.resolve(__dirname, '..');
const git = (...args) => execFileSync('git', args, { cwd: root, maxBuffer: 16 * 1024 * 1024 });
const rules = [
  ['private-key', /-----BEGIN (?:RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----/g],
  ['github-token', /\b(?:gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,})\b/g],
  ['provider-token', /\b(?:AKIA[A-Z0-9]{16}|AIza[A-Za-z0-9_-]{35}|xox[baprs]-[A-Za-z0-9-]{20,})\b/g],
  ['credential-url', /https?:\/\/[^\s/"'<>]+:[^\s/"'<>]+@/g],
  ['signed-url', /https?:\/\/[^\s"'<>]*[?&](?:X-Amz-Signature|sig|signature|access_token)=[^\s"'<>]{12,}/gi],
  ['personal-path', /(?:[A-Z]:[\\/]+Users[\\/]+(?!Public\b|Default\b)[A-Za-z0-9_.-]+|\/home\/[A-Za-z0-9_.-]+)[\\/]/gi],
  ['private-lan-url', /https?:\/\/(?:192\.168\.\d+\.\d+|10\.\d+\.\d+\.\d+|172\.(?:1[6-9]|2\d|3[01])\.\d+\.\d+)(?=[:/\s"'])/g],
  ['secret-assignment', /\b(?:password|api[_-]?key|client[_-]?secret|access[_-]?token)\s*[=:]\s*["'][A-Za-z0-9+/_=-]{24,}["']/gi],
  ['bearer-literal', /(?:Authorization|Bearer)[\s:"'=]+Bearer\s+[A-Za-z0-9_.-]{24,}/gi]
];
const allowedBinary = new Set([
  'ModernTubeDownloader/Assets/AppIcon.png', 'ModernTubeDownloader/Assets/AppIcon.ico',
  ...[16, 32, 48, 128].map(n => `browser-extension/assets/icon${n}.png`)
]);
// Bind reviewed native captures from isolated synthetic profiles to their exact bytes.
const reviewedPreviewHashes = new Map([
  ['docs/stage-6a4/organizer-modern.png', '08e587a788b6bcc35736c30251beebc40616b9e50834d7e61000c371171ce114'],
  ['docs/stage-6a4/organizer-classic.png', '35b760c906fbc91cba93210c1ec8ae7dac00352aad1d98b1a7f5fb1e6d520537'],
  ['docs/diagnostics-center/classic-light.png', '0e629966d4110eeaa5e0fab8853a246ded5527a2b0c6085bb95cf4e65f615755'],
  ['docs/diagnostics-center/environment.png', 'e264379c892bc590d5213aee638b2f3a799b5a4264a20d00cf2259a802307151'],
  ['docs/diagnostics-center/errors.png', '21f0096df4648a4258474e23162f6692737048c8f67922ae4dc89f5c2bb9596f'],
  ['docs/diagnostics-center/export.png', 'b75b913be2f97ed1de3f7f8b91f07847b84535017d8c132694f386cd1577438d'],
  ['docs/diagnostics-center/logs.png', 'd8900e8d95268d3a75b5f60ed9d0782ca56c2e2b3cb74010846614fc288e7cee'],
  ['docs/diagnostics-center/operations.png', '3d90aa35bddfb43c4b2fabe9b027ce6417c421342f2b6eaac903292475c05763'],
  ['docs/diagnostics-center/overview.png', '3d0a7ff9ab7f9f1547889ea5d1fed0ac243d73db0dc48ddd86d80ee46ab50a34'],
  ['docs/diagnostics-center/performance.png', 'cb8df23801f142c06f8f48d8db8e77c4a0acb1e3375f18b3429381207de3c9d0'],
  ['docs/diagnostics-center/updates.png', '25f897ff1542f4b8cb987109311572b1830da0bac73122c98779d087348556e9'],
  ['docs/batch-recovery/classic-light.png', 'e4de8c48070cdef64718e9eb73a4101bfa4da9963567287869768564aa534e35'],
  ['docs/batch-recovery/modern-dark.png', 'ce603f9090454fd61e696c7bc88ff251ded7780549ab2a5913337a1bd5e381a6'],
  ['docs/stage-6a2/named-presets-classic.png', '0f6d8e51b0a5e08fdb637b657be140f6badf110fe277c6d665f1c672f024d304'],
  ['docs/stage-6a2/named-presets-modern.png', '41a61699c1b777bb56b4f172be7e2e45de642e3d1001229cf834af5dd3e755ed'],
  ['docs/stage-6a2/queue-batch-classic.png', '2e60abee4922483a68ae98276267131ab849e85f3f2c56e587f9b63c7010b073'],
  ['docs/stage-6a2/queue-batch-modern.png', 'b6d02912e3febc1fc49426347a3f1da5c569fa074946cceca068695001e97cee'],
  ['ModernTubeDownloader/Assets/PreviewClassic.png', '32cd4eed3719c33e89734e6486e6388d893409ffd429afcb97b467bae5f0896c'],
  ['ModernTubeDownloader/Assets/PreviewModern.png', 'ad6810ad6f31d3360c30bb1a231d145512ee423e78264de263ed65195dedc5df'],
  ['docs/diagnostics-1.3.2/classic.png', '25adb027fa9ccdd3e9e363e76ca57d0614d9d9aa428ca1ceeba34e89976a7e94'],
  ['docs/diagnostics-1.3.2/modern.png', 'b3d7dcb31c8b0948cf6fc1c01dbd9b3c6b47e4bfc421df6e59cf66d8ee32aa84']
]);
const findings = [];
// Reviewed synthetic security-test inputs only; never exempt an entire test file.
const syntheticFixtures = new Map([
  ['ModernTubeDownloader.Tests/DownloadEnhancementTests.cs:personal-path', ['C:\\Users\\Someone\\']],
  ['ModernTubeDownloader.Tests/ExternalLinkTests.cs:credential-url', ['https://user:pass@']],
  ['ModernTubeDownloader.Tests/SupportedSourcesTests.cs:credential-url', ['https://user:password@']],
  ['ModernTubeDownloader.Tests/ExternalMediaPolicyTests.cs:credential-url', ['https://user:password@']],
  // Reserved .example IDN, never requested: verifies credentials do not enter the provider caption.
  ['ModernTubeDownloader.Tests/SourceBrandTests.cs:credential-url', ['https://user:secret@']],
  ['browser-extension/tests/extension.test.cjs:credential-url', ['https://user:secret@']],
  ['ModernTubeDownloader.Tests/WebRemoteIntegrationTests.cs:private-lan-url', ['http://192.168.1.50']]
]);
let reviewedFixtureCount = 0;
let textCount = 0, binaryCount = 0;
function inspect(scope, name, buffer) {
  if (/(?:^|\/)(?:bin|obj|artifacts|\.codex|\.vs|test-profiles|qa-profiles|CrashReports|screenshots|\.mfn-[^/]*)(?:\/|$)|(?:^|\/)\.env(?:\.|$)|\.(?:pdb|log|mp4|mkv|webm|zip|exe|dll|trx)$|(?:^|\/)(?:cookies|settings|history|queue)\.json$/i.test(name)) {
    findings.push({ scope, path: name, rule: 'forbidden-path' });
  }
  if (buffer.includes(0)) {
    binaryCount++;
    if (reviewedPreviewHashes.has(name)) {
      if (createHash('sha256').update(buffer).digest('hex') !== reviewedPreviewHashes.get(name))
        findings.push({ scope, path: name, rule: 'unreviewed-preview-bytes' });
    } else if (!allowedBinary.has(name)) findings.push({ scope, path: name, rule: 'unexpected-binary' });
    return;
  }
  if (buffer.length > 2 * 1024 * 1024) { findings.push({ scope, path: name, rule: 'oversize-text' }); return; }
  textCount++;
  const content = buffer.toString('utf8');
  for (const [rule, regex] of rules) {
    regex.lastIndex = 0;
    for (const match of content.matchAll(regex)) {
      const normalized = match[0].replace(/\\\\/g, '\\');
      const auditedScannerFixture = name === 'scripts/Test-PublicRepository.cjs' &&
        [...syntheticFixtures.entries()].some(([key, values]) => key.endsWith(`:${rule}`) && values.includes(normalized));
      if (syntheticFixtures.get(`${name}:${rule}`)?.includes(normalized) || auditedScannerFixture) { reviewedFixtureCount++; continue; }
      findings.push({ scope, path: name, line: content.slice(0, match.index).split('\n').length, rule });
    }
  }
}
const files = [...new Set(git('ls-files', '--cached', '--others', '--exclude-standard', '-z').toString().split('\0').filter(Boolean))];
for (const file of files) if (fs.existsSync(path.join(root, file))) inspect('working-tree', file, fs.readFileSync(path.join(root, file)));
const seen = new Set();
const commits = git('rev-list', '--all').toString().trim().split('\n').filter(Boolean);
for (const commit of commits) {
  for (const entry of git('ls-tree', '-rz', '--full-tree', commit).toString().split('\0').filter(Boolean)) {
    const [metadata, name] = entry.split('\t');
    const [, type, object] = metadata.split(' ');
    if (type !== 'blob' || seen.has(`${object}:${name}`)) continue;
    seen.add(`${object}:${name}`);
    inspect(`history:${commit.slice(0, 12)}`, name, git('cat-file', 'blob', object));
  }
}
console.log(JSON.stringify({ candidates: files.length, commits: commits.length, historicalBlobs: seen.size, textCount, binaryCount, reviewedFixtureCount, findings }, null, 2));
if (findings.length) process.exitCode = 1;
