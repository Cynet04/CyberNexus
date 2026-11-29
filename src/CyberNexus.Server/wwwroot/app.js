const state = { view: 'floor', floor: null, selected: new Set(), connection: null, pendingMac: '' };
const $ = (selector, root = document) => root.querySelector(selector);
const $$ = (selector, root = document) => [...root.querySelectorAll(selector)];
const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const asDate = iso => new Date(/[zZ]$|[+-]\d\d:?\d\d$/.test(iso) ? iso : iso + 'Z');
const clock = iso => asDate(iso).toLocaleTimeString('en-KE', { hour: '2-digit', minute: '2-digit' });
const dateTime = iso => asDate(iso).toLocaleString('en-KE', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const money = amount => `KES ${Number(amount).toLocaleString('en-KE')}`;
const pad = n => String(n).padStart(2, '0');
const shortOs = os => /windows/i.test(os ?? '') ? 'Windows' : /darwin|mac/i.test(os ?? '') ? 'macOS' : os ? 'Linux' : '';

async function api(path, { method = 'GET', body } = {}) {
  const response = await fetch('/api' + path, {
    method,
    credentials: 'same-origin',
    headers: body ? { 'Content-Type': 'application/json' } : undefined,
    body: body ? JSON.stringify(body) : undefined
  });
  if (response.status === 401) { showLogin(); throw new Error('Your session expired. Sign in again.'); }
  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) throw new Error(data?.error ?? `The server returned ${response.status}.`);
  return data;
}

function toast(message, kind = 'info') {
  const el = document.createElement('div');
  el.className = `toast ${kind}`;
  el.textContent = message;
  $('#toasts').append(el);
  setTimeout(() => el.remove(), kind === 'error' ? 7000 : 4000);
}

async function attempt(action) {
  try { return await action(); } catch (error) { toast(error.message, 'error'); }
}

/* ---------- Sign in ---------- */
function showLogin() {
  $('#app').hidden = true;
  $('#login').hidden = false;
  state.connection?.stop();
  state.connection = null;
}

$('#login-form').addEventListener('submit', async event => {
  event.preventDefault();
  const form = new FormData(event.target);
  const response = await fetch('/api/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username: form.get('username'), password: form.get('password') })
  });
  if (response.status === 429) { $('#login-error').textContent = 'Too many attempts. Wait a minute and try again.'; return; }
  const data = await response.json().catch(() => null);
  if (!response.ok) { $('#login-error').textContent = data?.error ?? 'Sign in failed.'; return; }
  event.target.reset();
  $('#login-error').textContent = '';
  await enterApp(data.username);
});

async function enterApp(username) {
  $('#login').hidden = true;
  $('#app').hidden = false;
  $('#whoami').textContent = `Signed in as ${username}`;
  connectLive();
  navigate();
}

function connectLive() {
  const badge = $('#live');
  const connection = new signalR.HubConnectionBuilder().withUrl('/hubs/dashboard').withAutomaticReconnect().build();
  const mark = (text, cls) => { badge.textContent = text; badge.className = `live ${cls}`; };
  connection.on('floorChanged', () => { if (state.view === 'floor') loadFloor(); });
  connection.on('commandResult', r => toast(`${r.computer}: ${r.message}`, r.ok ? 'info' : 'error'));
  connection.onreconnecting(() => mark('Reconnecting', 'off'));
  connection.onreconnected(() => { mark('Live', 'on'); if (state.view === 'floor') loadFloor(); });
  connection.onclose(() => mark('Disconnected', 'off'));
  connection.start().then(() => mark('Live', 'on')).catch(() => mark('Disconnected', 'off'));
  state.connection = connection;
}

/* ---------- Navigation ---------- */
const views = { floor: renderFloor, customers: renderCustomers, sessions: renderSessions, rules: renderRules, network: renderNetwork, admins: renderAdmins };

function navigate() {
  const name = location.hash.slice(1);
  state.view = views[name] ? name : 'floor';
  $$('[data-nav]').forEach(link => { if (link.dataset.nav === state.view) link.setAttribute('aria-current', 'page'); else link.removeAttribute('aria-current'); });
  attempt(views[state.view]);
}
window.addEventListener('hashchange', navigate);

