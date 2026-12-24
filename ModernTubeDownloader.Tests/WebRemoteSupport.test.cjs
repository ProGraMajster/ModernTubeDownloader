const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.join(__dirname, '../ModernTubeDownloader');
const asset = name => fs.readFileSync(path.join(root, 'WebRemote/wwwroot', name), 'utf8');
const expected = 'https://ko-fi.com/programajsterofficial';

function create() {
  const elements = new Map(), opens = [], navigations = [], copies = [];
  function element(id) {
    if (!elements.has(id)) elements.set(id, {
      hidden: id === 'supportFallback', handlers: {},
      addEventListener(type, handler) { this.handlers[type] = handler; },
      click(isTrusted = true) { return this.handlers.click({isTrusted}); },
      focus() { this.focused = true; }, select() { this.selected = true; }
    });
    return elements.get(id);
  }
  const context = vm.createContext({
    navigator: { clipboard: { writeText: async value => copies.push(value) } },
    document: { getElementById: element },
    window: { open(url, target) {
      opens.push({url, target});
      const tab = { opener: 'initial', location: {
        replace(address) { navigations.push({address, opener: tab.opener}); }
      }};
      return tab;
    }}
  });
  vm.runInContext(asset('i18n.js'), context);
  vm.runInContext(asset('support.js'), context);
  return { context, element, opens, navigations, copies, i18n: context.MTDRemoteI18n };
}

test('support is inert until a trusted action and uses one fixed URL with no opener or referrer', () => {
  const html = asset('index.html');
  assert.match(html, /<meta name="referrer" content="no-referrer">/);
  assert.doesNotMatch(html, /ko-fi\.com/i);
  assert.match(html, /<button type="button" class="secondary" id="supportAction">/);
  assert.match(html, /<input [^>]*id="supportUrl" readonly/);
  assert.ok(html.indexOf('/i18n.js') < html.indexOf('/support.js') && html.indexOf('/support.js') < html.indexOf('/app.js'));
  const { element, opens, navigations, copies } = create();
  element('supportAction').click(false);
  assert.deepEqual(opens, []);
  assert.deepEqual(navigations, []);
  element('supportAction').click();
  assert.deepEqual(opens, [{url: '', target: '_blank'}]);
  assert.deepEqual(navigations, [{address: expected, opener: null}]);
  assert.equal(element('supportFallback').hidden, true);
  assert.deepEqual(copies, []);
});

test('blocked popups and unavailable clipboards allow manual copy without retries', async () => {
  const { context, element, navigations, copies } = create();
  let attempts = 0;
  context.window.open = () => { attempts++; return null; };
  await element('supportCopy').click();
  element('supportAction').click();
  const field = element('supportUrl');
  assert.equal(field.value, expected);
  assert.ok(field.focused && field.selected);
  assert.equal(element('supportFallback').hidden, false);
  await element('supportCopy').click(false);
  assert.deepEqual(copies, []);
  const clipboard = context.navigator.clipboard;
  context.navigator.clipboard = undefined;
  field.focused = field.selected = false;
  await element('supportCopy').click();
  assert.ok(field.focused && field.selected);
  assert.equal(element('supportFallback').hidden, false);
  context.navigator.clipboard = clipboard;
  field.value = 'untrusted edit';
  await element('supportCopy').click();
  assert.deepEqual(copies, [expected]);
  assert.equal(element('supportFallback').hidden, true);
  assert.equal(attempts, 1);
  assert.deepEqual(navigations, []);
});

test('a failed navigation closes the empty tab and does not retry or write clipboard data', () => {
  const { context, element, copies } = create();
  let closes = 0;
  context.window.open = () => ({
    location: { replace() { throw new Error('navigation blocked'); } },
    close() { closes++; }
  });
  element('supportAction').click();
  assert.equal(closes, 1);
  assert.equal(element('supportFallback').hidden, false);
  assert.equal(element('supportUrl').value, expected);
  assert.deepEqual(copies, []);
});

test('support keys match the desktop in every locale and the static EN/PL fallback', () => {
  const { i18n } = create();
  const directory = path.join(root, 'Resources/Languages');
  const files = fs.readdirSync(directory).filter(name => name.endsWith('.json'));
  assert.equal(files.length, 16);
  const map = { navAbout: 'Nav.About', supportAction: 'Support.Action', supportFailed: 'Support.Failed', supportCopy: 'Support.Copy' };
  const resources = {};
  for (const file of files) {
    const code = path.basename(file, '.json');
    const values = JSON.parse(fs.readFileSync(path.join(directory, file), 'utf8'));
    resources[code] = Object.fromEntries(Object.entries(values)
      .filter(([key]) => key.startsWith('RemoteWeb.')).map(([key, value]) => [key.slice(10), value]));
    for (const [remote, desktop] of Object.entries(map)) {
      assert.ok(resources[code][remote]?.trim(), code + ' ' + remote);
      assert.equal(resources[code][remote], values[desktop], code + ' ' + remote);
      if (code === 'pl' || code === 'en') assert.equal(i18n.resources[code][remote], values[desktop]);
    }
  }
  const locales = Object.keys(resources).map(code => ({code, nativeName: code}));
  assert.equal(i18n.installCatalog({locales, resources}), true);
  for (const {code} of locales) {
    assert.equal(i18n.select(code), code);
    for (const key of Object.keys(map)) assert.equal(i18n.t(key), resources[code][key]);
  }
});
