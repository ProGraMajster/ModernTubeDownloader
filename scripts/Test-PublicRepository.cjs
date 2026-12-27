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
  ['docs/stage-6b/before/diagnostics-modern-Dark-Overview.png', 'b0ac1fa59687eee72a767548fdd0b10cb86200016e1fa9a0ba47d4e7bccbd81f'],
  ['docs/stage-6b/before/diagnostics-modern-Dark-Logs.png', '24cddf91ab0beda27eef4fcffef9767126b79415a1d3f9edea7627066c4ec363'],
  ['docs/stage-6b/before/diagnostics-modern-Dark-Performance.png', '62a6af50f9d69baf6f987446e8c39ed56358c1a4413d53aab7ed2c02da06d977'],
  ['docs/stage-6b/before/diagnostics-modern-Dark-Operations.png', '50d3148f0562b877b1488aa4d9f316df33de5fc5439827c8332aa07869561443'],
  ['docs/stage-6b/before/recovery-classic-Light.png', 'b870046b792b5644b1f5d96811b86b4c7df19f4d82c6b1d0cdf2b16603421181'],
  ['docs/stage-6b/before/recovery-modern-Dark.png', 'de86641d315762ec10c05408dd576fb38c26837554bce6d58c23d44063abc319'],
  ['docs/stage-6b/before/named-presets-modern.png', '41a61699c1b777bb56b4f172be7e2e45de642e3d1001229cf834af5dd3e755ed'],
  ['docs/stage-6b/before/queue-batch-classic.png', '2e60abee4922483a68ae98276267131ab849e85f3f2c56e587f9b63c7010b073'],
  ['docs/stage-6b/before/organizer-modern.png', 'a08eabaad1a51fa74cd08a517f410b5a59c25f7e6308379d6003ecda13f56d6f'],
  ['docs/stage-6b/before/organizer-classic.png', '2a1fd208bf568a6b5f2d85a2966ee1fd2be5ce60fca4a658358a6b7ba5310bd1'],
  ['docs/stage-6b/before/missing-classic.png', '77506a16ba8736f6813f47e3c504b8edafd94dd12431126eb94508a36f035857'],
  ['docs/stage-6b/before/history-modern.png', '277939a1a55273d8982f0fce8410fdb469aa243e4b305e7709a6e5968fab88d8'],
  ['docs/stage-6b/before/tools-classic.png', 'c727a00a04c54ab96351cc3a411b52e40973f21122af929a3185bc1acc7b7c24'],
  ['docs/stage-6b/before/palette-modern.png', '22e291a1f5f9f7c08062c26bf544befe473e9d9e7d05be0c1e98eafa9047a338'],
  ['docs/stage-6b/before/startup-pl-100.png', '388f4c0bd9b5c982fa0036601c326e09babac6012cd62affbb5d6814eeba0985'],
  ['docs/stage-6b/before/startup-de-DE-200.png', '4a1f6300c66601cb5a90729f0a7bf5f3a55d42c9f57f23b426a2f598bfe9db89'],
  ['docs/stage-6b/before/remote-320.png', 'ca241b43bcaa5c2f82ed59f7e0e1d8fb8f0aef4fafea6f714e2c773ebb1ba986'],
  ['docs/stage-6b/before/remote-430-queue.png', 'e4de1e82ece51b5727281faab13375d71c0fed445f6eaf1dec29625c8271ccaf'],
  ['docs/stage-6b/before/remote-430-offline.png', 'd418c74e67ee898fd5ec5bd94ca9c608d1b986c43928e7bd766f5da9659d2552'],
  ['docs/stage-6b/after/diagnostics-modern-Dark-Overview.png', '8fb7c4852f83c9fb9441de91cb3a515712c11ccd262bb9ffb264e59fb43e734f'],
  ['docs/stage-6b/after/diagnostics-modern-Dark-Logs.png', 'bed0c795b4f651d71e0deb34cff53ed16882e16f8dc7e1392e26526c26238feb'],
  ['docs/stage-6b/after/diagnostics-modern-Dark-Performance.png', 'b330c351724a128faa2e967d2ada500cbe99c6a05cd60b9c37cf06d99bb700b4'],
  ['docs/stage-6b/after/diagnostics-modern-Dark-Operations.png', '30dc549660a61de9bc131c70b519760bdff79264750954fcadb0688e968d48cf'],
  ['docs/stage-6b/after/recovery-classic-Light.png', '3f55bdb2dd7a5556af5a0407d46c53ae37cf1b0a000933854e8d64081ad6f80f'],
  ['docs/stage-6b/after/recovery-modern-Dark.png', '62811b1f15534b8c1e921e64fda49cdfed701307f6fabb89ea3e16b9d8600c43'],
  ['docs/stage-6b/after/named-presets-modern.png', '75524281fc6c68e7059356e606a9acb7d0913b7bd721843f0fb2080b9271f073'],
  ['docs/stage-6b/after/queue-batch-classic.png', '3c9576824974288cb9d506954535adec5b3744835865bd67f5f24f2cfd55d6a6'],
  ['docs/stage-6b/after/organizer-modern.png', '5dc65258a6a18d1af102df1c55cbbf324b1963254bf31117492d263c17046fd6'],
  ['docs/stage-6b/after/organizer-classic.png', 'c0cd435b324f02de441be7a29e9e0db28c3825512f5b04bd431db5c9679e955b'],
  ['docs/stage-6b/after/missing-classic.png', 'ecc48c128a2789e4a61ff71167fca04980b7b8150c459707e9da6092d7879bdf'],
  ['docs/stage-6b/after/history-modern.png', '9b87cf5cc0a2c9c7bcdcfb775391914a186b47a4d2bc1788f55fe399f3450cce'],
  ['docs/stage-6b/after/tools-classic.png', '00294b8f409fe906a06240a4e3e71163ad3bceee1c003f89e56bc2a7a6c308ee'],
  ['docs/stage-6b/after/palette-modern.png', '0b11bc333ae54ca8fdd8d959670bea265320ff384ec21a7084f7d38b8fc99c8a'],
  ['docs/stage-6b/after/startup-pl-100.png', 'c924faddb981a7cd34846c073820f2310a57887afe1bc882a5cbb441aafe424d'],
  ['docs/stage-6b/after/startup-de-DE-200.png', 'a32f19496fb90a30e4a7c6e458b849b05274cc37561a94bc00a294895ea0cbfe'],
  ['docs/stage-6b/after/remote-320.png', '667e5b4232001fc8dca48b6b842f1f374fd896672467403c9aecb4a9ee355e0c'],
  ['docs/stage-6b/after/remote-430-queue.png', '7192d6ea973060b6c20ca325529128fff7b2816e6ae9a3af687de5490cd133a9'],
  ['docs/stage-6b/after/remote-430-offline.png', 'eb12ffeafa3a42b3f59dbe31de8917ad9893201a91031db11ae798e18b1d2b7a'],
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
  // Deliberately fictitious path used to verify stripping from exception evidence.
  ['ModernTubeDownloader.Tests/DiagnosticSchemaV2Tests.cs:personal-path', ['C:\\Users\\private\\']],
  ['ModernTubeDownloader.Tests/DownloadEnhancementTests.cs:personal-path', ['C:\\Users\\Someone\\']],
  ['ModernTubeDownloader.Tests/ExternalLinkTests.cs:credential-url', ['https://user:pass@']],
  ['ModernTubeDownloader.Tests/SupportedSourcesTests.cs:credential-url', ['https://user:password@']],
  ['ModernTubeDownloader.Tests/ExternalMediaPolicyTests.cs:credential-url', ['https://user:password@']],
  // Reserved .example IDN, never requested: verifies credentials do not enter the provider caption.
  ['ModernTubeDownloader.Tests/SourceBrandTests.cs:credential-url', ['https://user:secret@']],
  ['browser-extension/tests/extension.test.cjs:credential-url', ['https://user:secret@']],
  ['ModernTubeDownloader.Tests/WebRemoteIntegrationTests.cs:private-lan-url', ['http://192.168.1.50']]
]);
// Reviewed negative cases in test sources. The values identify the line and
// the complete UTF-8 file (LF line endings). A changed source needs new review.
// Includes rejected URL credentials, two dummy LAN endpoints and an incomplete
// PEM header with no key bytes. Real profile paths in reports stay reportable.
const reviewedTestSources = new Map([
  ['ModernTubeDownloader.Core.Tests/MediaSourceAddressTests.cs:credential-url', new Set([
    '11:0d68d4e60a07ed310fb15b95ed91ff3fffd3a685e7c8d2a7faad8e31cee69c95',
  ])],
  ['ModernTubeDownloader.Tests/ClientCertificateSelectionTests.cs:private-key', new Set([
    '88:10beb9878492714a2826c3a2278803827c786451d6589fe7c13c6680a63cb0b6',
    '130:f370531b64bd5f10e339bed957634a157868a5ad5466168a071c3b8f88cb0fc8',
  ])],
  ['ModernTubeDownloader.Tests/Stage3DExpertTests.cs:credential-url', new Set([
    '22:029298c9798466cfa87bfb8cfd7dca3b500d5eb40875077cb2e6a65aa226fdfd',
    '25:a804cb0f0da0a9e44a1183acf92f325899c32cd23d1e2afc73d92c2e76eecaaa',
    '23:dc5d29b03db84c9a98b3191ac1103610d0222ee38eba6e77e23f5da83adcbed9',
  ])],
  ['ModernTubeDownloader.Tests/Stage3UControlsTests.cs:private-lan-url', new Set([
    '89:5ea33c440f63a105e1b0c85c55efa8f43ae2b4611b74d9c4bdb1a40d83037911',
    '89:7a39b7be0ed7c59d0bfb5377f658c3111119ef4bba73be18b4ed928993e435fb',
    '89:ef20c37df66777cf8af44b9d971bca07cbc2f26075bf1d2bcf4a424464a468d0',
    '89:34664114e99895a357e3a4d8a5a4cc1602ede1785cd8963a378058342f2a3b1d',
  ])],
  ['ModernTubeDownloader.Tests/Stage3UEntryTests.cs:credential-url', new Set([
    '65:3587e6a7091a84916b4b08210bfc0970b77b87c730ff908e57f86cc06d4c846b',
    '38:5bb015ab5762f18f6e87d3bc194fcdcc8f1eb8aaf3b12713d9b90511b8471d43',
    '38:753ee80ab65e1bfa4e7b9c9c41a7df1bcf858ae3ecb78d56b65be0fd7add48f0',
  ])],
  ['ModernTubeDownloader.Tests/Stage3VPolicyTests.cs:credential-url', new Set([
    '80:512b4658d9148513fdb38b25823de6ace3a1e0afed96b9d6842ba1e9856cd2f9',
  ])],
  ['ModernTubeDownloader.Tests/WorkflowIntegrationTests.Network.cs:credential-url', new Set([
    '22:421ec4441223d95d37b57ab1877695fda855c35778b0eb99c271a6a597faf6e5',
    '22:4bbaf364dc5d7c3c471461955f6c53d5980537cd5bd5fc095b96c22d2394fd3d',
    '22:ca759931ddb812fd1b59ee9431de6389da020b14df0bdde0d501b640384be83c',
  ])],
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
      const line = content.slice(0, match.index).split('\n').length;
      const sources = reviewedTestSources.get(`${name}:${rule}`);
      if (sources) {
        const digest = createHash('sha256').update(content.replace(/\r\n/g, '\n')).digest('hex');
        if (sources.has(`${line}:${digest}`)) {
          reviewedFixtureCount++;
          continue;
        }
      }
      findings.push({ scope, path: name, line, rule });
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