/* ---------- Floor ---------- */
const statusOf = c => !c.online ? 'offline' : c.session ? 'inuse' : c.isLocked ? 'idle' : 'open';
const statusLabel = { offline: 'Offline', inuse: 'In use', idle: 'Locked', open: 'Unlocked, no session' };

async function loadFloor() {
  state.floor = await api('/floor');
  const ids = new Set(state.floor.computers.map(c => c.id));
  state.selected.forEach(id => { if (!ids.has(id)) state.selected.delete(id); });
  if (state.view === 'floor') drawFloor();
}

async function renderFloor() {
  $('#view').innerHTML = '<p class="sub">Loading floor...</p>';
  await loadFloor();
}

function drawFloor() {
  const { computers, revenueToday } = state.floor;
  const count = status => computers.filter(c => statusOf(c) === status).length;
  const selected = state.selected.size;
  const allSelected = computers.length > 0 && selected === computers.length;
  const rows = computers.map(c => {
    const status = statusOf(c);
    const windows = c.openWindows.join(', ');
    return `<tr class="${state.selected.has(c.id) ? 'selected' : ''}">
      <td class="checkcol"><input type="checkbox" data-select="${c.id}" aria-label="Select ${esc(c.name)}" ${state.selected.has(c.id) ? 'checked' : ''}></td>
      <td><span class="name">${esc(c.name)}</span><span class="meta" title="${esc(c.macAddress)}">${c.ip ? `${esc(c.ip)}${shortOs(c.os) ? ' on ' + shortOs(c.os) : ''}` : esc(c.macAddress)}</span></td>
      <td><span class="pill ${status}">${statusLabel[status]}</span></td>
      <td>${c.session ? `<span class="name">${esc(c.session.customer)}</span><span class="meta" title="${esc(windows)}">${windows ? esc(windows) : 'Started ' + clock(c.session.startedAt)}</span>` : '<span class="meta">No customer</span>'}</td>
      <td class="num">${c.session ? `<span data-elapsed="${esc(c.session.startedAt)}"></span>` : ''}</td>
      <td class="num">${c.session ? `<span data-charge="${esc(c.session.startedAt)}" data-rate="${c.session.ratePerHour}"></span>` : ''}</td>
      <td>${c.online ? `<span class="pill ${c.internetAllowed ? 'idle' : 'open'}">${c.internetAllowed ? 'Allowed' : 'Blocked'}</span>` : ''}</td>
      <td class="actions">${c.session
        ? `<button class="btn primary small" data-act="end-session" data-id="${c.session.id}">End session</button>`
        : `<button class="btn accent small" data-act="start-session" data-id="${c.id}" ${c.online ? '' : 'disabled'}>Start session</button>
           <button class="btn small danger" data-act="remove-computer" data-id="${c.id}" aria-label="Remove ${esc(c.name)}">Remove</button>`}</td>
    </tr>`;
  }).join('');

  $('#view').innerHTML = `
    <header class="page-head">
      <div><h1>Floor</h1><p class="sub">${computers.length} computers registered</p></div>
      <div class="head-actions"><button class="btn primary" data-act="add-computer">Add computer</button></div>
    </header>
    <div class="ribbon" role="img" aria-label="Station status overview">${computers.map(c => `<span class="seg ${statusOf(c)}" title="${esc(c.name)}: ${statusLabel[statusOf(c)]}"></span>`).join('')}</div>
    <div class="tally">
      <span><strong>${count('inuse')}</strong>in use</span>
      <span><strong>${count('idle') + count('open')}</strong>free</span>
      <span><strong>${count('offline')}</strong>offline</span>
      <span><strong>${money(revenueToday)}</strong>taken today</span>
    </div>
    <div class="bulkbar" role="toolbar" aria-label="Actions for selected computers">
      <span class="count">${selected} selected</span>
      ${[['lock', 'Lock'], ['unlock', 'Unlock'], ['restart', 'Restart'], ['shutdown', 'Shut down'], ['internet-off', 'Block internet'], ['internet-on', 'Allow internet']]
        .map(([name, label]) => `<button class="btn small" data-act="command" data-command="${name}" ${selected ? '' : 'disabled'}>${label}</button>`).join('')}
      <button class="btn small" data-act="software" ${selected ? '' : 'disabled'}>Install or update software</button>
    </div>
    <div class="table-wrap">${computers.length ? `<table>
      <thead><tr><th class="checkcol"><input type="checkbox" data-select-all aria-label="Select all computers" ${allSelected ? 'checked' : ''}></th>
        <th>Computer</th><th>Status</th><th>Customer</th><th class="num">Time</th><th class="num">Charge</th><th>Internet</th><th></th></tr></thead>
      <tbody>${rows}</tbody></table>` : '<p class="empty">No computers yet. Add one by MAC address, or find it on the Network page.</p>'}</div>`;
  tick();
}

