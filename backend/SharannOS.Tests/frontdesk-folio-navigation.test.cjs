// Run with node; executes the actual Razor-embedded scripts using a minimal DOM.
// No browser, application server, network, database or package installation.
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '..');
const guest = fs.readFileSync(path.join(root, 'Views/Shared/_GuestStayDrawer.cshtml'), 'utf8');
const folio = fs.readFileSync(path.join(root, 'Views/Shared/_FolioWorkspace.cshtml'), 'utf8');
const finance = fs.readFileSync(path.join(root, 'Views/Finance/Index.cshtml'), 'utf8');
const layout = fs.readFileSync(path.join(root, 'Views/Shared/_AdminLayout.cshtml'), 'utf8');
const elements = new Map();
function element(id) {
  if (!elements.has(id)) {
    const classes = new Set();
    elements.set(id, { style: {}, textContent: '', innerHTML: '', attrs: {},
      classList: { add: x => classes.add(x), remove: x => classes.delete(x), contains: x => classes.has(x) },
      setAttribute(k, v) { this.attrs[k] = v; }, addEventListener() {} });
  }
  return elements.get(id);
}
const requests = [];
const context = vm.createContext({ document: { getElementById: element, querySelectorAll: () => [], addEventListener() {} },
  AbortController, fetch(url, options) { return new Promise(resolve => requests.push({ url, options, resolve })); },
  setTimeout() { throw Error('Unexpected navigation or reload'); }, alert() {}, console });
context.window = context;
context.location = { href: '/RoomService/CheckIn', reload() { throw Error('Unexpected reload'); } };
function script(source) { return source.match(/<script>([\s\S]*?)<\/script>/)[1]; }
vm.runInContext(script(folio), context);
vm.runInContext(script(guest), context);
const tests = [];
tests.push(['selected stay opens the existing drawer without Finance navigation', async () => {
  assert.ok(!guest.includes('/Finance/Index'));
  context.shOpenGuestStayDrawer({ id: 41, guestName: 'Fictional A' });
  assert.equal(element('shDrawerFolioLink').href, '/Finance/FolioDrawerByStay?stayId=41');
  let prevented = false;
  element('shDrawerFolioLink').onclick({ preventDefault() { prevented = true; } });
  assert.ok(prevented); assert.equal(requests[0].url, '/Finance/FolioDrawerByStay?stayId=41');
  assert.equal(context.location.href, '/RoomService/CheckIn');
  assert.ok(!element('shStayDrawer').classList.contains('active'));
}]);
tests.push(['latest selected stay wins over a stale response', async () => {
  context.shOpenGuestStayDrawer({ checkInId: 42, guestName: 'Fictional B' });
  element('shDrawerFolioLink').onclick({ preventDefault() {} });
  assert.equal(requests[1].url, '/Finance/FolioDrawerByStay?stayId=42');
  assert.ok(requests[0].options.signal.aborted);
  requests[1].resolve({ ok: true, redirected: false, text: async () => 'Stay B ledger' });
  await new Promise(setImmediate);
  assert.equal(element('folioDrawerContent').innerHTML, 'Stay B ledger');
  requests[0].resolve({ ok: true, redirected: false, text: async () => 'Stay A ledger' });
  await new Promise(setImmediate);
  assert.equal(element('folioDrawerContent').innerHTML, 'Stay B ledger');
}]);
tests.push(['invalid or absent stay never navigates or fetches', async () => {
  const count = requests.length;
  for (const id of [undefined, 0, -1, 'bad', '1&stayId=2']) {
    context.shOpenGuestStayDrawer({ id });
    element('shDrawerFolioLink').onclick({ preventDefault() {} });
    assert.equal(element('shDrawerFolioLink').attrs['aria-disabled'], 'true');
  }
  assert.equal(requests.length, count);
}]);
tests.push(['denial displays an error without inserting an unrelated response', async () => {
  const pending = context.openFolioDrawerByStay(99);
  requests.at(-1).resolve({ ok: false, redirected: false, text: async () => 'Other stay or login page' });
  await pending;
  assert.match(element('folioDrawerContent').textContent, /Could not load this stay folio/);
  assert.notEqual(element('folioDrawerContent').innerHTML, 'Other stay or login page');
}]);
tests.push(['Finance and operational pages reuse one unchanged cashier action surface', async () => {
  assert.equal((layout.match(/PartialAsync\("_FolioWorkspace"\)/g) || []).length, 1);
  assert.ok(!finance.includes('id="folioDrawer"'));
  assert.ok(!finance.includes('function openFolioDrawerByStay'));
  for (const fn of ['openPaymentModal', 'openDiscountModal', 'openVoidModal', 'closeFolioDrawer']) assert.equal(typeof context[fn], 'function');
  assert.ok(folio.includes('@Html.AntiForgeryToken()'));
  assert.ok(folio.includes('name="IdempotencyKey"'));
  assert.ok(finance.includes('onclick="openFolioDrawerByStay(@row.CheckInId)"'));
}]);
(async () => {
  for (const [name, run] of tests) { await run(); console.log('PASS ' + name); }
  console.log(`${tests.length} passed, 0 failed`);
})().catch(error => { console.error(error); process.exitCode = 1; });