function tick() {
  if (!state.floor) return;
  const { ratePerHour, minimumMinutes } = state.floor.billing;
  const now = Date.now();
  $$('[data-elapsed]').forEach(el => {
    const seconds = Math.max(0, Math.floor((now - asDate(el.dataset.elapsed)) / 1000));
    el.textContent = `${pad(Math.floor(seconds / 3600))}:${pad(Math.floor(seconds / 60) % 60)}:${pad(seconds % 60)}`;
  });
  $$('[data-charge]').forEach(el => {
    const minutes = Math.max(minimumMinutes, Math.ceil((now - asDate(el.dataset.charge)) / 60000));
    el.textContent = money(Math.round(minutes * Number(el.dataset.rate) / 60));
  });
}
setInterval(tick, 1000);
setInterval(() => { if (state.view === 'floor' && !$('#app').hidden && !document.querySelector('dialog[open]')) attempt(loadFloor); }, 15000);

/* ---------- Customers ---------- */
const customerTable = customers => customers.length ? `<table>
  <thead><tr><th>Name</th><th>Phone</th><th class="num">Visits</th><th class="num">Total spent</th><th>First seen</th></tr></thead>
  <tbody>${customers.map(c => `<tr><td class="name">${esc(c.fullName)}</td><td>${esc(c.phone ?? '')}</td><td class="num">${c.visits}</td><td class="num">${money(c.spent)}</td><td>${dateTime(c.createdAt)}</td></tr>`).join('')}</tbody></table>`
  : '<p class="empty">No customers match. They are added when you start their first session.</p>';

async function renderCustomers() {
  const customers = await api('/customers');
  $('#view').innerHTML = `
    <header class="page-head"><div><h1>Customers</h1><p class="sub">Everyone who has used a computer here</p></div></header>
    <div class="toolbar"><input type="search" id="customer-search" placeholder="Search by name or phone" aria-label="Search customers"></div>
    <div class="table-wrap" id="customer-table">${customerTable(customers)}</div>`;
  let timer;
  $('#customer-search').addEventListener('input', event => {
    clearTimeout(timer);
    timer = setTimeout(() => attempt(async () => {
      const found = await api('/customers?q=' + encodeURIComponent(event.target.value.trim()));
      $('#customer-table').innerHTML = customerTable(found);
    }), 250);
  });
}

/* ---------- Sessions ---------- */
async function renderSessions(date = '') {
  const data = await api('/sessions' + (date ? `?date=${date}` : ''));
  $('#view').innerHTML = `
    <header class="page-head"><div><h1>Sessions</h1><p class="sub">Usage and payments for one day</p></div></header>
    <div class="toolbar"><label>Day<input type="date" id="session-date" value="${data.date}"></label></div>
    <div class="table-wrap">${data.rows.length ? `<table>
      <thead><tr><th>Computer</th><th>Customer</th><th>Started</th><th>Ended</th><th class="num">Minutes</th><th class="num">Amount</th><th>Paid by</th></tr></thead>
      <tbody>${data.rows.map(r => `<tr><td class="name">${esc(r.computer)}</td><td>${esc(r.customer)}</td><td>${clock(r.startedAt)}</td>
        <td>${r.endedAt ? clock(r.endedAt) : '<span class="pill inuse">Running</span>'}</td>
        <td class="num">${r.billedMinutes ?? ''}</td><td class="num">${r.amount != null ? money(r.amount) : ''}</td>
        <td>${esc(r.method ?? '')}${r.reference ? `<span class="meta">${esc(r.reference)}</span>` : ''}</td></tr>`).join('')}</tbody></table>`
      : '<p class="empty">No sessions on this day.</p>'}</div>
    <p class="total">${money(data.total)} taken</p>`;
  $('#session-date').addEventListener('change', e => attempt(() => renderSessions(e.target.value)));
}

/* ---------- Access rules ---------- */
async function renderRules() {
  const rules = await api('/rules');
  const list = kind => {
    const items = rules.filter(r => r.kind === kind);
    return items.length
      ? `<ul class="rule-list">${items.map(r => `<li><span>${esc(r.value)}</span><button class="btn small" data-act="delete-rule" data-id="${r.id}" aria-label="Remove ${esc(r.value)}">Remove</button></li>`).join('')}</ul>`
      : '<p class="sub">Nothing blocked yet.</p>';
  };
  $('#view').innerHTML = `
    <header class="page-head"><div><h1>Access rules</h1><p class="sub">Rules apply to every connected computer and are re-sent when one reconnects</p></div></header>
    <div class="split">
      <section class="panel"><h2>Blocked websites</h2>
        <form class="inline-form" data-form="rule" data-kind="site"><input name="value" placeholder="facebook.com" aria-label="Website to block" required><button class="btn primary" type="submit">Block site</button></form>
        <p class="form-error" role="alert"></p>${list('site')}</section>
      <section class="panel"><h2>Blocked programs</h2>
        <form class="inline-form" data-form="rule" data-kind="app"><input name="value" placeholder="steam" aria-label="Program to block" required><button class="btn primary" type="submit">Block program</button></form>
        <p class="form-error" role="alert"></p>${list('app')}</section>
    </div>`;
}

/* ---------- Network ---------- */
async function renderNetwork() {
  $('#view').innerHTML = `
    <header class="page-head"><div><h1>Network</h1><p class="sub">Find devices on this laptop's subnet and register them as cafe computers</p></div>
      <div class="head-actions"><button class="btn primary" data-act="scan">Scan network</button></div></header>
    <div id="scan-result"><p class="empty">Run a scan to list the devices that answer on your network.</p></div>`;
}

async function runScan(button) {
  button.disabled = true;
  button.textContent = 'Scanning...';
  try {
    const data = await api('/network/scan');
    $('#scan-result').innerHTML = data.hosts.length ? `<div class="table-wrap"><table>
      <thead><tr><th>IP address</th><th>MAC address</th><th>Host name</th><th>Status</th><th></th></tr></thead>
      <tbody>${data.hosts.map(h => `<tr><td class="name">${esc(h.ipAddress)}</td><td>${esc(h.macAddress)}</td><td>${esc(h.hostName ?? '')}</td>
        <td>${h.registered ? '<span class="pill inuse">Registered</span>' : '<span class="pill offline">Not registered</span>'}</td>
        <td class="actions">${h.registered ? '' : `<button class="btn small primary" data-act="adopt" data-mac="${esc(h.macAddress)}" data-name="${esc((h.hostName ?? '').split('.')[0])}">Add as computer</button>`}</td></tr>`).join('')}</tbody></table></div>
      <p class="sub">${esc(data.note)}</p>` : `<p class="empty">${esc(data.note)}. No devices answered.</p>`;
  } catch (error) { toast(error.message, 'error'); }
  button.disabled = false;
  button.textContent = 'Scan network';
}

/* ---------- Admins ---------- */
async function renderAdmins() {
  const admins = await api('/admins');
  $('#view').innerHTML = `
    <header class="page-head"><div><h1>Admins</h1><p class="sub">People who can sign in to this dashboard</p></div></header>
    <div class="split">
      <section class="panel"><h2>Administrators</h2>
        <ul class="rule-list">${admins.map(a => `<li><span>${esc(a.username)}</span><button class="btn small danger" data-act="delete-admin" data-id="${a.id}" aria-label="Remove ${esc(a.username)}">Remove</button></li>`).join('')}</ul>
        <form data-form="admin" class="stack">
          <label>Username<input name="username" autocomplete="off" required></label>
          <label>Password <span class="hint">at least 10 characters</span><input name="password" type="password" autocomplete="new-password" minlength="10" required></label>
          <p class="form-error" role="alert"></p><button class="btn primary" type="submit">Add admin</button></form></section>
      <section class="panel"><h2>Change your password</h2>
        <form data-form="password" class="stack">
          <label>Current password<input name="current" type="password" autocomplete="current-password" required></label>
          <label>New password<input name="next" type="password" autocomplete="new-password" minlength="10" required></label>
          <p class="form-error" role="alert"></p><button class="btn primary" type="submit">Save password</button></form></section>
    </div>`;
}

/* ---------- Dialogs and actions ---------- */
let activeSessionId = null;

function openDialog(id) {
  const dialog = $(id);
  const error = $('.form-error', dialog);
  if (error) error.textContent = '';
  dialog.showModal();
  return dialog;
}
const computerById = id => state.floor.computers.find(c => c.id === Number(id));

async function startSessionDialog(computerId) {
  const computer = computerById(computerId);
  const customers = await api('/customers');
  const select = $('#start-customer');
  select.innerHTML = '<option value="">New customer</option>' + customers.map(c => `<option value="${c.id}">${esc(c.fullName)}${c.phone ? ' (' + esc(c.phone) + ')' : ''}</option>`).join('');
  $('#start-new').hidden = false;
  $('#start-computer').textContent = `${computer.name} will unlock as soon as you start.`;
  const dialog = openDialog('#dlg-start');
  dialog.dataset.computerId = computer.id;
  $('input[name=fullName]', dialog).value = '';
  $('input[name=phone]', dialog).value = '';
}
$('#start-customer').addEventListener('change', e => { $('#start-new').hidden = e.target.value !== ''; });

async function endSessionDialog(sessionId) {
  const preview = await api(`/sessions/${sessionId}/preview`);
  activeSessionId = sessionId;
  $('#end-summary').textContent = `${preview.customer} on ${preview.computer}, ${preview.minutes} billed minutes`;
  $('#end-amount').textContent = money(preview.amount);
  $('#end-method').value = 'Cash';
  $('#end-ref-wrap').hidden = true;
  $('#end-ref').value = '';
  openDialog('#dlg-end');
}
$('#end-method').addEventListener('change', e => { $('#end-ref-wrap').hidden = e.target.value === 'Cash'; });

async function sendCommand(name, argument) {
  const ids = [...state.selected];
  const result = await api('/computers/command', { method: 'POST', body: { ids, name, argument } });
  const parts = [];
  if (result.sent) parts.push(`${result.sent} sent`);
  if (result.queued) parts.push(`${result.queued} queued until they reconnect`);
  toast(parts.join(', ') || 'Nothing was sent', result.sent || result.queued ? 'info' : 'error');
  result.skipped.forEach(reason => toast(reason, 'error'));
  await loadFloor();
}

document.addEventListener('click', async event => {
  const target = event.target.closest('[data-act]');
  if (!target) return;
  const { act, id, command } = target.dataset;
  const handlers = {
    'close-dialog': () => target.closest('dialog').close(),
    logout: async () => { await api('/logout', { method: 'POST' }).catch(() => {}); showLogin(); },
    'add-computer': () => { $('#dlg-computer form').reset(); openDialog('#dlg-computer'); },
    'start-session': () => startSessionDialog(id),
    'end-session': () => endSessionDialog(id),
    'remove-computer': async () => {
      const computer = computerById(id);
      if (!confirm(`Remove ${computer.name} from the cafe? Its MAC address will no longer be accepted.`)) return;
      await api(`/computers/${id}`, { method: 'DELETE' });
      toast(`${computer.name} removed`);
      await loadFloor();
    },
    command: async () => {
      const names = [...state.selected].map(i => computerById(i)?.name).filter(Boolean);
      if (['restart', 'shutdown'].includes(command)) {
        const busy = [...state.selected].map(computerById).filter(c => c?.session).map(c => c.name);
        const warning = busy.length ? `\n\n${busy.join(', ')} ${busy.length > 1 ? 'have' : 'has'} a customer logged in.` : '';
        if (!confirm(`${command === 'restart' ? 'Restart' : 'Shut down'} ${names.join(', ')}?${warning}`)) return;
      }
      await sendCommand(command);
    },
    software: () => {
      const names = [...state.selected].map(i => computerById(i)?.name).filter(Boolean);
      $('#software-targets').textContent = `For ${names.join(', ')}`;
      $('#dlg-software form').reset();
      openDialog('#dlg-software');
    },
    'delete-rule': async () => { await api(`/rules/${id}`, { method: 'DELETE' }); await renderRules(); },
    'delete-admin': async () => { if (confirm('Remove this admin account?')) { await api(`/admins/${id}`, { method: 'DELETE' }); await renderAdmins(); } },
    scan: () => runScan(target),
    adopt: () => {
      const form = $('#dlg-computer form');
      form.reset();
      form.elements.macAddress.value = target.dataset.mac;
      form.elements.name.value = target.dataset.name || '';
      openDialog('#dlg-computer');
    }
  };
  await attempt(handlers[act]);
});

document.addEventListener('change', event => {
  const box = event.target;
  if (box.matches('[data-select]')) {
    box.checked ? state.selected.add(Number(box.dataset.select)) : state.selected.delete(Number(box.dataset.select));
    drawFloor();
  } else if (box.matches('[data-select-all]')) {
    state.selected = box.checked ? new Set(state.floor.computers.map(c => c.id)) : new Set();
    drawFloor();
  }
});

document.addEventListener('submit', async event => {
  const form = event.target.closest('[data-form]');
  if (!form) return;
  event.preventDefault();
  const values = Object.fromEntries(new FormData(form));
  const error = $('.form-error', form);
  if (error) error.textContent = '';
  const dialog = form.closest('dialog');
  try {
    switch (form.dataset.form) {
      case 'start': {
        const customerId = values.customerId ? Number(values.customerId) : null;
        await api('/sessions/start', { method: 'POST', body: { computerId: Number(dialog.dataset.computerId), customerId, fullName: values.fullName, phone: values.phone } });
        toast('Session started');
        break;
      }
      case 'end': {
        const bill = await api(`/sessions/${activeSessionId}/end`, { method: 'POST', body: { method: values.method, reference: values.reference } });
        toast(`${money(bill.amount)} recorded by ${values.method}. Computer locked.`);
        break;
      }
      case 'computer':
        await api('/computers', { method: 'POST', body: { name: values.name, macAddress: values.macAddress } });
        toast(`${values.name} added. Start the agent on it to bring it online.`);
        break;
      case 'software':
        await sendCommand(values.name, values.argument);
        break;
      case 'rule':
        await api('/rules', { method: 'POST', body: { kind: form.dataset.kind, value: values.value } });
        await renderRules();
        return;
      case 'admin':
        await api('/admins', { method: 'POST', body: values });
        toast('Admin added');
        await renderAdmins();
        return;
      case 'password':
        await api('/admins/password', { method: 'POST', body: values });
        toast('Password changed');
        form.reset();
        return;
    }
    dialog?.close();
    if (state.view === 'floor') await loadFloor();
  } catch (failure) {
    if (error) error.textContent = failure.message; else toast(failure.message, 'error');
  }
});

/* ---------- Boot ---------- */
(async () => {
  const response = await fetch('/api/me', { credentials: 'same-origin' });
  if (response.ok) await enterApp((await response.json()).username);
  else showLogin();
})();
