// Daily Tracker front end. One script, no external code. Everything a person sees is filtered by their permissions.

const KIND = { work: 'Work', fix: 'Bug fix', feature: 'Feature progress', note: 'Note', blocker: 'Blocker' };
const STEPS = {
  started: 'Started', finished: 'Finished', 'given-for-testing': 'Given for testing', reworked: 'Reworked',
  'pre-production': 'Pre-production testing', 'user-acceptance': 'User acceptance',
  'moved-to-production': 'Moved to production', 'client-confirmed': 'Client confirmed', 'client-feedback': 'Client feedback',
};
const STATUS = { open: 'Open', 'in-progress': 'In progress', fixed: 'Fixed', done: 'Done' };
const STAGE_STATUS = { 'not-started': 'Not started', 'in-progress': 'In progress', completed: 'Completed' };
const PROJECT_ROLES = { owner: 'Owner', lead: 'Lead', developer: 'Developer', tester: 'Tester', 'uat-approver': 'UAT approver', observer: 'Observer' };
const CHANNELS = { call: 'Call', email: 'Email', meeting: 'Meeting', visit: 'Visit', portal: 'Portal' };
const SEVERITY = ['low', 'medium', 'high', 'critical'];
const PRIORITY = ['low', 'medium', 'high', 'urgent'];
// The written case for a feature, bug or enhancement. Fields marked bug only appear on bugs.
const BRIEF = [
  ['reason', 'Reason', 'Why this is being raised.'],
  ['fixNeeded', 'What needs to be fixed or changed', 'The specific thing to fix, build or change.'],
  ['businessCase', 'Business case', 'Who benefits, what it saves or earns, and what happens if it is not done.'],
  ['acceptanceCriteria', 'Acceptance criteria', 'How everyone will know it is finished.'],
  ['stepsToReproduce', 'Steps to reproduce', 'The steps that make it happen.', 'bug'],
  ['expectedResult', 'Expected result', 'What should have happened.', 'bug'],
  ['actualResult', 'Actual result', 'What happened instead.', 'bug'],
  ['environment', 'Environment', 'Where it was seen, for example production, Chrome on Windows.', 'bug'],
];
const QUESTIONS = {
  consulted_customer: { label: 'Have you consulted the client for this stage?', type: 'choice', options: [['yes', 'Yes'], ['partly', 'Partly'], ['no', 'No']], help: 'Record the real conversation: who, when, and how.' },
  timing_agreed: { label: 'Has the timing been agreed with the client?', type: 'choice', options: [['yes', 'Yes'], ['no', 'No']], help: 'Start date, delivery date, and any constraints.' },
  timing_detail: { label: 'Agreed dates and constraints', type: 'text', help: 'For example: start 05 Nov, delivery 19 Nov 10:00 IST.' },
  acceptance: { label: 'Has the client given acceptance?', type: 'choice', options: [['accepted', 'Accepted'], ['pending', 'Pending'], ['rejected', 'Rejected']], help: 'Accepted means agreed in writing.' },
  acceptance_name: { label: 'Who accepted, and when', type: 'text', help: 'The name of the person the client authorised.' },
  acceptance_comment: { label: "Client's comment on the acceptance", type: 'text', help: 'Any condition or remark attached to the decision.' },
  customer_statements: { label: 'What did the client explicitly say?', type: 'text', help: 'Quote the client where you can.' },
  customer_mentions: { label: 'What else did the client mention or hint at?', type: 'text', help: 'Concerns, comparisons, budget or deadline pressure.' },
  bug_notes: { label: 'Notes on the bugs raised in this stage', type: 'text', help: 'What the client saw, and what is still unclear.' },
};
const QUESTION_ORDER = ['consulted_customer', 'timing_agreed', 'timing_detail', 'acceptance', 'acceptance_name', 'acceptance_comment', 'customer_statements', 'customer_mentions', 'bug_notes'];

const app = document.getElementById('app');
const nav = document.getElementById('nav');
const who = document.getElementById('who');
const logoutBtn = document.getElementById('logout');

// ---------- State ----------
let token = readToken();
let me = null;          // { id, name, role }
let perms = new Set();  // what this person may do
let meta = null;        // { today, lateAfter, timeZone, openSession }
let people = [];        // everyone active: { id, name, role }
let projects = [];      // { id, name, deadline, ... }
let items = [];         // every feature, bug and task that this person can see

const can = p => perms.has(p);
const isCustomer = () => me?.role === 'customer';

function readToken() { try { return sessionStorage.getItem('dt-token'); } catch { return null; } }
function writeToken(t) {
  token = t;
  try { t ? sessionStorage.setItem('dt-token', t) : sessionStorage.removeItem('dt-token'); } catch { /* storage blocked */ }
}

// ---------- Small helpers ----------
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const $ = (sel, root = app) => root.querySelector(sel);
const $$ = (sel, root = app) => [...root.querySelectorAll(sel)];
const personName = id => (people.find(p => p.id === id) || { name: 'Former member' }).name;
const projectName = id => (projects.find(p => p.id === id) || { name: '—' }).name;
const itemById = id => items.find(i => i.id === id);
const customers = () => people.filter(p => p.role === 'customer');
const teamPeople = () => people.filter(p => p.role !== 'customer');
const today = () => meta.today;
const dayAfter = (iso, n) => { const d = new Date(iso + 'T00:00:00'); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };
const daysBetween = (a, b) => Math.round((new Date(b + 'T00:00:00') - new Date(a + 'T00:00:00')) / 864e5);
const fmtDate = iso => iso ? new Date(iso.length === 10 ? iso + 'T00:00:00' : iso).toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' }) : '—';
const fmtDT = iso => iso ? new Date(iso).toLocaleString([], { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' }) : '—';
const fmtTime = iso => iso ? new Date(iso).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : '—';
// Durations are shown in the largest sensible unit, so "2 h 15 min" reads faster than "135 min".
const fmtMinutes = m => {
  if (m == null) return 'ongoing';
  if (m < 1) return '< 1 min';
  if (m < 60) return `${Math.round(m)} min`;
  if (m < 60 * 48) return `${Math.floor(m / 60)} h ${Math.round(m % 60)} min`;
  return `${Math.round(m / 1440)} days`;
};
const tag = (text, cls = '') => `<span class="tag ${cls}">${esc(text)}</span>`;
const opts = (list, selected = '', empty = '') =>
  (empty ? `<option value="">${esc(empty)}</option>` : '') +
  list.map(([v, l]) => `<option value="${esc(v)}" ${String(v) === String(selected ?? '') ? 'selected' : ''}>${esc(l)}</option>`).join('');
const field = (label, inner, help = '') =>
  `<div class="field"><span class="lbl">${esc(label)}</span>${inner}${help ? `<span class="help">${esc(help)}</span>` : ''}</div>`;
const card = (title, body, extra = '') => `<section class="card"><h2>${esc(title)}</h2>${extra}${body}</section>`;
const collapsible = (title, body, open = true, note = '') =>
  `<details class="section" ${open ? 'open' : ''}><summary><span>${esc(title)}</span>${note ? `<small class="muted">${note}</small>` : ''}</summary><div class="section-body">${body}</div></details>`;
const pageHead = (title, what) => `<header class="page-head"><h1>${esc(title)}</h1><p class="muted">${esc(what)}</p></header>`;
const empty = text => `<p class="muted empty">${esc(text)}</p>`;

function toast(msg) {
  const t = document.createElement('div');
  t.className = 'toast';
  t.textContent = msg;
  document.body.appendChild(t);
  setTimeout(() => t.remove(), 3000);
}

// ---------- API ----------
async function api(method, path, body) {
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const data = await res.json().catch(() => ({}));
  if (res.status === 401 && token) { writeToken(null); location.reload(); }
  if (!res.ok) {
    const err = new Error(data.error || `Request failed (${res.status})`);
    err.missing = data.missing;
    throw err;
  }
  return data;
}

// Sends a file as the raw request body. The reply is returned whatever the status, so row problems can be listed.
async function upload(path, file) {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/octet-stream', Authorization: `Bearer ${token}` },
    body: file,
  });
  if (res.status === 401) { writeToken(null); location.reload(); }
  return { ok: res.ok, status: res.status, data: await res.json().catch(() => ({})) };
}

async function download(path, filename) {
  const res = await fetch(path, { headers: { Authorization: `Bearer ${token}` } });
  if (!res.ok) throw new Error(`Export failed (${res.status})`);
  const url = URL.createObjectURL(await res.blob());
  const a = Object.assign(document.createElement('a'), { href: url, download: filename });
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
}

// ---------- Voice to text (Chrome and Edge) ----------
const SpeechRec = window.SpeechRecognition || window.webkitSpeechRecognition;

// ---------- Tidying transcribed or typed text ----------
// Local and rule-based: no text leaves the browser. It fixes common speech and typing slips.
// It is not a full spell checker. It knows the frequent misspellings and contractions listed here.
// It runs after dictation, and stands in for Polish when the local model is not available.
const COMMON_FIXES = {
  teh: 'the', recieve: 'receive', seperate: 'separate', definately: 'definitely', occured: 'occurred',
  untill: 'until', wich: 'which', adress: 'address', accomodate: 'accommodate', begining: 'beginning',
  thier: 'their', wierd: 'weird', alot: 'a lot', becuase: 'because', beleive: 'believe', enviroment: 'environment',
  existance: 'existence', goverment: 'government', independant: 'independent', maintainance: 'maintenance',
  managment: 'management', neccessary: 'necessary', occassion: 'occasion', priviledge: 'privilege',
  recomend: 'recommend', refered: 'referred', succesful: 'successful', tommorow: 'tomorrow', truely: 'truly',
  wether: 'whether', writting: 'writing', comming: 'coming', sucess: 'success', accross: 'across',
  alright: 'all right', greatful: 'grateful', persue: 'pursue', calender: 'calendar', embarass: 'embarrass',
  dont: "don't", doesnt: "doesn't", didnt: "didn't", cant: "can't", wont: "won't", isnt: "isn't", arent: "aren't",
  wasnt: "wasn't", couldnt: "couldn't", shouldnt: "shouldn't", wouldnt: "wouldn't", thats: "that's",
  whats: "what's", theres: "there's", lets: "let's", im: "I'm", ive: "I've", youre: "you're", theyre: "they're",
};

function cleanSentence(s) {
  let t = s
    .replace(/\b(um+|uh+|erm+|hmm+|er)\b[,.]?\s*/gi, '')      // filler sounds
    .replace(/\b(\w+)(?:\s+\1\b)+/gi, '$1')                   // "the the" -> "the"
    .replace(/\b[A-Za-z]+\b/g, w => {                         // misspellings and contractions
      const fix = COMMON_FIXES[w.toLowerCase()];
      if (!fix) return w;
      return w[0] === w[0].toUpperCase() ? fix.charAt(0).toUpperCase() + fix.slice(1) : fix;
    })
    .replace(/\bi\b/g, 'I')                                   // the pronoun "I"
    .replace(/\s+([,.!?;:])/g, '$1')                          // no space before punctuation
    .replace(/([,;:])(?=[^\s\d])/g, '$1 ')                    // one space after punctuation
    .replace(/\s{2,}/g, ' ')
    .trim();
  if (!t) return '';
  t = t.charAt(0).toUpperCase() + t.slice(1);
  if (!/[.!?]$/.test(t)) t += '.';
  return t;
}

// Takes raw text (typed, or spoken and transcribed) and returns it as clean sentences.
// Three or more sentences are set as a list, one point per line, so it reads at a glance.
function tidyText(raw) {
  const pieces = [];
  for (const line of String(raw ?? '').split(/\n+/)) {
    const text = line.replace(/^\s*[-•*]\s+/, '').replace(/\s+/g, ' ').trim();
    if (text) pieces.push(...text.split(/(?<=[.!?])\s+/));
  }
  const cleaned = pieces.map(cleanSentence).filter(Boolean);
  if (cleaned.length === 0) return '';
  return cleaned.length >= 3 ? cleaned.map(s => `- ${s}`).join('\n') : cleaned.join(' ');
}

function bindVoice(root) {
  $$('textarea[data-voice]', root).forEach(el => {
    const tidy = document.createElement('button');
    tidy.type = 'button';
    tidy.className = 'mic';
    tidy.textContent = '✎ Polish text';
    tidy.title = 'Rewrite clearly, in travel technology terms, using the AI model on our own server. Check the result before saving.';
    const undo = document.createElement('button');
    undo.type = 'button';
    undo.className = 'mic';
    undo.textContent = '↩ Undo';
    undo.hidden = true;
    let before = '';
    undo.onclick = () => { el.value = before; undo.hidden = true; };
    tidy.onclick = async () => {
      const text = el.value.trim();
      if (!text) { toast('Write something first'); return; }
      tidy.disabled = true;
      tidy.textContent = '✎ Polishing…';
      before = el.value;
      try {
        const label = el.closest('.field')?.querySelector('.lbl')?.textContent || '';
        const r = await api('POST', '/api/text/polish', { text, field: label });
        // The person may have kept typing while the model worked. Their newer words win.
        if (el.value !== before) { toast('The text changed, so the polish was not applied'); return; }
        el.value = r.text;
        toast('Text polished. Check it before saving.');
      } catch {
        if (el.value !== before) return;
        el.value = tidyText(el.value);
        toast('The writing assistant is not available, so basic tidying was used');
      } finally {
        tidy.disabled = false;
        tidy.textContent = '✎ Polish text';
      }
      undo.hidden = false;
    };

    const btn = document.createElement('button');
    btn.type = 'button';
    btn.className = 'mic';
    if (!SpeechRec) {
      btn.disabled = true;
      btn.textContent = '🎤 Voice needs Chrome or Edge';
      el.after(undo);
      el.after(tidy);
      el.after(btn);
      return;
    }
    let rec = null;
    btn.textContent = '🎤 Speak';
    btn.onclick = () => {
      if (rec) { rec.stop(); return; }
      try {
        rec = new SpeechRec();
        rec.lang = navigator.language || 'en-US';
        rec.continuous = true;
        rec.interimResults = false;
        rec.onresult = e => {
          let said = '';
          for (let i = e.resultIndex; i < e.results.length; i++) if (e.results[i].isFinal) said += e.results[i][0].transcript;
          el.value = `${el.value.trim()} ${said.trim()}`.trim();
        };
        rec.onerror = e => toast(`Voice: ${e.error}`);
        rec.onend = () => {
          rec = null;
          btn.textContent = '🎤 Speak';
          btn.classList.remove('live');
          // Once dictation stops, the spoken text is cleaned up in place.
          if (el.value.trim()) el.value = tidyText(el.value);
        };
        rec.start();
        btn.textContent = '■ Stop';
        btn.classList.add('live');
      } catch {
        rec = null;
        toast('Could not start voice input.');
      }
    };
    el.after(undo);
    el.after(tidy);
    el.after(btn);
  });
}

// Submits a form to an endpoint, showing the server's message if it refuses.
function onSubmit(selector, handler, done) {
  const f = $(selector);
  if (!f) return;
  f.onsubmit = async e => {
    e.preventDefault();
    try {
      await handler(Object.fromEntries(new FormData(f)), f);
      if (done) toast(done);
      await refresh();
    } catch (err) {
      toast(err.message);
      if (err.missing?.length) showMissing(err.missing);
    }
  };
}

function showMissing(list) {
  toast(`Still to do: ${list.length} item(s). See the readiness list on the stage.`);
}

// Form values that come from a multi-select of checkboxes
const checked = (form, name) => $$(`input[name="${name}"]:checked`, form).map(i => i.value);

// ---------- Password generator (uses the browser's secure random source) ----------
function genPassword(length = 16) {
  const sets = ['ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnopqrstuvwxyz', '23456789', '!@#$%&*?'];
  const all = sets.join('');
  // Rejection sampling, so no character is favoured by the random numbers.
  const pick = max => {
    const b = new Uint32Array(1);
    const limit = Math.floor(0x100000000 / max) * max;
    let v;
    do { crypto.getRandomValues(b); v = b[0]; } while (v >= limit);
    return v % max;
  };
  const chars = sets.map(s => s[pick(s.length)]);          // at least one of each kind
  while (chars.length < length) chars.push(all[pick(all.length)]);
  for (let i = chars.length - 1; i > 0; i--) {              // shuffle so the kinds are not in fixed places
    const j = pick(i + 1);
    [chars[i], chars[j]] = [chars[j], chars[i]];
  }
  return chars.join('');
}

// A password box with Generate and Copy. Generated passwords are shown, so the admin can pass them on.
const pwField = name => `<div class="pw-row">
  <input type="password" name="${name}" minlength="12" maxlength="128" required autocomplete="new-password">
  <button type="button" class="ghost" data-gen>Generate</button>
  <button type="button" class="ghost" data-copy>Copy</button></div>`;

app.addEventListener('click', async e => {
  const gen = e.target.closest('[data-gen]');
  if (gen) {
    const input = gen.parentElement.querySelector('input');
    input.value = genPassword();
    input.type = 'text';
    return;
  }
  const copy = e.target.closest('[data-copy]');
  if (copy) {
    const input = copy.parentElement.querySelector('input');
    try { await navigator.clipboard.writeText(input.value); toast('Password copied'); }
    catch { toast('Could not copy. Select the password and copy it by hand.'); }
  }
});

// ---------- Session ----------
function showLogin(message = '') {
  nav.hidden = true;
  logoutBtn.hidden = true;
  who.textContent = '';
  app.innerHTML = `<section class="card narrow">
    <h1>Log in</h1>
    <form class="stack" id="login">
      ${field('Username', '<input name="username" autocomplete="username" required maxlength="64">')}
      ${field('Password', '<input name="password" type="password" autocomplete="current-password" required maxlength="128">')}
      <div class="actions"><button>Log in</button></div>
      <p class="error">${esc(message)}</p>
    </form></section>`;
  $('#login').onsubmit = async e => {
    e.preventDefault();
    try {
      const r = await api('POST', '/api/auth/login', Object.fromEntries(new FormData(e.target)));
      writeToken(r.token);
      await start();
    } catch (err) { showLogin(err.message); }
  };
}

async function loadAll() {
  const m = await api('GET', '/api/me');
  me = m.me;
  perms = new Set(m.permissions);
  meta = m;
  if (isCustomer()) {
    projects = (await api('GET', '/api/projects')).projects;
    return;
  }
  const [p, pr, it] = await Promise.all([
    api('GET', '/api/people'),
    api('GET', '/api/projects'),
    api('GET', '/api/items'),
  ]);
  people = p.people;
  projects = pr.projects;
  items = it.items;
}

async function start() {
  if (!token) return showLogin();
  try {
    await loadAll();
  } catch {
    writeToken(null);
    return showLogin('Your session ended. Please log in again.');
  }
  nav.hidden = false;
  logoutBtn.hidden = false;
  who.innerHTML = `<a href="#/account" class="who-link">${esc(`${me.name} · ${roleName(me.role)}${meta.openSession ? ' · logged in' : ''}`)}</a>`;
  buildNav();
  await render();
}

function roleName(key) { return key === 'admin' ? 'Administrator' : key === 'manager' ? 'Manager' : key === 'member' ? 'Team member' : key === 'customer' ? 'Client' : key; }

async function refresh() {
  await loadAll();
  await render();
}

logoutBtn.onclick = async () => {
  try { await api('POST', '/api/auth/logout'); } catch { /* token may already be gone */ }
  writeToken(null);
  location.reload();
};

// ---------- Navigation: only the pages this person can use ----------
const PAGES = [
  { key: 'home', label: 'Dashboard', group: 'My work', show: () => !isCustomer() },
  { key: 'day', label: 'My day', group: 'My work', show: () => can('log.work') && !isCustomer() },
  { key: 'tasks', label: 'Tasks', group: 'My work', show: () => can('team.view') },
  { key: 'projects', label: 'Projects', group: 'Projects', show: () => can('team.view') },
  { key: 'work', label: 'Epics, stories & bugs', group: 'Work', show: () => can('team.view') },
  { key: 'sprints', label: 'Sprints', group: 'Work', show: () => can('team.view') },
  { key: 'search', label: 'Search items', group: 'Work', show: () => can('team.view') },
  { key: 'team', label: 'Team day', group: 'Team', show: () => can('team.view') },
  { key: 'morning', label: 'Morning report', group: 'Team', show: () => can('reports.team') },
  { key: 'insights', label: 'Insights', group: 'Team', show: () => can('reports.team') },
  { key: 'clients', label: 'Clients', group: 'Clients', show: () => can('team.view') },
  { key: 'reports', label: 'Reports', group: 'Reports', show: () => can('reports.team') || can('reports.management') || can('reports.export') },
  { key: 'products', label: 'Products', group: 'Admin', show: () => can('team.view') },
  { key: 'customers', label: 'Client access', group: 'Admin', show: () => can('team.view') },
  { key: 'checklists', label: 'Checklists', group: 'Admin', show: () => can('team.view') },
  { key: 'ai', label: 'AI models', group: 'Admin', show: () => can('ai.manage') },
  { key: 'users', label: 'Users', group: 'Admin', show: () => can('users.manage') },
  { key: 'roles', label: 'Roles', group: 'Admin', show: () => can('roles.manage') },
  { key: 'audit', label: 'Audit trail', group: 'Admin', show: () => can('audit.view') },
  { key: 'portal', label: 'My projects', group: 'Client', show: () => can('portal.use') },
  { key: 'account', label: 'My account', group: 'Account', show: () => true },
];

// The header shows the main areas, and three submenus so it stays on one line: Work, Team and Admin.
const MAIN_NAV = ['home', 'day', 'tasks', 'projects', 'clients',
  { menu: 'Work', items: ['work', 'sprints', 'search'] },
  { menu: 'Team', items: ['team', 'morning', 'insights'] },
  'reports',
  { menu: 'Admin', items: ['products', 'customers', 'checklists', 'ai', 'users', 'roles', 'audit'] },
  'portal'];

function buildNav() {
  const shown = new Set(PAGES.filter(p => p.show()).map(p => p.key));
  const link = key => {
    const p = PAGES.find(x => x.key === key);
    return `<a href="#/${p.key}" data-page="${p.key}" class="${p.group === 'Clients' ? 'nav-clients' : ''}">${esc(p.label)}</a>`;
  };
  nav.innerHTML = MAIN_NAV.map(entry => {
    if (typeof entry === 'string') return shown.has(entry) ? link(entry) : '';
    const kids = entry.items.filter(k => shown.has(k));
    return kids.length ? `<details class="nav-menu"><summary>${esc(entry.menu)}</summary><div class="nav-drop">${kids.map(link).join('')}</div></details>` : '';
  }).join('');
}

// A submenu closes when a link in it is chosen, or when the person clicks elsewhere.
nav.addEventListener('click', e => {
  if (e.target.closest('a')) nav.querySelectorAll('details[open]').forEach(d => { d.open = false; });
});
document.addEventListener('click', e => {
  if (!nav.contains(e.target)) nav.querySelectorAll('details[open]').forEach(d => { d.open = false; });
});

// ---------- Routing ----------
function parseRoute() {
  const [pathPart, query = ''] = location.hash.replace(/^#\/?/, '').split('?');
  const [page = '', id = null] = pathPart.split('/');
  return { page, id, params: new URLSearchParams(query) };
}

const VIEWS = {
  '': viewHome, home: viewHome, day: viewToday, tasks: viewTasks, item: viewItem, projects: viewProjects, project: viewProject,
  products: viewProducts, checklists: viewChecklists, ai: viewAi,
  sprints: viewSprints, work: viewWork, team: viewTeam, morning: viewMorning, search: viewSearch, insights: viewInsights, clients: viewClientList, client: viewClient,
  customers: viewCustomers, reports: viewReports,
  users: viewUsers, roles: viewRoles, audit: viewAudit, portal: viewPortal, portalProject: viewPortalProject,
  account: viewAccount,
};

async function render() {
  if (!token) return;
  let { page, id, params } = parseRoute();
  if (isCustomer() && page !== 'portal' && page !== 'portalProject' && page !== 'account') {
    location.hash = '#/portal';
    return;
  }
  if (isCustomer() && page === 'project') page = 'portalProject';
  if (page === '' && isCustomer()) page = 'portal';
  nav.querySelectorAll('a').forEach(a => a.classList.toggle('on', a.dataset.page === page || (page === 'item' && a.dataset.page === 'tasks') || (page === 'project' && a.dataset.page === 'projects') || (page === 'client' && a.dataset.page === 'clients') || (page === 'portalProject' && a.dataset.page === 'portal')));
  // A submenu's title is highlighted while one of its pages is open.
  nav.querySelectorAll('details.nav-menu').forEach(d => d.querySelector('summary').classList.toggle('on', !!d.querySelector('a.on')));
  const view = VIEWS[page] || viewToday;
  try {
    await view(id, params);
    // Bar widths are set from script, because the Content-Security-Policy blocks inline style attributes.
    $$('[data-w]').forEach(el => { el.style.width = `${el.dataset.w}%`; });
    $$('[data-left]').forEach(el => { el.style.left = `${el.dataset.left}%`; });
  } catch (err) {
    app.innerHTML = `<p class="error">${esc(err.message)}</p>`;
  }
}
window.addEventListener('hashchange', render);

// ---------- Shared pieces ----------
function logForm(preItem = '') {
  const open = items.filter(i => ['open', 'in-progress'].includes(i.status));
  return `<form class="stack" data-log>
    <div class="grid3">
      ${field('What kind of work', `<select name="kind">${opts(Object.entries(KIND))}</select>`)}
      ${field('Linked to', `<select name="itemId">${opts(open.map(i => [i.id, `${i.type}: ${i.title}`]), preItem, '— nothing in particular —')}</select>`)}
      ${field('Hours', '<input name="hours" type="number" min="0" max="24" step="0.25" placeholder="0">')}
    </div>
    ${field('What did you do today?', '<textarea name="text" rows="3" maxlength="5000" data-voice required placeholder="Describe the work, or press Speak"></textarea>')}
    <div class="actions"><button>Save my log</button></div>
  </form>`;
}

function logList(logs, own = true) {
  if (!logs.length) return empty('Nothing logged yet.');
  return `<ul class="logs">${logs.map(l => {
    const item = l.itemId && itemById(l.itemId);
    return `<li class="kind-${esc(l.kind)}">
      <div class="meta">${tag(KIND[l.kind] || l.kind)}${l.hours ? tag(`${l.hours} h`) : ''}
        ${item ? `<a href="#/item/${item.id}">${esc(item.type)}: ${esc(item.title)}</a>` : ''}</div>
      <p>${esc(l.text)}</p>
      <small class="muted">${esc(personName(l.userId))} · ${fmtTime(l.createdAt)}${own && l.userId === me.id ? ` · <button class="link" data-del-log="${l.id}">delete</button>` : ''}</small>
    </li>`;
  }).join('')}</ul>`;
}

function taskRows(list) {
  if (!list.length) return empty('Nothing here.');
  return `<div class="scroll"><table><thead><tr>
    <th>Title</th><th>Project</th><th>Assigned to</th><th>Assigned by</th><th>Start</th><th>Due</th><th>Status</th></tr></thead><tbody>
    ${list.map(i => {
      const late = i.dueDate && i.dueDate < today() && !['fixed', 'done'].includes(i.status);
      return `<tr>
        <td><a href="#/item/${i.id}">${esc(i.title)}</a>${i.storyPoints ? ` ${tag(`${i.storyPoints} pts`)}` : ''}</td>
        <td>${esc(projectName(i.projectId))}</td>
        <td>${i.assignees.length ? i.assignees.map(a => `<span class="person">${esc(a.name)}</span>`).join(' ') : '<span class="muted">Nobody yet</span>'}</td>
        <td>${i.assignees.length ? [...new Set(i.assignees.map(a => a.assignedByName))].map(n => esc(n)).join(', ') : '<span class="muted">—</span>'}</td>
        <td>${fmtDate(i.startDate)}</td>
        <td class="${late ? 'late' : ''}">${fmtDate(i.dueDate)}${late ? ' · overdue' : ''}</td>
        <td>${tag(STATUS[i.status] || i.status, ['fixed', 'done'].includes(i.status) ? 'ok' : '')}</td>
      </tr>`;
    }).join('')}</tbody></table></div>`;
}

function bugRows(list) {
  if (!list.length) return empty('No bugs here.');
  return `<div class="scroll"><table><thead><tr><th>Bug</th><th>Project</th><th>Feature</th><th>Severity</th><th>Status</th><th>Raised by</th></tr></thead><tbody>
    ${list.map(b => {
      const f = itemById(b.parentId);
      return `<tr>
        <td><a href="#/item/${b.id}">${esc(b.title)}</a></td>
        <td>${esc(projectName(b.projectId))}</td>
        <td>${f ? `<a href="#/item/${f.id}">${esc(f.title)}</a>` : '<span class="muted">—</span>'}</td>
        <td>${tag(b.severity || '', `sev-${b.severity}`)}</td>
        <td>${tag(STATUS[b.status] || b.status, ['fixed', 'done'].includes(b.status) ? 'ok' : '')}</td>
        <td>${b.source === 'customer' ? tag('Client', 'ok') : esc(b.assignees[0]?.name || '')}</td>
      </tr>`;
    }).join('')}</tbody></table></div>`;
}

function sprintOptions(projectId, selected = '') {
  return opts(sprintsCache.filter(s => !projectId || s.projectId === projectId).map(s => [s.id, s.name]), selected, '— backlog —');
}
let sprintsCache = [];

// ---------- Dashboard: the landing page after login ----------
// Shows only what is assigned to you, or to someone below you in the reporting line.
// The developer's own view: today's tasks, what was completed yesterday (with the time), and what is still pending.
function myWorkHtml(w) {
  const rows = (list, withAt) => {
    if (!list.length) return empty('Nothing here.');
    return `<div class="scroll"><table><thead><tr><th>Title</th><th>Project</th><th>Status</th><th>Due</th>${withAt ? '<th>Finished at</th>' : ''}</tr></thead><tbody>
      ${list.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a>${i.acceptanceCriteria ? `<br><span class="muted">Accept when: ${esc(i.acceptanceCriteria)}</span>` : ''}</td>
        <td>${esc(i.project)}</td><td>${tag(STATUS[i.status] || i.status)}</td><td>${fmtDate(i.dueDate)}</td>
        ${withAt ? `<td>${fmtDT(i.at)}</td>` : ''}</tr>`).join('')}
      </tbody></table></div>`;
  };
  return `<section class="card">
    ${card(`Today's tasks (${w.todayTasks.length})`, rows(w.todayTasks, false))}
    ${card(`Completed yesterday, ${fmtDate(w.yesterday)} (${w.completedYesterday.length})`, rows(w.completedYesterday, true))}
    ${card(`Pending (${w.pending.length})`, rows(w.pending, false))}
  </section>`;
}

async function viewHome() {
  const d = await api('GET', '/api/dashboard');
  const mine = await api('GET', '/api/me/work');
  const kindTile = (label, row) => `<div class="kpi">
    <b>${row.pending}</b><span>${esc(label)} pending</span>
    <span class="bar small"><i data-w="${row.percentAchieved}"></i></span>
    <span class="muted">${row.achieved} achieved · ${row.percentAchieved}%</span></div>`;

  const totalPending = d.achievement.reduce((s, r) => s + r.pending, 0);
  const totalAchieved = d.achievement.reduce((s, r) => s + r.achieved, 0);
  const overallPct = totalPending + totalAchieved === 0 ? 0 : Math.round(100 * totalAchieved / (totalPending + totalAchieved));

  const stageRows = d.projectStages.map(s => `<tr><td>${esc(s.stage)}</td><td>${s.notStarted}</td><td>${s.inProgress}</td><td>${s.completed}</td></tr>`).join('');
  const taskRows2 = d.taskStages.map(s => `<tr><td>${esc(s.label)}</td><td>${s.count}</td></tr>`).join('');
  const peopleRows = d.people.map(p => `<tr><td>${esc(p.name)}</td><td>${p.pendingTasks}</td><td>${p.pendingBugs}</td><td>${p.pendingFeatures}</td><td class="${p.overdue ? 'late' : ''}">${p.overdue}</td></tr>`).join('');

  app.innerHTML = pageHead(`Welcome, ${me.name}`, `Today is ${fmtDate(d.today)}. Everything below is limited to your own work and the work of people reporting to you.`) + `
    ${myWorkHtml(mine)}
    <section class="card">
      <h2>Overall: ${overallPct}% achieved</h2>
      <span class="bar"><i data-w="${overallPct}"></i></span>
      <p class="muted">${totalAchieved} achieved · ${totalPending} pending · ${d.overdue} overdue</p>
    </section>
    <section class="card"><h2>Pending and achieved, by type</h2>
      <div class="kpis">${d.achievement.map(r => kindTile(r.label, r)).join('')}</div>
    </section>
    ${collapsible('Which stage the work is in: project stages', `<div class="scroll"><table><thead><tr><th>Stage</th><th>Not started</th><th>In progress</th><th>Completed</th></tr></thead><tbody>${stageRows || '<tr><td colspan="4" class="muted">No projects assigned to you.</td></tr>'}</tbody></table></div>`, true)}
    ${collapsible('Which stage the work is in: tasks', `<div class="scroll"><table><thead><tr><th>Status</th><th>Tasks</th></tr></thead><tbody>${taskRows2}</tbody></table></div>`, true)}
    ${d.people.length ? collapsible(`People reporting to you (${d.people.length})`, `<div class="scroll"><table><thead><tr><th>Name</th><th>Pending tasks</th><th>Pending bugs</th><th>Pending features</th><th>Overdue</th></tr></thead><tbody>${peopleRows}</tbody></table></div>`, true) : ''}
    <section class="card"><h2>Go to</h2>
      <div class="row"><a href="#/tasks?show=mine">My open tasks</a> · <a href="#/projects">Projects</a> · <a href="#/work?show=bugs">Bugs</a> · <a href="#/day">Log today</a></div>
    </section>`;

  $$('[data-w]').forEach(el => { el.style.width = `${el.dataset.w}%`; });
}

// ---------- My day ----------
async function viewToday() {
  const day = await api('GET', `/api/day?date=${today()}`);
  const att = day.attendance.find(a => a.userId === me.id);
  const mine = day.logs.filter(l => l.userId === me.id);
  const presented = day.presented.some(p => p.userId === me.id);
  const myTasks = items.filter(i => i.type === 'task' && i.assignees.some(a => a.userId === me.id) && !['fixed', 'done'].includes(i.status));
  const work = await api('GET', '/api/me/work');

  app.innerHTML = pageHead('My day', 'Check in happens when you log in. Write what you did here, then present your day.') + `
    <section class="card">
      <h2>Today · ${fmtDate(today())}</h2>
      <p>${att?.firstLogin
        ? `Logged in at <b>${fmtTime(att.firstLogin)}</b> · ${att.minutes} min so far · ${badge(att.status)}`
        : 'You are not logged in yet.'}</p>
      <p>${presented
        ? `${tag('Presented', 'ok')} Your day is locked. Ask a manager if something must change.`
        : `<button id="present" class="ghost">Present my day</button> <span class="muted">Locks your log for today.</span>`}</p>
    </section>
    ${myWorkHtml(work)}
    ${card('Log what you did', logForm())}
    ${card(`My log today (${mine.length})`, logList(mine))}
    ${card(`My open tasks (${myTasks.length})`, myTasks.length ? taskRows(myTasks) : empty('No open tasks are assigned to you.'))}`;

  bindCommon();
  const p = $('#present');
  if (p) p.onclick = async () => {
    try { await api('POST', `/api/day/${today()}/presented`); toast('Day presented'); await refresh(); } catch (err) { toast(err.message); }
  };
}

function badge(s) {
  const label = { present: 'Present', late: 'Late', absent: 'Absent' }[s] || s;
  return `<span class="badge ${esc(s)}">${esc(label)}</span>`;
}

// Things every page with a log or a list shares.
function bindCommon(root = app) {
  bindVoice(root);
  const logF = $('[data-log]', root);
  if (logF) {
    logF.onsubmit = async e => {
      e.preventDefault();
      try {
        await api('POST', '/api/logs', Object.fromEntries(new FormData(logF)));
        toast('Logged');
        await refresh();
      } catch (err) { toast(err.message); }
    };
  }
  $$('[data-del-log]', root).forEach(b => {
    b.onclick = async () => {
      if (!confirm('Delete this log entry?')) return;
      try { await api('DELETE', `/api/logs/${b.dataset.delLog}`); await refresh(); } catch (err) { toast(err.message); }
    };
  });
  $$('[data-day]', root).forEach(el => {
    el.onchange = () => { if (el.value) location.hash = `#/${el.dataset.day}?date=${el.value}`; };
  });
}

function dayPicker(date, page) {
  return `<label class="row"><span class="lbl">Day</span><input type="date" class="auto" value="${esc(date)}" data-day="${esc(page)}"></label>`;
}

// ---------- Tasks: assign to one or several people, see who has what ----------
async function viewTasks(_, params) {
  const filter = params.get('show') || 'open';
  const all = items.filter(i => i.type === 'task');
  const view = {
    open: all.filter(i => !['fixed', 'done'].includes(i.status)),
    mine: all.filter(i => i.assignees.some(a => a.userId === me.id) && !['fixed', 'done'].includes(i.status)),
    assigned: all.filter(i => i.assignees.some(a => a.assignedBy === me.id)),
    overdue: all.filter(i => i.dueDate && i.dueDate < today() && !['fixed', 'done'].includes(i.status)),
    done: all.filter(i => ['fixed', 'done'].includes(i.status)),
  };
  const labels = { open: 'Open', mine: 'Assigned to me', assigned: 'I assigned', overdue: 'Overdue', done: 'Done' };
  sprintsCache = (await api('GET', '/api/sprints')).sprints;

  app.innerHTML = pageHead('Tasks', 'Everyone can see who has each task, when it was assigned, and by whom. A task can have several people.') + `
    <div class="tabs">${Object.entries(labels).map(([k, l]) => `<a href="#/tasks?show=${k}" class="${k === filter ? 'on' : ''}">${l} (${view[k].length})</a>`).join('')}</div>
    ${can('work.edit') || can('tasks.assign') || can('work.edit') ? newTaskCard() : ''}
    ${card(labels[filter], taskRows(view[filter]))}`;

  bindCommon();
  bindNewTask();
}

function newTaskCard() {
  if (!can('work.edit')) return '';
  return collapsible('New task',
    `<form class="stack" data-new-task>
      <div class="grid2">
        ${field('Title', '<input name="title" required maxlength="200" placeholder="What needs doing?">')}
        ${field('Project', `<select name="projectId">${opts(projects.map(p => [p.id, p.name]), '', '— none —')}</select>`)}
      </div>
      ${field('Assign to (choose one or more)', assigneeDropdown([me.id]), 'Each person you pick is notified on the timeline as assigned by you.')}
      <div class="grid3">
        ${field('Start date', '<input type="date" name="startDate">')}
        ${field('Due date', '<input type="date" name="dueDate">')}
        ${field('Effort (story points)', '<input type="number" name="storyPoints" min="0" max="100" placeholder="e.g. 3">')}
      </div>
      ${field('Details and follow-up', '<textarea name="description" rows="2" maxlength="5000" data-voice placeholder="What must be done and what to check"></textarea>')}
      <div class="actions"><button>Create task</button></div>
    </form>`, false);
}

function bindNewTask() {
  const f = $('[data-new-task]');
  if (!f) return;
  f.onsubmit = async e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(f));
    try {
      await api('POST', '/api/items', {
        type: 'task', title: d.title, description: d.description, projectId: d.projectId || null,
        assigneeIds: checked(f, 'assignees'), startDate: d.startDate || null, dueDate: d.dueDate || null,
        storyPoints: d.storyPoints ? Number(d.storyPoints) : null,
      });
      toast('Task created and assigned');
      await refresh();
    } catch (err) { toast(err.message); }
  };
}

// ---------- One item: feature, bug or task, with its timeline ----------
async function viewItem(id) {
  const r = await api('GET', `/api/items/${id}`);
  const item = r.item;
  const parent = item.parentId ? itemById(item.parentId) : null;
  const backLink = item.type === 'task' ? '#/tasks' : item.type === 'bug' ? '#/work?show=bugs' : '#/work?show=features';
  const logs = (await api('GET', `/api/logs?itemId=${id}`)).logs;
  const releases = (await api('GET', `/api/items/${id}/releases`)).rows;
  const timer = await api('GET', `/api/items/${id}/timer`);

  app.innerHTML = `
    <p><a href="${backLink}">← Back</a></p>
    <header class="page-head">
      <h1>${tag(item.type)} ${esc(item.title)}</h1>
      <p class="muted">${esc(projectName(item.projectId))} · Status ${tag(STATUS[item.status] || item.status, ['fixed', 'done'].includes(item.status) ? 'ok' : '')}
        ${item.severity ? ` · Severity ${tag(item.severity, `sev-${item.severity}`)}` : ''}
        ${item.priority ? ` · Priority ${tag(item.priority)}` : ''}
        ${item.storyPoints ? ` · ${item.storyPoints} points` : ''}</p>
    </header>
    ${card('Who is on this', assigneePanel(item))}
    ${collapsible('Details', `<div class="prose">${esc(item.description) || (BRIEF.some(([key]) => item[key]) ? '' : '<span class="muted">No details yet.</span>')}</div>
      ${briefView(item)}
      ${parent ? `<p>Belongs to feature: <a href="#/item/${parent.id}">${esc(parent.title)}</a></p>` : ''}
      <p class="muted">Start ${fmtDate(item.startDate)} · Due ${fmtDate(item.dueDate)} · Created ${fmtDT(item.createdAt)}${item.fixedAt ? ` · Finished ${fmtDT(item.fixedAt)}` : ''}</p>
      ${can('work.edit') ? editItemForm(item) : ''}`, false)}
    ${card('Timeline: each step, when it happened, and how long it took', timelineTable(r.timeline) + stepForm(item), '')}
    ${card('Time spent: each developer on this work', timerPanel(timer), '')}
    ${card('Production release', releasePanel(item, releases))}
    ${can('work.edit') && item.projectId ? card('AI drafts: business case and test cases', aiPanel(), '') : ''}
    ${item.type === 'task' ? card('Follow-ups', followUpList(r.followUps) + followUpForm(), '') : ''}
    ${item.type === 'feature' && r.bugs.length ? card(`Bugs in this feature (${r.bugs.length})`, bugRows(r.bugs)) : ''}
    ${card('Daily work on this', logList(logs, false))}`;

  bindCommon();
  bindItemForms(item);
  bindReleases(item, releases);
  bindTimer(item);
  if (can('work.edit') && item.projectId) bindAi(item);
}

// Timer: each assigned developer starts a timer when they take the work and stops it when they are done.
// Finishing or accepting the work stops every timer on it. Totals are per developer.
function timerPanel(t) {
  const controls = t.canStart
    ? (t.myRunningSince
        ? `<p>Your timer is running since ${fmtDT(t.myRunningSince)}.</p><div class="actions"><button type="button" data-timer-stop>Stop my timer</button></div>`
        : '<div class="actions"><button type="button" data-timer-start>Start my timer</button></div>')
    : '';
  const rows = t.people.length
    ? `<div class="scroll"><table><thead><tr><th>Developer</th><th>Time spent</th><th>Sessions</th><th>Timer</th></tr></thead><tbody>
        ${t.people.map(p => `<tr><td>${esc(p.name)}</td><td>${fmtMinutes(Math.round(p.seconds / 60))}</td><td>${p.sessions}</td>
          <td>${p.running ? tag('running', 'ok') : tag('stopped')}</td></tr>`).join('')}
        <tr><th>Total</th><th>${fmtMinutes(Math.round(t.totalSeconds / 60))}</th><th></th><th></th></tr></tbody></table></div>`
    : empty('No one has started a timer on this work yet.');
  return `${controls}${rows}`;
}

function bindTimer(item) {
  const id = item.id;
  const start = $('[data-timer-start]');
  if (start) start.onclick = async () => {
    try {
      await api('POST', `/api/items/${id}/timer/start`);
      toast('Timer started');
      await refresh();
    } catch (err) { toast(err.message); }
  };
  const stop = $('[data-timer-stop]');
  if (stop) stop.onclick = async () => {
    try {
      await api('POST', `/api/items/${id}/timer/stop`);
      toast('Timer stopped');
      await refresh();
    } catch (err) { toast(err.message); }
  };
}

// ---------- AI drafts: a business case and test cases, written by the local model and kept only when accepted ----------
function aiPanel() {
  return `<p class="muted">The local AI model drafts from this item and the items around it. Nothing is saved until you accept it, so check every draft first.</p>
    <div class="actions"><button type="button" class="ghost" data-ai-bc>Draft business case</button>
      <button type="button" class="ghost" data-ai-tc>Draft test cases</button></div>
    <div data-ai-out></div>`;
}

function bindAi(item) {
  const out = $('[data-ai-out]');
  const bc = $('[data-ai-bc]');
  const tc = $('[data-ai-tc]');
  const busy = (button, text) => { button.disabled = true; out.innerHTML = `<p class="muted">${esc(text)}</p>`; };

  bc.onclick = async () => {
    busy(bc, 'Drafting the business case. The first run can take a minute while the model loads.');
    try {
      const { draft } = await api('POST', `/api/ai/items/${item.id}/business-case`);
      out.innerHTML = `<form class="stack" data-ai-bc-form>
        ${field('Draft business case: edit it before you use it', `<textarea name="draft" rows="12" maxlength="5000">${esc(draft)}</textarea>`)}
        <div class="actions"><button>Use this business case</button></div></form>`;
      onSubmit('[data-ai-bc-form]', async d => api('PATCH', `/api/items/${item.id}`, { businessCase: d.draft }), 'Business case saved');
    } catch (err) { out.innerHTML = `<p class="error">${esc(err.message)}</p>`; }
    bc.disabled = false;
  };

  tc.onclick = async () => {
    busy(tc, 'Drafting test cases. The first run can take a minute while the model loads.');
    try {
      const { cases } = await api('POST', `/api/ai/items/${item.id}/test-cases`);
      out.innerHTML = `<form class="stack" data-ai-tc-form>
        <p class="muted">Tick the cases to keep. Each one is saved as a test case on this project, linked to this item.</p>
        ${cases.map((c, n) => `<label class="check"><input type="checkbox" name="pick" value="${n}" checked>
          <span><b>${esc(c.title)}</b><br><span class="muted">${esc(c.steps.join(' → '))}</span><br><span class="muted">Expected: ${esc(c.expected)}</span></span></label>`).join('')}
        <div class="actions"><button>Save the ticked cases</button></div></form>`;
      const form = $('[data-ai-tc-form]');
      form.onsubmit = async e => {
        e.preventDefault();
        const picked = [...form.querySelectorAll('input[name=pick]:checked')].map(i => cases[Number(i.value)]);
        if (!picked.length) return toast('Tick at least one case.');
        try {
          for (const c of picked) {
            await api('POST', `/api/projects/${item.projectId}/tests`, { title: c.title, steps: c.steps.join('\n'), expected: c.expected, itemId: item.id });
          }
          toast(`Saved ${picked.length} test case${picked.length === 1 ? '' : 's'}`);
          await refresh();
        } catch (err) { toast(err.message); }
      };
    } catch (err) { out.innerHTML = `<p class="error">${esc(err.message)}</p>`; }
    tc.disabled = false;
  };
}

const RELEASE_STAGES = {
  'awaiting-approval': 'Awaiting approval',
  'ready-to-release': 'Approved, ready to release',
  'awaiting-post-check': 'In production, post-check pending',
  complete: 'Released and checked',
};

// The production release for this item: request, customer notice, approval, release, and post-production check.
// Each step records its own time.
function releasePanel(item, releases) {
  const delivered = ['fixed', 'done'].includes(item.status);
  const open = releases.some(r => r.stage !== 'complete');
  const rows = releases.map(r => {
    const times = [
      ['Requested', r.requestedAt, `by ${r.requestedBy}`],
      ['Customer notified', r.customerNotifiedAt, r.customerNotice ? `"${r.customerNotice}"` : ''],
      ['Approved', r.approvedAt, r.approvedBy ? `by ${r.approvedBy}` : ''],
      ['Moved to production', r.releasedAt, r.releasedBy ? `by ${r.releasedBy}` : ''],
      ['Post-production check', r.postCheckedAt, r.postCheckedBy ? `by ${r.postCheckedBy}${r.postCheckNote ? `: ${r.postCheckNote}` : ''}` : ''],
    ].filter(([, at]) => at).map(([label, at, who]) => `<li><b>${label}</b> <span class="muted">${fmtDT(at)}</span> ${esc(who)}</li>`).join('');
    const actions = [];
    if (!r.customerNotifiedAt && !r.releasedAt && can('work.edit')) actions.push(`<form class="stack" data-release-notify="${r.id}">
      <textarea name="notice" rows="2" maxlength="2000" required placeholder="What the customer was told about this release"></textarea>
      <div class="actions"><button class="ghost">Record customer notice</button></div></form>`);
    if (r.stage === 'awaiting-approval' && can('releases.approve')) actions.push(`<div class="actions"><button data-release-approve="${r.id}">Approve release</button></div>`);
    if (r.stage === 'ready-to-release' && can('work.edit')) actions.push(`<div class="actions"><button data-release-go="${r.id}">Move to production</button></div>`);
    if (r.stage === 'awaiting-post-check' && can('work.edit')) actions.push(`<form class="stack" data-release-post="${r.id}">
      <textarea name="note" rows="2" maxlength="2000" placeholder="How it behaved after the release"></textarea>
      <div class="actions"><button class="ghost">Record post-production check</button></div></form>`);
    return `<div class="release">
      <p><b>${esc(RELEASE_STAGES[r.stage] || r.stage)}</b> <span class="muted">requested ${fmtDT(r.requestedAt)}</span></p>
      <p>Documentation: ${esc(r.documentationRef)}</p>
      <p>Rollback plan: ${esc(r.rollbackPlan)} ${r.rollbackTested ? tag('tested', 'ok') : tag('not tested')}</p>
      <p>Checklist: ${r.dbUpdateFirst ? tag('database update first', 'ok') : tag('database update first?')} ${r.runsOnLinux ? tag('.NET on Linux', 'ok') : tag('.NET on Linux?')}</p>
      ${[['Frontend features', r.frontendFeatures], ['Project features', r.projectFeatures], ['Client changes', r.clientChanges], ['Third-party integrations added', r.thirdPartyIntegrations]]
        .filter(([, v]) => v).map(([k, v]) => `<p><b>${k}:</b> ${esc(v)}</p>`).join('')}
      <ul class="plain">${times}</ul>${actions.join('')}</div>`;
  }).join('');
  const request = delivered && can('work.edit') && !open
    ? `<details><summary>Request a release</summary>
        <form class="stack" data-release-request>
          ${field('Documentation reference', '<input name="documentationRef" required maxlength="500" placeholder="Ticket, wiki page or pull request where this change is documented">')}
          ${field('Rollback plan', '<textarea name="rollbackPlan" rows="2" required maxlength="2000" placeholder="How to undo this release if it goes wrong"></textarea>')}
          <label class="check"><input type="checkbox" name="rollbackTested"> The rollback plan has been tested</label>
          <h3>Pre-release checklist</h3>
          <label class="check"><input type="checkbox" name="dbUpdateFirst" required> The database update goes first, before the build is deployed</label>
          <label class="check"><input type="checkbox" name="runsOnLinux" required> The .NET app runs on Linux in the target environment</label>
          ${field('Additional features added to the frontend', '<textarea name="frontendFeatures" rows="2" maxlength="2000" data-voice placeholder="Leave empty if none"></textarea>')}
          ${field('Additional features added to each project', '<textarea name="projectFeatures" rows="2" maxlength="2000" data-voice placeholder="Leave empty if none"></textarea>')}
          ${field('Client changes: what the client requested and what was delivered for this customer', '<textarea name="clientChanges" rows="3" maxlength="2000" data-voice placeholder="Leave empty if none"></textarea>')}
          ${field('Third-party integrations added in this release', '<textarea name="thirdPartyIntegrations" rows="2" maxlength="2000" data-voice placeholder="Leave empty if none"></textarea>')}
          <div class="actions"><button>Request release</button></div>
        </form></details>`
    : '';
  const hint = !delivered && !releases.length ? '<p class="muted">Finish the work and get it to QA before it can be released.</p>' : '';
  return (rows || empty('Not released yet.')) + request + hint;
}

// Binds the release forms and buttons. Each action refreshes the page so the new time shows straight away.
function bindReleases(item, releases) {
  const act = async (fn, done) => {
    try { await fn(); toast(done); await refresh(); } catch (err) { toast(err.message); }
  };
  const request = $('[data-release-request]');
  if (request) request.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(request));
    act(() => api('POST', `/api/items/${item.id}/releases`, {
      documentationRef: d.documentationRef, rollbackPlan: d.rollbackPlan, rollbackTested: !!d.rollbackTested,
      dbUpdateFirst: !!d.dbUpdateFirst, runsOnLinux: !!d.runsOnLinux,
      frontendFeatures: d.frontendFeatures || '', projectFeatures: d.projectFeatures || '',
      clientChanges: d.clientChanges || '', thirdPartyIntegrations: d.thirdPartyIntegrations || '',
    }), 'Release requested');
  };
  $$('[data-release-notify]').forEach(f => f.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(f));
    act(() => api('POST', `/api/releases/${f.dataset.releaseNotify}/notify-customer`, { notice: d.notice }), 'Customer notice recorded');
  });
  $$('[data-release-approve]').forEach(b => b.onclick = () =>
    act(() => api('POST', `/api/releases/${b.dataset.releaseApprove}/approve`), 'Release approved'));
  $$('[data-release-go]').forEach(b => b.onclick = () =>
    act(() => api('POST', `/api/releases/${b.dataset.releaseGo}/release`), 'Moved to production'));
  $$('[data-release-post]').forEach(f => f.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(f));
    act(() => api('POST', `/api/releases/${f.dataset.releasePost}/post-check`, { note: d.note }), 'Post-production check recorded');
  });
}

function briefView(item) {
  return BRIEF.filter(([key]) => item[key]).map(([key, label]) =>
    `<h3>${esc(label)}</h3><div class="prose">${esc(item[key])}</div>`).join('');
}

function briefFields(type, item = {}) {
  if (type === 'task') return '';
  return BRIEF.filter(([, , , only]) => !only || only === type).map(([key, label, help]) =>
    field(label, `<textarea name="${key}" rows="2" maxlength="5000" data-voice>${esc(item[key] || '')}</textarea>`, help)).join('');
}

const briefValues = (d, type) => Object.fromEntries(
  BRIEF.filter(([, , , only]) => !only || only === type).map(([key]) => [key, d[key] ?? '']));

// Activity on hover: moving the pointer over an item's title in any list shows what has happened to that item.
const activityCard = document.createElement('div');
activityCard.className = 'activity-card';
activityCard.hidden = true;
document.body.appendChild(activityCard);

document.addEventListener('mouseover', async e => {
  const link = e.target.closest?.('a[href^="#/item/"]');
  if (!link) return;
  const id = link.getAttribute('href').split('/').pop();
  const box = link.getBoundingClientRect();
  activityCard.style.top = `${box.bottom + window.scrollY + 6}px`;
  activityCard.style.left = `${box.left + window.scrollX}px`;
  activityCard.hidden = false;
  activityCard.innerHTML = '<span class="muted">Loading activity…</span>';
  try {
    const rows = (await api('GET', `/api/items/${id}/activity`)).rows;
    if (activityCard.hidden) return;
    activityCard.innerHTML = rows.length
      ? `<b>Activity</b><ul class="plain">${rows.map(r => `<li><span class="muted">${fmtDT(r.at)}</span> ${esc(r.what)}${r.who ? ` · ${esc(r.who)}` : ''}${r.detail ? `<br><span class="muted">${esc(r.detail)}</span>` : ''}</li>`).join('')}</ul>`
      : '<span class="muted">No activity yet.</span>';
  } catch {
    activityCard.innerHTML = '<span class="muted">Activity is not available.</span>';
  }
});
document.addEventListener('mouseout', e => {
  if (e.target.closest?.('a[href^="#/item/"]')) activityCard.hidden = true;
});

// Multi-select dropdown for choosing people. Native details, so no script is needed to open or close it.
function assigneeDropdown(selectedIds) {
  const people = teamPeople();
  const picked = people.filter(p => selectedIds.includes(p.id)).map(p => p.name);
  return `<details class="multi-select">
    <summary>${picked.length ? esc(picked.join(', ')) : 'Select people'}</summary>
    <div class="multi-menu">${people.map(p => `<label class="check"><input type="checkbox" name="assignees" value="${p.id}" ${selectedIds.includes(p.id) ? 'checked' : ''}> ${esc(p.name)}</label>`).join('')}</div>
  </details>`;
}

// Keeps the dropdown summary in step with the boxes ticked inside it.
document.addEventListener('change', e => {
  const box = e.target.closest?.('.multi-select');
  if (!box) return;
  const names = [...box.querySelectorAll('input:checked')].map(i => i.parentElement.textContent.trim());
  box.querySelector('summary').textContent = names.length ? names.join(', ') : 'Select people';
});

function assigneePanel(item) {
  const list = item.assignees.length
    ? `<ul class="plain">${item.assignees.map(a => `<li><b>${esc(a.name)}</b> <span class="muted">assigned by ${esc(a.assignedByName)} on ${fmtDT(a.assignedAt)}</span></li>`).join('')}</ul>`
    : empty('Nobody is assigned yet.');
  const editable = can('tasks.assign') && item.type !== 'feature';
  return list + (editable ? `<details><summary>Change who is assigned</summary>
    <form class="stack" data-assign>
      ${assigneeDropdown(item.assignees.map(a => a.userId))}
      <div class="actions"><button>Save assignees</button></div>
    </form></details>` : '');
}

function timelineTable(steps) {
  if (!steps.length) return empty('No steps yet. Add the first one below.');
  return `<ol class="timeline">${steps.map(s => `<li>
      <div class="step"><b>${esc(s.label)}</b> <span class="muted">${fmtDT(s.at)}</span></div>
      ${s.note ? `<p class="note">${esc(s.note)}</p>` : ''}
      ${s.minutesToNext != null ? `<small class="muted">lasted ${fmtMinutes(s.minutesToNext)} before the next step</small>` : '<small class="muted">current step</small>'}
    </li>`).join('')}</ol>`;
}

function stepForm() {
  if (!can('work.edit')) return '';
  // Moving to production is done through the production release panel, so it is not offered here.
  const steps = Object.entries(STEPS).filter(([key]) => key !== 'moved-to-production');
  return `<details class="add-step"><summary>Add a step to the timeline</summary>
    <form class="stack" data-step>
      <div class="grid2">
        ${field('Step', `<select name="kind">${opts(steps)}</select>`)}
        ${field('When it happened', '<input type="datetime-local" name="at" title="Leave empty for now">', 'Leave empty for now. Past times are allowed.')}
      </div>
      ${field('Note', '<textarea name="note" rows="2" maxlength="5000" data-voice placeholder="Optional. For client feedback, write what they said."></textarea>')}
      <div class="actions"><button>Add step</button></div>
    </form></details>`;
}

function editItemForm(item) {
  return `<details><summary>Edit this item</summary>
    <form class="stack" data-edit>
      ${field('Title', `<input name="title" value="${esc(item.title)}" required maxlength="200">`)}
      ${field('Details', `<textarea name="description" rows="3" maxlength="5000" data-voice>${esc(item.description)}</textarea>`)}
      ${briefFields(item.type, item)}
      <div class="grid3">
        ${field('Stage', `<span>${tag(lifecycleLabel(item.status))}</span>`, 'Change the stage with the Move section below, so its checklist is answered.')}
        ${field('Start date', `<input type="date" name="startDate" value="${esc(item.startDate || '')}">`)}
        ${field('Due date', `<input type="date" name="dueDate" value="${esc(item.dueDate || '')}">`)}
      </div>
      <div class="grid3">
        ${item.type === 'bug' ? field('Severity', `<select name="severity">${opts(SEVERITY.map(s => [s, s]), item.severity)}</select>`) : ''}
        ${item.type !== 'task' ? field('Priority', `<select name="priority">${opts(PRIORITY.map(p => [p, p]), item.priority, 'Not set')}</select>`) : ''}
        ${field('Story points', `<input type="number" name="storyPoints" min="0" max="100" value="${esc(item.storyPoints ?? '')}">`)}
        ${field('Sprint', `<select name="sprintId">${sprintOptions(item.projectId, item.sprintId)}</select>`)}
      </div>
      <div class="actions"><button>Save changes</button></div>
    </form></details>`;
}

function followUpList(list) {
  if (!list.length) return empty('No follow-ups yet.');
  return `<ul class="logs">${list.map(f => `<li>
    <div class="meta">${tag(fmtDate(f.onDate))}${f.nextFollowUpDate ? tag(`next: ${fmtDate(f.nextFollowUpDate)}`, 'ok') : ''}</div>
    <p>${esc(f.note)}</p><small class="muted">${esc(f.by)} · ${fmtDT(f.createdAt)}</small></li>`).join('')}</ul>`;
}

function followUpForm() {
  return `<details class="add-step"><summary>Add a follow-up</summary>
    <form class="stack" data-follow>
      ${field('What was checked, agreed, or what happens next', '<textarea name="note" rows="2" maxlength="5000" data-voice required></textarea>')}
      ${field('Next follow-up date', '<input type="date" name="nextDate">')}
      <div class="actions"><button>Save follow-up</button></div>
    </form></details>`;
}

function bindItemForms(item) {
  const id = item.id;
  const step = $('[data-step]');
  if (step) step.onsubmit = async e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(step));
    try {
      await api('POST', `/api/items/${id}/steps`, {
        kind: d.kind, note: d.note || '',
        at: d.at ? new Date(d.at).toISOString() : null,
      });
      toast('Step added to the timeline');
      await refresh();
    } catch (err) { toast(err.message); }
  };
  const edit = $('[data-edit]');
  if (edit) edit.onsubmit = async e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(edit));
    try {
      await api('PATCH', `/api/items/${id}`, {
        title: d.title, description: d.description, status: d.status,
        startDate: d.startDate || null, dueDate: d.dueDate || null,
        severity: d.severity || null,
        ...(item.type !== 'task' ? { ...briefValues(d, item.type), priority: d.priority ?? '' } : {}),
        storyPoints: d.storyPoints === '' ? null : Number(d.storyPoints),
        sprintId: d.sprintId || null, clearSprint: !d.sprintId,
      });
      toast('Saved');
      await refresh();
    } catch (err) { toast(err.message); }
  };
  const assign = $('[data-assign]');
  if (assign) assign.onsubmit = async e => {
    e.preventDefault();
    try {
      await api('PATCH', `/api/items/${id}`, { assigneeIds: checked(assign, 'assignees') });
      toast('Assignees updated');
      await refresh();
    } catch (err) { toast(err.message); }
  };
  const follow = $('[data-follow]');
  if (follow) follow.onsubmit = async e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(follow));
    try {
      await api('POST', `/api/items/${id}/follow-ups`, { note: d.note, nextDate: d.nextDate || null });
      toast('Follow-up saved');
      await refresh();
    } catch (err) { toast(err.message); }
  };
}

// ---------- Product list ----------
async function viewProducts() {
  const list = (await api('GET', '/api/products')).products;
  app.innerHTML = pageHead('Product list', 'The products the company builds or sells. Each project delivers one product for one client.') + `
    ${can('projects.manage') ? collapsible('Add a product', `<form class="stack" data-new-product>
      <div class="grid2">
        ${field('Product name', '<input name="name" required maxlength="160" placeholder="e.g. Billing Suite">')}
        ${field('What it does', '<input name="description" maxlength="5000" data-voice>')}
      </div>
      <div class="actions"><button>Add product</button></div></form>`, true) : ''}
    ${card(`Products (${list.length})`, list.length ? `<div class="scroll"><table><thead><tr><th>Product</th><th>Clients using it</th><th class="num">Projects</th><th></th></tr></thead><tbody>
      ${list.map(p => `<tr><td><b>${esc(p.name)}</b><div class="muted">${esc(p.description || '')}</div></td>
        <td>${p.clients.length ? p.clients.map(c => `<a class="person" href="#/client/${c.id}">${esc(c.name)}</a>`).join(' ') : '<span class="muted">No client yet</span>'}</td>
        <td class="num">${p.projects}</td>
        <td>${can('projects.manage') ? `<button class="ghost" data-edit-product="${p.id}">Edit</button>` : ''}</td></tr>`).join('')}</tbody></table></div>` : empty('No products yet. Add the first one.'))}
    ${list.map(p => p.projectList.length ? collapsible(`${p.name}: ${p.projectList.length} project${p.projectList.length === 1 ? '' : 's'}`,
      `<ul class="plain">${p.projectList.map(x => `<li><a href="#/project/${x.id}"><b>${esc(x.name)}</b></a>
        ${x.deadline ? `<span class="muted">· deadline ${fmtDate(x.deadline)}</span>` : ''}
        <span class="muted">· client${x.clients.length === 1 ? '' : 's'}: ${x.clients.length ? x.clients.map(c => esc(c.name)).join(', ') : 'none yet'}</span></li>`).join('')}</ul>`, false) : '').join('')}`;
  bindVoice(app);
  onSubmit('[data-new-product]', async d => { await api('POST', '/api/products', { name: d.name, description: d.description || '' }); }, 'Product added');
  $$('[data-edit-product]').forEach(b => b.onclick = () => {
    const p = list.find(x => x.id === b.dataset.editProduct);
    if (p) productModal(p);
  });
}

// ---------- Checklists: the master of questions, and the answers per project and per day ----------
const CHECK_STATUS = { 'not-answered': ['Not answered', 'muted'], attention: ['Needs follow-up', 'bad'], ok: ['Done', 'good'] };

async function viewChecklists() {
  const params = parseRoute().params;
  const data = await api('GET', '/api/checklists/questions');
  const areas = data.areas;
  const questions = data.questions;
  const canManage = can('projects.manage');
  const projectId = params.get('project') || projects[0]?.id || '';
  const day = params.get('date') || '';

  const masterRows = areas.map(a => {
    const qs = questions.filter(q => q.area === a.key);
    return `<h3>${esc(a.label)} <span class="muted">· ${a.scope === 'day' ? 'answered each day' : 'answered per project'}</span></h3>
      ${qs.length ? `<div class="scroll"><table><thead><tr><th>Question</th><th>Status</th><th></th></tr></thead><tbody>
        ${qs.map(q => `<tr><td><b>${esc(q.text)}</b>${q.hint ? `<div class="muted">${esc(q.hint)}</div>` : ''}</td>
          <td>${q.active ? '<span class="tag">On</span>' : '<span class="muted">Switched off</span>'}</td>
          <td class="nowrap">${canManage ? `<button class="link" data-edit-q="${esc(q.key)}">edit</button> · <button class="link" data-toggle-q="${esc(q.key)}" data-on="${q.active ? '0' : '1'}">${q.active ? 'switch off' : 'switch on'}</button>` : ''}</td></tr>`).join('')}
        </tbody></table></div>` : empty('No questions in this area yet.')}`;
  }).join('');

  app.innerHTML = pageHead('Checklists', 'The questions to answer at each stage. The master can be added to at any time; switched-off questions keep their history.') + `
    ${canManage ? collapsible('Add a question', `<form class="stack" data-new-q>
      <div class="grid2">
        ${field('Area', `<select name="area" required>${areas.map(a => `<option value="${a.key}">${esc(a.label)}</option>`).join('')}</select>`)}
        ${field('Question', '<input name="text" required minlength="5" maxlength="500">')}
      </div>
      ${field('Hint for the person answering (optional)', '<input name="hint" maxlength="500">')}
      <div class="actions"><button>Add question</button></div></form>`, false) : ''}
    ${collapsible('Question master', masterRows, true)}
    ${card('Project checklist', `<form class="row" data-pick-project><label class="lbl">Project</label>
        <select name="project">${projects.map(p => `<option value="${p.id}" ${p.id === projectId ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select></form>
      <div id="project-answers">${projectId ? '' : empty('No project yet.')}</div>`)}
    ${card('Morning brief checklist', `<form class="row" data-pick-day><label class="lbl">Day</label>
        <input type="date" name="date" value="${esc(day)}"></form>
      <div id="day-answers"></div>`)}`;

  if (canManage) {
    onSubmit('[data-new-q]', async d => { await api('POST', '/api/checklists/questions', { area: d.area, text: d.text, hint: d.hint || '' }); }, 'Question added');
    $$('[data-edit-q]').forEach(b => b.onclick = () => {
      const q = questions.find(x => x.key === b.dataset.editQ);
      if (q) questionModal(q, areas);
    });
    $$('[data-toggle-q]').forEach(b => b.onclick = async () => {
      try {
        await api('PATCH', `/api/checklists/questions/${b.dataset.toggleQ}`, { active: b.dataset.on === '1' });
        toast('Saved');
        await render();
      } catch (err) { toast(err.message); }
    });
  }
  $('[data-pick-project] select').onchange = e => { location.hash = `#/checklists?project=${e.target.value}${day ? `&date=${day}` : ''}`; };
  $('[data-pick-day] input').onchange = e => { location.hash = `#/checklists?project=${projectId}&date=${e.target.value}`; };

  if (projectId) await renderAnswers($('#project-answers'), 'project', projectId);
  await renderAnswers($('#day-answers'), 'day', day);
}

// Draws the questions for one scope with Yes / No / Not applicable, saved as each one is answered.
// scope 'project' uses the project id; scope 'day' uses the date (empty means the previous working day).
async function renderAnswers(host, scope, target) {
  if (!host) return;
  const readPath = scope === 'project'
    ? `/api/checklists/projects/${target}/answers`
    : `/api/checklists/day/answers${target ? `?date=${target}` : ''}`;
  const data = await api('GET', readPath);
  const rows = data.rows;
  const writable = scope === 'project' ? can('stages.answer') : can('ops.answer');
  const writePath = (key) => scope === 'project'
    ? `/api/checklists/projects/${target}/answers/${key}`
    : `/api/checklists/day/answers/${key}${data.date ? `?date=${data.date}` : ''}`;
  const attention = rows.filter(r => r.status === 'attention').length;
  const open = rows.filter(r => r.status === 'not-answered').length;

  host.innerHTML = rows.length ? `<p class="muted">${attention ? `${attention} need follow-up. ` : ''}${open ? `${open} not answered yet.` : 'All answered.'}</p>
    <div class="scroll"><table><thead><tr><th>Question</th><th>Answer</th><th>Notes</th><th>Status</th></tr></thead><tbody>
    ${rows.map(r => `<tr><td><b>${esc(r.text)}</b>${r.hint ? `<div class="muted">${esc(r.hint)}</div>` : ''}</td>
      <td class="nowrap">${['yes', 'no', 'na'].map(v => `<label class="inline"><input type="radio" name="a-${r.key}" value="${v}" ${r.answer === v ? 'checked' : ''} ${writable ? '' : 'disabled'}> ${v === 'na' ? 'N/A' : v === 'yes' ? 'Yes' : 'No'}</label>`).join(' ')}</td>
      <td><input data-note="${r.key}" value="${esc(r.notes)}" maxlength="2000" ${writable ? '' : 'disabled'}></td>
      <td>${tag(CHECK_STATUS[r.status][0])}${r.answeredBy ? `<div class="muted">${esc(r.answeredBy)}</div>` : ''}</td></tr>`).join('')}
    </tbody></table></div>` : empty('No questions for this checklist yet.');

  if (!writable) return;
  const save = async (key, answer, notes) => {
    try {
      await api('PUT', writePath(key), { answer, notes });
      toast('Saved');
      await render();
    } catch (err) { toast(err.message); }
  };
  host.querySelectorAll('input[type=radio]').forEach(r => r.onchange = () => {
    const key = r.name.slice(2);
    const note = host.querySelector(`[data-note="${key}"]`).value;
    save(key, r.value, note);
  });
  host.querySelectorAll('[data-note]').forEach(n => n.onchange = () => {
    const key = n.dataset.note;
    const answer = host.querySelector(`input[name="a-${key}"]:checked`)?.value;
    if (answer) save(key, answer, n.value);
    else toast('Choose yes, no or N/A first.');
  });
}

// Edit one question's text, hint and area. Switching a question off is the toggle on the row.
function questionModal(q, areas) {
  return openModal('Edit question', `
    ${field('Area', `<select name="area">${areas.map(a => `<option value="${a.key}" ${a.key === q.area ? 'selected' : ''}>${esc(a.label)}</option>`).join('')}</select>`)}
    ${field('Question', `<input name="text" required minlength="5" maxlength="500" value="${esc(q.text)}">`)}
    ${field('Hint', `<input name="hint" maxlength="500" value="${esc(q.hint || '')}">`)}`,
    'Save question',
    async d => api('PATCH', `/api/checklists/questions/${q.key}`, { area: d.area, text: d.text, hint: d.hint || '' }));
}

// ---------- AI models: which language model the app uses, its address and key, and whether client text may leave ----------
async function viewAi() {
  const s = await api('GET', '/api/admin/ai');
  const cards = s.providers.map(p => `
    <fieldset class="ai-provider">
      <legend><label class="inline"><input type="radio" name="provider" value="${esc(p.key)}" ${p.key === s.provider ? 'checked' : ''}>
        <b>${esc(p.label)}</b></label> ${p.cloud ? tag('Cloud: client text leaves this machine', 'late') : tag('Stays on this network', 'ok')}</legend>
      <div class="grid2">
        ${field('Model', `<input name="model_${esc(p.key)}" maxlength="120" value="${esc(p.model)}" autocomplete="off">`,
          p.key === 'ollama' ? 'A model pulled into Ollama, for example gemma4:latest.' : 'The model name as the service names it.')}
        ${field('Address', `<input name="baseUrl_${esc(p.key)}" maxlength="300" value="${esc(p.baseUrl)}" placeholder="${esc(p.defaultBaseUrl || 'Enter the address')}" autocomplete="off">`,
          'https:// for a cloud service. http:// is allowed only for a machine on this network.')}
      </div>
      ${p.needsKey || p.key === 'ifm' ? `<div class="grid2">
        ${field('API key', `<input type="password" name="key_${esc(p.key)}" maxlength="300" autocomplete="new-password" placeholder="${p.keySaved ? 'Saved. Leave blank to keep it.' : 'Paste the key'}">`,
          'Stored encrypted. It is never shown again.')}
        <div class="field"><span class="lbl">Saved key</span>
          <label class="inline"><input type="checkbox" name="clear_${esc(p.key)}"> Remove the saved key</label>
          <span class="help">${p.keySaved ? 'A key is saved.' : 'No key saved.'}</span></div>
      </div>` : ''}
    </fieldset>`).join('');

  app.innerHTML = pageHead('AI models', 'The language model used by the writing assistant and the AI drafts. One model is active for the whole app.') + `
    ${card('Active model', `<form class="stack" data-ai-settings>
      ${cards}
      <div class="notice">
        <label class="inline"><input type="checkbox" name="allowCloud" ${s.allowCloud ? 'checked' : ''}> Allow a cloud service to receive client and project text</label>
        <p class="muted">Off by default. While it is off, a cloud model is never called, and the assistant falls back to the original text. Turn it on only after your client contracts allow their data to be sent to that provider.</p>
      </div>
      <div class="actions"><button>Save AI settings</button> <button type="button" class="ghost" data-ai-test>Test the active model</button></div>
      <div data-ai-test-result></div>
    </form>`)}
    ${s.updatedAt ? `<p class="muted">Last saved ${fmtDT(s.updatedAt)}. Changes are recorded in the audit trail; keys are never recorded.</p>` : ''}`;

  onSubmit('[data-ai-settings]', async d => {
    const providers = Object.fromEntries(s.providers.map(p => [p.key, {
      model: d[`model_${p.key}`] ?? '',
      baseUrl: d[`baseUrl_${p.key}`] ?? '',
      apiKey: d[`key_${p.key}`] ?? '',
      clearKey: !!d[`clear_${p.key}`],
    }]));
    await api('PUT', '/api/admin/ai', { provider: d.provider, allowCloud: !!d.allowCloud, providers });
  }, 'AI settings saved');

  $('[data-ai-test]').onclick = async () => {
    const out = $('[data-ai-test-result]');
    out.innerHTML = '<p class="muted">Testing… the first run can take a minute while a local model loads.</p>';
    try {
      const r = await api('POST', '/api/admin/ai/test');
      out.innerHTML = `<p class="${r.ok ? 'ok' : 'error'}">${esc(r.message)} <span class="muted">${esc(r.provider)} · ${esc(r.model)}</span></p>`;
    } catch (err) {
      out.innerHTML = `<p class="error">${esc(err.message)}</p>`;
    }
  };
}

// Edit a product's name and description. The project links stay as they are.
function productModal(p) {
  return openModal('Edit product', `
    ${field('Product name', `<input name="name" required maxlength="160" value="${esc(p.name)}">`)}
    ${field('What it does', `<textarea name="description" rows="3" maxlength="5000" data-voice>${esc(p.description || '')}</textarea>`)}`,
    'Save product',
    async d => api('PATCH', `/api/products/${p.id}`, { name: d.name, description: d.description || '' }));
}

// ---------- Projects: list ----------
async function viewProjects() {
  const list = projects;
  const productList = (await api('GET', '/api/products')).products;
  const clientList = can('projects.manage') ? (await api('GET', '/api/clients')).clients : [];
  app.innerHTML = pageHead('Projects', 'Start a project by naming it, choosing the product it delivers and the client it is for. The client is known from day one.') + `
    ${can('projects.manage') ? collapsible('New project', `<form class="stack" data-new-project>
      <div class="grid3">
        ${field('Project name', '<input name="name" required maxlength="160">')}
        ${field('Deadline', '<input type="date" name="deadline" required>')}
        ${field('Product', `<select name="productId">${opts(productList.map(p => [p.id, p.name]), '', 'Choose a product')}</select>`)}
      </div>
      <div class="grid2">
        ${field('Client', `<select name="clientId">${opts(clientList.map(c => [c.id, c.name]), '', 'Choose a client')}</select>`, 'You can also link the client later on the project page.')}
      </div>
      ${field('Description', '<textarea name="description" rows="6" maxlength="2000" data-voice placeholder="What the project is for, the scope, the client, and anything the team must know"></textarea>')}
      <div class="actions"><button>Create project</button></div>
    </form>`, false) : ''}
    <div class="cards">${list.map(p => `<a class="project-card" href="#/project/${p.id}">
      <b>${esc(p.name)}</b>
      <span class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)} · ${p.daysLeft < 0 ? `<span class="late">${-p.daysLeft} days late</span>` : `${p.daysLeft} days left`}` : 'No deadline set'}</span>
      <span>Stages ${p.stagesDone}/${p.stagesTotal} done · ${p.tasksOpen} tasks open${p.tasksOverdue ? ` · <span class="late">${p.tasksOverdue} overdue</span>` : ''}</span>
      <span class="bar"><i data-w="${p.stagesTotal ? Math.round(100 * p.stagesDone / p.stagesTotal) : 0}"></i></span>
    </a>`).join('') || empty('No projects yet.')}</div>`;

  bindCommon();
  onSubmit('[data-new-project]', async d => {
    await api('POST', '/api/projects', {
      name: d.name, description: d.description, deadline: d.deadline,
      productId: d.productId || null, clientId: d.clientId || null,
    });
  }, 'Project created with its eight stages');
}

// ---------- Project life cycle: where this project is across its stages ----------
// Each stage is done, in progress, or not started. The first stage that is not complete is the current one.
function projectLifecycleBar(stages) {
  const current = stages.find(s => s.status !== 'completed');
  const steps = stages.map(s => {
    const cls = s.status === 'completed' ? 'done' : s === current ? 'current' : 'todo';
    return `<li class="lc-step ${cls}">
      <span class="lc-dot">${s.status === 'completed' ? '✓' : s.order}</span>
      <span class="lc-name">${esc(s.name)}</span>
      <span class="lc-state">${s.status === 'completed' ? 'Completed' : s === current ? (s.status === 'in-progress' ? 'In progress' : 'Current') : 'Not started'}</span>
    </li>`;
  }).join('');
  const done = stages.filter(s => s.status === 'completed').length;
  return `<section class="card lifecycle">
    <div class="row between"><h2>Project life cycle</h2><span class="muted">${done} of ${stages.length} stages complete${current ? ` · now: ${esc(current.name)}` : ' · all stages complete'}</span></div>
    <ol class="lc-track">${steps}</ol>
  </section>`;
}

// ---------- One project: everything about it in collapsible sections ----------
async function viewProject(id) {
  const [detail, timeline, report, doc, forecast] = await Promise.all([
    api('GET', `/api/projects/${id}`),
    api('GET', `/api/projects/${id}/timeline`),
    api('GET', `/api/projects/${id}/report`),
    api('GET', `/api/projects/${id}/document`),
    api('GET', `/api/projects/${id}/forecast`),
  ]);
  const p = detail.project;
  const customerList = (await api('GET', '/api/customers')).customers;
  // The client organisations on the Clients page, so one can be linked here.
  const clientRecords = can('projects.manage') ? (await api('GET', '/api/clients')).clients : [];
  const projectCustomers = detail.customers || [];
  // Tests, reminders, the workflow check, features, products and payments for this project.
  const delivery = await deliveryData(id);
  const lifecycle = await api('GET', '/api/lifecycle');
  const projectItems = items.filter(i => i.projectId === id);
  // Costs are only fetched for people allowed to see them.
  const costs = can('costs.manage') ? await api('GET', `/api/projects/${id}/costs`) : null;
  const suppliers = can('costs.manage') ? (await api('GET', '/api/suppliers')).suppliers : [];
  const canManage = can('projects.manage');

  app.innerHTML = `<p><a href="#/projects">← All projects</a></p>
    <header class="page-head"><h1>${esc(p.name)}</h1>
      <p class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)} · ${daysLabel(p.deadline)}` : 'No deadline set'}</p></header>
    ${projectLifecycleBar(detail.stages)}
    ${collapsible('Overview and deadline', overviewBlock(p, canManage), true)}
    ${collapsible('Timeline chart', timelineChart(timeline), true, 'stages and tasks against the deadline')}
    ${collapsible('Forecast from real effort', forecastBlock(forecast), true, 'updates as work is finished, added or delayed')}
    ${collapsible('Team and responsibilities', teamBlock(detail, canManage), true)}
    ${collapsible('Clients', clientRecordsBlock(id, detail.clients || [], clientRecords, canManage), true, 'linked client organisations')}
    ${collapsible('Portal logins: who sees this project in the portal', customerBlock(id, detail, customerList, projectCustomers, canManage), false)}
    ${costs ? collapsible('Costs and suppliers', costsBlock(costs, suppliers), false, 'what this project has cost') : ''}
    ${collapsible('Stages and procedures', stagesBlock(detail), false, 'eight steps, each with a questionnaire')}
    ${collapsible('Tasks and bugs: how each one went, step by step', reportBlock(report), true, 'collapse a task to see its timeline')}
    ${collapsible('Project document: requirements, approach and milestones', documentBlock(doc, id), true, 'what must be built, how, and the dates')}
    ${collapsible('Project committee: who is responsible on the client side', committeeBlock(delivery.committee, can('work.edit')), true, 'project manager, end-user manager, beneficiary, sponsor')}
    ${collapsible('Client requirements and feature requests', requirementsBlock(id, projectItems, can('work.edit')), true, 'each feature, with its bugs and enhancements')}
    ${collapsible('Stage board: move features, bugs and enhancements through the life cycle', lifecycleBoard(projectItems, lifecycle), true, 'tick one or many, then answer the checklist')}
    ${collapsible('Product and features', `${productBlock(detail.project.productId, detail.project.productId, delivery.products, can('projects.manage'))}${featureBlock(delivery.features)}`, true, 'what this project builds')}
    ${collapsible('Epics, stories and subtasks', hierarchyBlock(projectItems), true, 'epic for each module, stories under it, subtasks under each story')}
    ${collapsible('Workflow check: is the project ready to move on?', workflowBlock(delivery.workflow), true)}
    ${collapsible('Test cases: testers check each case and discuss it', `${await testBlock(delivery)}${can('work.edit') ? collapsible('Add a test case', testFormHtml(items.filter(i => i.projectId === id)), false) : ''}`, true, `${delivery.tests.summary.total} cases`)}
    ${collapsible('Reminders and client meetings', reminderBlock(delivery.reminders, can('work.edit')), true, 'deadlines, follow-ups and meetings')}
    ${delivery.payments ? collapsible('Payment schedule for finance', paymentBlock(delivery.payments, can('costs.manage')), false, 'what the client owes, and when') : ''}
    ${collapsible('Sprints', `<p><a href="#/sprints">Open sprints and the backlog for this project →</a></p>`, false)}`;

  bindCommon();
  bindDelivery(id, delivery);
  bindLifecycle(id);
  bindDocument(id);
  bindProjectForms(id, detail);
}

// The project's finish date, worked out from how long finished work of each type has really taken.
function forecastBlock(f) {
  const status = { 'on-track': tag('On track', 'ok'), 'at-risk': tag('At risk', 'late'), 'no-deadline': tag('No deadline set') }[f.status] || '';
  const margin = f.status === 'at-risk' ? ` · ${-f.slackDays} working days late`
    : f.status === 'on-track' && f.project.deadline ? ` · ${f.slackDays} working days to spare` : '';
  return `<p>${status} Forecast finish <b>${fmtDate(f.finish)}</b>${f.project.deadline ? ` against the deadline ${fmtDate(f.project.deadline)}` : ''}${margin}.</p>
    <p class="muted">${f.remainingDays} working days of work left, shared by ${f.team} developer${f.team === 1 ? '' : 's'} and lead${f.team === 1 ? '' : 's'}.
      Based on ${f.historyItems} finished item${f.historyItems === 1 ? '' : 's'} from the last year.</p>
    ${f.byType.length ? `<div class="scroll"><table><thead><tr><th>Type</th><th class="num">Open</th><th class="num">Typical working days each</th><th class="num">Based on finished items</th></tr></thead><tbody>
      ${f.byType.map(r => `<tr><td>${esc(TYPE_LABEL[r.type] || r.type)}</td><td class="num">${r.open}</td><td class="num">${r.typicalDays}</td>
        <td class="num">${r.basedOn || 'none yet: 3 days assumed'}</td></tr>`).join('')}</tbody></table></div>` : empty('No open work to forecast.')}`;
}

function daysLabel(deadline) {
  const d = daysBetween(today(), deadline);
  return d < 0 ? `${-d} days late` : `${d} days left`;
}

function overviewBlock(p, canManage) {
  if (!canManage) return `<p>${esc(p.description || 'No description.')}</p>`;
  return `<form class="stack" data-deadline>
      ${field('Description', `<textarea name="description" rows="6" maxlength="2000" data-voice>${esc(p.description || '')}</textarea>`)}
      <div class="row">
        ${field('Deadline', `<input type="date" name="deadline" value="${esc(p.deadline || '')}" class="auto">`)}
        <button>Save project details</button>
      </div>
    </form>`;
}

// Bars for each stage (planned span) and each task (start to due), on one scale with the deadline.
function timelineChart(t) {
  const spans = [];
  t.stages.forEach(s => { if (s.start || s.end) spans.push({ label: s.name, kind: 'stage', status: s.status, start: s.start || s.end, end: s.end || s.start }); });
  t.tasks.forEach(k => { if (k.startDate || k.dueDate) spans.push({ label: k.title, kind: 'task', status: k.status, start: k.startDate || k.dueDate, end: k.dueDate || k.startDate }); });
  if (!spans.length && !t.project.deadline) return empty('Set planned dates on stages, or give tasks dates, to see the chart.');

  const dates = spans.flatMap(s => [s.start, s.end]);
  if (t.project.deadline) dates.push(t.project.deadline);
  dates.push(t.today);
  dates.sort();
  const min = dayAfter(dates[0], -2), max = dayAfter(dates[dates.length - 1], 2);
  const total = Math.max(1, daysBetween(min, max));
  const pos = d => (100 * daysBetween(min, d) / total).toFixed(2);
  const width = (a, b) => Math.max(1.2, 100 * (daysBetween(a, b) + 1) / total).toFixed(2);

  const rows = spans.map(s => {
    const done = ['completed', 'fixed', 'done'].includes(s.status);
    return `<div class="gantt-row">
      <div class="gantt-label">${tag(s.kind === 'stage' ? 'Stage' : 'Task', s.kind)} ${esc(s.label)}</div>
      <div class="gantt-track">
        <span class="gantt-bar ${done ? 'done' : ''}" data-left="${pos(s.start)}" data-w="${width(s.start, s.end)}" title="${esc(s.label)}: ${fmtDate(s.start)} to ${fmtDate(s.end)}"></span>
      </div></div>`;
  }).join('');
  const marker = t.project.deadline
    ? `<div class="gantt-marker deadline" data-left="${pos(t.project.deadline)}"><span>Deadline ${fmtDate(t.project.deadline)}</span></div>` : '';
  const todayMark = `<div class="gantt-marker today" data-left="${pos(t.today)}"><span>Today</span></div>`;
  return `<div class="gantt"><div class="gantt-head"><span>${fmtDate(min)}</span><span>${fmtDate(max)}</span></div>
    <div class="gantt-body">${rows}${marker}${todayMark}</div></div>
    <p class="muted">Bars show planned stage dates and task start-to-due dates. Done items are green.</p>`;
}

function teamBlock(detail, canManage) {
  const rows = detail.members.length
    ? `<div class="scroll"><table><thead><tr><th>Person</th><th>Role on this project</th><th>Responsibility</th>${canManage ? '<th></th>' : ''}</tr></thead><tbody>
      ${detail.members.map(m => `<tr><td>${esc(m.name)}</td><td>${tag(PROJECT_ROLES[m.role] || m.role)}</td><td>${esc(m.responsibility)}</td>
        ${canManage ? `<td><button class="link" data-remove-member="${m.userId}">remove</button></td>` : ''}</tr>`).join('')}</tbody></table></div>`
    : empty('No one is assigned to this project yet.');
  const form = canManage ? `<form class="stack" data-member>
      <div class="grid3">
        ${field('Person', `<select name="userId" required>${opts(teamPeople().map(p => [p.id, p.name]), '', 'Choose...')}</select>`)}
        ${field('Role', `<select name="role">${opts(Object.entries(PROJECT_ROLES))}</select>`)}
        ${field('Responsibility', '<input name="responsibility" maxlength="1000" placeholder="e.g. builds the invoice module">')}
      </div>
      <div class="actions"><button>Add or update person</button></div>
    </form>` : '';
  return rows + form;
}

// Client organisations linked to this project (from the Clients page). Linking and unlinking happens here too.
function clientRecordsBlock(projectId, linked, all, canManage) {
  const linkedIds = new Set(linked.map(c => c.clientId));
  const rows = linked.length
    ? `<div class="scroll"><table><thead><tr><th>Client</th><th>Main contact</th><th>Period for this client</th><th>Short description</th><th></th></tr></thead><tbody>
      ${linked.map(c => `<tr>
        <td><a href="#/client/${c.clientId}">${esc(c.name)}</a></td>
        <td>${esc(c.mainContact || '—')}</td>
        <td class="nowrap">${c.startDate ? fmtDate(c.startDate) : '—'} to ${c.endDate ? fmtDate(c.endDate) : '—'}</td>
        <td>${esc(c.shortDescription || '—')}</td>
        <td>${canManage ? `<button class="link" data-unlink-client="${c.clientId}">unlink</button>` : ''}</td></tr>`).join('')}
      </tbody></table></div>`
    : empty('No client is linked to this project yet.');
  if (!canManage) return rows;
  const free = all.filter(c => !linkedIds.has(c.id));
  return rows + `<form class="stack" data-link-client>
      ${field('Link a client to this project', `<select name="clientId" required>${opts(free.map(c => [c.id, c.name]), '', free.length ? 'Choose a client' : 'No free clients. Add one on the Clients page.')}</select>`,
        'Set the period and description for this client on the client page.')}
      <div class="actions"><button>Link client</button></div>
    </form>`;
}

function customerBlock(projectId, detail, all, linked, canManage) {
  const linkedIds = new Set(linked.map(c => c.userId));
  const rows = linked.length
    ? `<div class="scroll"><table><thead><tr><th>Client</th><th>Responsible for</th><th>Keeps in touch</th><th></th></tr></thead><tbody>
      ${linked.map(c => {
        const link = all.flatMap(g => g.projects.map(p => ({ ...p, customerId: g.customerId })))
          .find(x => x.projectId === projectId && x.customerId === c.userId) || {};
        return `<tr><td>${esc(c.name)}</td><td>${esc(link.responsibility || '—')}</td><td>${esc(link.contactOwner || '—')}</td>
          <td>${canManage ? `<button class="link" data-edit-customer="${c.userId}">edit</button>` : ''}</td></tr>`;
      }).join('')}</tbody></table></div>`
    : empty('No clients are linked to this project yet.');
  if (!canManage) return rows;
  const available = customers().filter(c => !linkedIds.has(c.id));
  return rows + `<div class="grid2">
    <form class="stack" data-add-customer>
      ${field('Add a client to this project', `<select name="userId" required>${opts(available.map(c => [c.id, c.name]), '', available.length ? 'Choose...' : 'No free client accounts')}</select>`, 'Create client accounts under Users, with the Client role.')}
      <div class="actions"><button>Link client</button></div>
    </form>
    <form class="stack" data-customer-edit>
      ${field('Client', `<select name="userId">${opts(linked.map(c => [c.userId, c.name]), '', 'Choose a linked client')}</select>`)}
      ${field('What they are responsible for', '<input name="responsibility" maxlength="500" placeholder="e.g. signs off UAT; raises day-to-day issues">')}
      ${field('Who keeps in touch with them', `<select name="contactOwnerId">${opts(teamPeople().map(p => [p.id, p.name]), '', 'Nobody yet')}</select>`)}
      <div class="actions"><button>Save responsibility</button></div>
    </form></div>`;
}

function stagesBlock(detail) {
  return detail.stages.map(s => {
    const questionsHtml = questionnaireHtml(s);
    return `<details class="stage" ${s.status === 'in-progress' ? 'open' : ''}>
      <summary><span><b>${s.order}. ${esc(s.name)}</b> ${tag(STAGE_STATUS[s.status], s.status === 'completed' ? 'ok' : '')}
        ${s.requiresAcceptance ? tag('needs written acceptance', 'bad') : ''}</span>
        <small class="muted">${s.plannedStart ? fmtDate(s.plannedStart) : '—'} to ${s.plannedEnd ? fmtDate(s.plannedEnd) : '—'}</small></summary>
      <div class="section-body">
        <p class="procedure"><b>Procedure.</b> ${esc(s.procedure)}</p>
        ${can('projects.manage') ? `<form class="grid3" data-stage="${s.id}">
          ${field('Owner (responsible person)', `<select name="ownerId">${opts(teamPeople().map(p => [p.id, p.name]), s.ownerId, 'Nobody yet')}</select>`)}
          ${field('Planned start', `<input type="date" name="plannedStart" value="${esc(s.plannedStart || '')}">`)}
          ${field('Planned end', `<input type="date" name="plannedEnd" value="${esc(s.plannedEnd || '')}">`)}
          <div class="actions"><button>Save dates and owner</button></div>
        </form>` : `<p>Owner: ${esc(personName(s.ownerId))}</p>`}
        <div class="row">
          <button class="ghost" data-check="${s.id}">Check: what is still missing?</button>
          ${can('stages.complete') && s.status !== 'completed' ? `<button data-complete="${s.id}">Mark stage completed</button>` : ''}
          ${can('stages.complete') && s.status === 'completed' ? `<button class="ghost" data-reopen="${s.id}">Reopen stage</button>` : ''}
          ${s.status === 'not-started' && can('stages.answer') ? `<button class="ghost" data-start="${s.id}">Start this stage</button>` : ''}
        </div>
        <div data-missing="${s.id}"></div>
        ${questionsHtml}
        <div class="bugs-for-stage" data-stage-bugs="${s.id}"></div>
      </div></details>`;
  }).join('');
}

// The questionnaire. Each answer is saved on its own, so nothing is lost if the page is closed.
function questionnaireHtml(stage) {
  if (!can('stages.answer')) return '';
  return `<form class="stack questionnaire" data-questions="${stage.id}">
    ${QUESTION_ORDER.map(key => {
      const q = QUESTIONS[key];
      const current = stage.answers?.[key] ?? '';
      const input = q.type === 'choice'
        ? `<select name="${key}">${opts([['', '— not answered —'], ...q.options], current)}</select>`
        : `<textarea name="${key}" rows="2" maxlength="5000" data-voice>${esc(current)}</textarea>`;
      return field(q.label, input, q.help);
    }).join('')}
    ${(stage.prerequisites || []).length ? `<h3>Prerequisites before the next stage</h3>
      <p class="muted">Each one must be recorded before this stage can be completed.</p>` : ''}
    ${(stage.prerequisites || []).map(p => {
      const current = stage.answers?.[p.key] ?? '';
      return field(p.label, `<textarea name="${p.key}" rows="2" maxlength="2000" data-voice placeholder="${esc(p.guidance)}">${esc(current)}</textarea>`,
        `${p.kind === 'email' ? 'Email' : p.kind === 'approval' ? 'Approval' : p.kind === 'verification' ? 'Verification' : 'Confirmation'}: ${p.guidance}`);
    }).join('')}
    <div class="actions"><button>Save answers</button></div>
  </form>`;
}

function reportBlock(report) {
  const all = [...report.tasks, ...report.bugs];
  if (!all.length) return empty('No tasks or bugs yet. Create one from Tasks or Features & bugs.');
  return all.map(r => {
    const first = r.timeline[0]?.at;
    return `<details class="task-report">
      <summary>
        <span><b>${esc(r.item.title)}</b> ${tag(r.item.type)} ${tag(STATUS[r.item.status] || r.item.status, ['fixed', 'done'].includes(r.item.status) ? 'ok' : '')}</span>
        <small class="muted">${r.item.assignees.map(a => esc(a.name)).join(', ') || 'unassigned'} · ${r.timeline.length} steps${r.reworks ? ` · ${r.reworks} rework${r.reworks > 1 ? 's' : ''}` : ''}${r.totalMinutes != null ? ` · ${fmtMinutes(r.totalMinutes)} end to end` : ''}</small>
      </summary>
      <div class="section-body">
        <p class="muted">Started ${fmtDT(first)} · Assigned by ${esc(r.item.assignees[0]?.assignedByName || '—')}${r.testingRounds ? ` · given for testing ${r.testingRounds} time(s)` : ''}${r.clientConfirmed ? ' · client confirmed' : ''}</p>
        ${timelineTable(r.timeline)}
        ${r.clientFeedback.length ? `<h3>Client feedback</h3><ul class="plain">${r.clientFeedback.map(f => `<li>${fmtDT(f.at)}: ${esc(f.note)}</li>`).join('')}</ul>` : ''}
        <p><a href="#/item/${r.item.id}">Open this item →</a></p>
      </div></details>`;
  }).join('');
}

// Costs for this project. Categories and suppliers are free: suggestions come from earlier entries, and new ones can be typed.
function costsBlock(data, suppliers) {
  const totals = data.totals.length
    ? data.totals.map(t => `<span class="tag ok">${esc(t.currency)} ${money(t.amount)}</span>`).join(' ')
    : '<span class="muted">Nothing recorded yet.</span>';
  const rows = data.costs.length
    ? `<div class="scroll"><table><thead><tr><th>Date</th><th>Category</th><th>Supplier</th><th>What it was for</th><th class="num">Amount</th><th></th></tr></thead><tbody>
      ${data.costs.map(c => `<tr><td>${fmtDate(c.incurredOn)}</td><td>${esc(c.category)}</td><td>${esc(c.supplier || '—')}</td>
        <td>${esc(c.description || '—')}</td><td class="num">${esc(c.currency)} ${money(c.amount)}</td>
        <td><button class="link" data-del-cost="${c.id}">remove</button></td></tr>`).join('')}</tbody></table></div>`
    : empty('No costs recorded for this project yet.');
  const byCategory = data.byCategory.length
    ? `<p class="muted">By category: ${data.byCategory.map(c => `${esc(c.category)} ${esc(c.currency)} ${money(c.amount)}`).join(' · ')}</p>` : '';

  return `<p>Total: ${totals}</p>${byCategory}${rows}
    <h3>Record a cost</h3>
    <form class="stack" data-cost>
      <datalist id="cost-categories">${data.categories.map(c => `<option value="${esc(c)}"></option>`).join('')}</datalist>
      <div class="grid3">
        ${field('Category', '<input name="category" list="cost-categories" required maxlength="80" placeholder="e.g. Travel, Software, Hosting">', 'Pick a suggestion, or type your own.')}
        ${field('Amount', '<input name="amount" type="number" min="0.01" step="0.01" required placeholder="0.00">')}
        ${field('Currency', '<input name="currency" maxlength="3" value="INR" placeholder="INR">')}
      </div>
      <div class="grid2">
        ${field('Supplier (from the list)', `<select name="supplierId">${opts(suppliers.map(s => [s.id, s.name]), '', 'Choose, or type a new one')}</select>`)}
        ${field('Or add a new supplier', '<input name="supplierName" maxlength="160" placeholder="Supplier name">', 'A name you type here is added to the supplier list.')}
      </div>
      ${field('What was it for', '<textarea name="description" rows="3" maxlength="5000" data-voice placeholder="A short note, for example: flights for the client visit"></textarea>')}
      <div class="grid2">
        ${field('Date', '<input type="date" name="incurredOn">', 'Leave empty for today.')}
      </div>
      <div class="actions"><button>Save cost</button></div>
    </form>
    <h3>Add a supplier in advance</h3>
    <form class="stack" data-supplier>
      <div class="grid2">
        ${field('Supplier name', '<input name="name" required maxlength="160">')}
        ${field('Contact details (optional)', '<input name="contact" maxlength="500" placeholder="Phone, email or address">')}
      </div>
      <div class="actions"><button class="ghost">Add supplier</button></div>
    </form>`;
}

// Money in the local format, always with two decimal places.
const money = n => Number(n).toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });

function bindProjectForms(id, detail) {
  onSubmit('[data-link-client]', async d => {
    await api('POST', `/api/clients/${d.clientId}/projects`, { projectId: id });
  }, 'Client linked. Set its period and description on the client page.');
  $$('[data-unlink-client]').forEach(b => {
    b.onclick = async () => {
      if (!confirm('Unlink this client from the project?')) return;
      try { await api('DELETE', `/api/clients/${b.dataset.unlinkClient}/projects/${id}`); toast('Client unlinked'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  onSubmit('[data-cost]', async d => {
    await api('POST', `/api/projects/${id}/costs`, {
      supplierId: d.supplierId || null,
      supplierName: d.supplierName || null,
      category: d.category,
      amount: Number(d.amount),
      currency: d.currency || 'INR',
      incurredOn: d.incurredOn || null,
      description: d.description || '',
    });
  }, 'Cost recorded');
  onSubmit('[data-supplier]', async d => {
    await api('POST', '/api/suppliers', { name: d.name, contact: d.contact || '' });
  }, 'Supplier added');
  $$('[data-del-cost]').forEach(b => {
    b.onclick = async () => {
      if (!confirm('Remove this cost?')) return;
      try { await api('DELETE', `/api/costs/${b.dataset.delCost}`); toast('Cost removed'); await refresh(); } catch (err) { toast(err.message); }
    };
  });
  onSubmit('[data-deadline]', async d => {
    await api('PATCH', `/api/projects/${id}`, { description: d.description ?? '', deadline: d.deadline || null });
  }, 'Project details saved');

  onSubmit('[data-member]', async d => {
    await api('POST', `/api/projects/${id}/members`, { userId: d.userId, role: d.role, responsibility: d.responsibility || '' });
  }, 'Team updated');
  $$('[data-remove-member]').forEach(b => {
    b.onclick = async () => {
      try { await api('DELETE', `/api/projects/${id}/members/${b.dataset.removeMember}`); toast('Removed'); await refresh(); } catch (err) { toast(err.message); }
    };
  });

  onSubmit('[data-add-customer]', async d => {
    await api('POST', `/api/projects/${id}/customers`, { userId: d.userId });
  }, 'Client linked');

  const ce = $('[data-customer-edit]');
  if (ce) {
    ce.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(ce));
      try {
        await api('PATCH', `/api/projects/${id}/customers/${d.userId}`, {
          responsibility: d.responsibility, contactOwnerId: d.contactOwnerId || null,
        });
        toast('Responsibility saved');
        await refresh();
      } catch (err) { toast(err.message); }
    };
  }

  detail.stages.forEach(s => {
    const f = $(`[data-stage="${s.id}"]`);
    if (f) f.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(f));
      try {
        await api('PATCH', `/api/stages/${s.id}`, { ownerId: d.ownerId || null, plannedStart: d.plannedStart || null, plannedEnd: d.plannedEnd || null });
        toast('Stage saved');
        await refresh();
      } catch (err) { toast(err.message); }
    };

    const q = $(`[data-questions="${s.id}"]`);
    if (q) q.onsubmit = async e => {
      e.preventDefault();
      const values = Object.fromEntries(new FormData(q));
      try {
        for (const key of [...QUESTION_ORDER, ...(s.prerequisites || []).map(p => p.key)]) {
          const value = (values[key] ?? '').trim();
          if (value !== (s.answers?.[key] ?? '').trim()) {
            await api('PUT', `/api/stages/${s.id}/answers/${key}`, { value });
          }
        }
        toast('Answers saved');
        await refresh();
      } catch (err) { toast(err.message); }
    };

    const check = $(`[data-check="${s.id}"]`);
    if (check) check.onclick = async () => {
      const r = await api('GET', `/api/stages/${s.id}/check`);
      $(`[data-missing="${s.id}"]`).innerHTML = r.ready
        ? `<p class="ok-text">${tag('Ready to complete', 'ok')} Everything the procedure asks for is in place.</p>`
        : `<div class="missing"><b>Still missing:</b><ul>${r.missing.map(m => `<li>${esc(m)}</li>`).join('')}</ul></div>`;
    };
    const done = $(`[data-complete="${s.id}"]`);
    if (done) done.onclick = async () => {
      try { await api('PATCH', `/api/stages/${s.id}`, { status: 'completed' }); toast('Stage completed'); await refresh(); }
      catch (err) {
        toast(err.message);
        if (err.missing) $(`[data-missing="${s.id}"]`).innerHTML = `<div class="missing"><b>Cannot complete yet:</b><ul>${err.missing.map(m => `<li>${esc(m)}</li>`).join('')}</ul></div>`;
      }
    };
    const reopen = $(`[data-reopen="${s.id}"]`);
    if (reopen) reopen.onclick = async () => {
      try { await api('PATCH', `/api/stages/${s.id}`, { status: 'in-progress' }); toast('Stage reopened'); await refresh(); } catch (err) { toast(err.message); }
    };
    const start = $(`[data-start="${s.id}"]`);
    if (start) start.onclick = async () => {
      try { await api('PATCH', `/api/stages/${s.id}`, { status: 'in-progress' }); await refresh(); } catch (err) { toast(err.message); }
    };
    const bugsBox = $(`[data-stage-bugs="${s.id}"]`);
    if (bugsBox) {
      const bugs = items.filter(i => i.type === 'bug' && i.stageId === s.id);
      bugsBox.innerHTML = `<h3>Bugs raised in this stage (${bugs.length})</h3>${bugRows(bugs)}`;
    }
  });
}

// ---------- Sprints and backlog ----------
async function viewSprints(_, params) {
  const projectId = params.get('project') || projects[0]?.id || '';
  const sprints = (await api('GET', `/api/sprints?projectId=${projectId}`)).sprints;
  sprintsCache = (await api('GET', '/api/sprints')).sprints;
  const backlog = projectId ? (await api('GET', `/api/backlog?projectId=${projectId}`)).items : [];

  app.innerHTML = pageHead('Sprints and backlog', 'Plan work in time-boxed sprints. Each sprint has a goal, a burndown and a retrospective.') + `
    <div class="row"><label class="row"><span class="lbl">Project</span>
      <select class="auto" data-project-pick>${opts(projects.map(p => [p.id, p.name]), projectId)}</select></label></div>
    ${can('sprints.manage') && projectId ? collapsible('New sprint', `<form class="stack" data-new-sprint>
      <div class="grid2">
        ${field('Sprint name', '<input name="name" required maxlength="120" placeholder="Sprint 1">')}
        ${field('Goal', '<input name="goal" maxlength="2000" placeholder="What the sprint must achieve">')}
      </div>
      <div class="grid2">
        ${field('Starts', '<input type="date" name="startDate" required>')}
        ${field('Ends', '<input type="date" name="endDate" required>')}
      </div>
      <div class="actions"><button>Create sprint</button></div>
    </form>`, false) : ''}
    ${!projectId ? empty('No projects yet. Create one on the Projects page, then plan sprints for it.') : sprints.length ? '' : empty('No sprints yet for this project. Create the first one below.')}
    ${sprints.map(s => `<section class="card">
      <h2>${esc(s.name)} ${tag(s.status, s.status === 'active' ? 'ok' : '')}</h2>
      <p class="muted">${fmtDate(s.startDate)} to ${fmtDate(s.endDate)}</p>
      <p>${esc(s.goal) || '<span class="muted">No goal set.</span>'}</p>
      <div class="row">
        ${can('sprints.manage') && s.status === 'planned' ? `<button data-sprint-status="${s.id}" data-to="active">Start sprint</button>` : ''}
        ${can('sprints.manage') && s.status === 'active' ? `<button class="ghost" data-sprint-status="${s.id}" data-to="closed">Close sprint</button>` : ''}
      </div>
      <div data-burn="${s.id}"></div>
      ${collapsible('Work in this sprint', taskRowsForSprint(s.id), false)}
      ${collapsible('Retrospective', retroForm(s.id), false)}
    </section>`).join('')}
    ${collapsible(`Backlog: not yet planned (${backlog.length})`, backlogTable(backlog, sprints), true)}`;

  bindCommon();
  const pick = $('[data-project-pick]');
  if (pick) pick.onchange = () => { location.hash = `#/sprints?project=${pick.value}`; };
  onSubmit('[data-new-sprint]', async d => {
    await api('POST', '/api/sprints', { projectId, name: d.name, goal: d.goal, startDate: d.startDate, endDate: d.endDate });
  }, 'Sprint created');
  $$('[data-sprint-status]').forEach(b => {
    b.onclick = async () => {
      try { await api('PATCH', `/api/sprints/${b.dataset.sprintStatus}`, { status: b.dataset.to }); toast('Sprint updated'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  for (const s of sprints) {
    const box = $(`[data-burn="${s.id}"]`);
    if (box) box.innerHTML = await burndownHtml(s.id);
    const rf = $(`[data-retro="${s.id}"]`);
    if (rf) rf.onsubmit = async e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(rf));
      try { await api('POST', `/api/sprints/${s.id}/retro`, d); toast('Retrospective saved'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  }
  $$('[data-to-sprint]').forEach(sel => {
    sel.onchange = async () => {
      try { await api('PATCH', `/api/items/${sel.dataset.toSprint}`, { sprintId: sel.value || null, clearSprint: !sel.value }); toast('Moved'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
}

function taskRowsForSprint(sprintId) {
  const list = items.filter(i => i.sprintId === sprintId);
  return list.length ? taskRows(list) : empty('Nothing in this sprint yet. Move items here from the backlog.');
}

async function burndownHtml(sprintId) {
  const b = await api('GET', `/api/sprints/${sprintId}/burndown`);
  if (!b.totalPoints) return '<p class="muted">Give items story points to see the burndown.</p>';
  const max = b.totalPoints;
  return `<div class="burn"><div class="burn-head">Burndown: ${b.donePoints} of ${b.totalPoints} points done</div>
    ${b.points.map(p => `<div class="burn-row"><span class="burn-date">${fmtDate(p.date)}</span>
      <span class="burn-track"><i class="ideal" data-w="${(100 * p.ideal / max).toFixed(0)}"></i>${p.actual != null ? `<i class="actual" data-w="${(100 * p.actual / max).toFixed(0)}"></i>` : ''}</span>
      <span class="muted">${p.actual != null ? `${p.actual} left` : ''} · ideal ${p.ideal}</span></div>`).join('')}
    <p class="muted">Grey is the ideal pace. Blue is what is actually left.</p></div>`;
}

function retroForm(sprintId) {
  return `<form class="stack" data-retro="${sprintId}">
    ${field('What went well', '<textarea name="wentWell" rows="2" maxlength="5000" data-voice></textarea>')}
    ${field('What did not work', '<textarea name="notWorked" rows="2" maxlength="5000" data-voice></textarea>')}
    ${field('What we will change next sprint', '<textarea name="actions" rows="2" maxlength="5000" data-voice></textarea>')}
    <div class="actions"><button>Save retrospective</button></div>
  </form>`;
}

function backlogTable(list, sprints) {
  if (!list.length) return empty('The backlog is empty.');
  return `<div class="scroll"><table><thead><tr><th>Item</th><th>Points</th><th>Move to sprint</th></tr></thead><tbody>
    ${list.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${i.storyPoints ?? '—'}</td>
      <td><select data-to-sprint="${i.id}">${opts(sprints.map(s => [s.id, s.name]), '', 'Keep in backlog')}</select></td></tr>`).join('')}
    </tbody></table></div>`;
}

// ---------- Features and bugs ----------
// Labels for the work types. A "feature" is shown as a story: the unit that is built, under an epic.
const TYPE_LABEL = { epic: 'Epic', feature: 'Story', bug: 'Bug', enhancement: 'Enhancement', task: 'Task', subtask: 'Subtask', announcement: 'Announcement' };

async function viewWork(_, params) {
  const show = params.get('show') || 'epics';
  const epics = items.filter(i => i.type === 'epic');
  const features = items.filter(i => i.type === 'feature');
  const bugs = items.filter(i => i.type === 'bug');
  const enhancements = items.filter(i => i.type === 'enhancement');
  const announcements = items.filter(i => i.type === 'announcement');
  const formType = { epics: 'epic', features: 'feature', bugs: 'bug', enhancements: 'enhancement', announcements: 'announcement' }[show] || 'feature';
  const tabs = [['epics', 'Epics', epics.length], ['features', 'Stories', features.length], ['bugs', 'Bugs', bugs.length],
    ['enhancements', 'Enhancements', enhancements.length], ['announcements', 'Announcements', announcements.length]];

  const body = show === 'bugs' ? card('All bugs', bugRows(bugs))
    : show === 'enhancements' ? card('All enhancements', taskRows(enhancements))
    : show === 'announcements' ? card('All announcements', taskRows(announcements))
    : show === 'features' ? card('All stories', storyRows(features, items))
    : card('All epics', epicRows(epics, features, items));

  app.innerHTML = pageHead('Epics, stories and bugs', 'An epic is the bigger picture of a module. A story is what gets built, with subtasks and tasks under it. A bug belongs to a story.') + `
    <div class="tabs">${tabs.map(([k, l, n]) => `<a href="#/work?show=${k}" class="${k === show ? 'on' : ''}">${l} (${n})</a>`).join('')}</div>
    ${can('work.edit') ? collapsible('Import a file', importPanel(), false, 'CSV or Excel: many items at once') : ''}
    ${can('work.edit') ? collapsible(`New ${TYPE_LABEL[formType].toLowerCase()}`, newItemForm(formType), true) : ''}
    ${can('work.edit') && show === 'features' ? collapsible('New subtask under a story or task', newItemForm('subtask'), false) : ''}
    ${body}`;

  bindCommon();
  const submitNewItem = async d => {
    await api('POST', '/api/items', {
      type: d.type, title: d.title, description: d.description, projectId: d.projectId || null,
      parentId: d.parentId || null, severity: d.severity || null, assigneeIds: [me.id],
      ...briefValues(d, d.type), priority: d.priority || null,
    });
  };
  // Each form has its own id, so the subtask form and the type form on this page both submit.
  onSubmit(`#new-item-${formType}`, submitNewItem, 'Saved');
  if (show === 'features') onSubmit('#new-item-subtask', submitNewItem, 'Saved');
  bindImport();
}

// Stories as a table, with the epic each one sits under and how many subtasks and bugs it has.
function storyRows(features, all) {
  if (!features.length) return empty('No stories yet.');
  return `<div class="scroll"><table><thead><tr><th>Story</th><th>Epic</th><th>Project</th><th>Status</th><th>Subtasks</th><th>Bugs</th><th>Open bugs</th></tr></thead><tbody>
    ${features.map(f => {
      const epic = f.parentId ? all.find(i => i.id === f.parentId) : null;
      const subs = all.filter(i => i.parentId === f.id && i.type === 'subtask').length;
      const mine = all.filter(i => i.parentId === f.id && i.type === 'bug');
      const open = mine.filter(b => !['fixed', 'done'].includes(b.status)).length;
      return `<tr><td><a href="#/item/${f.id}">${esc(f.title)}</a></td><td>${epic ? esc(epic.title) : '<span class="muted">No epic</span>'}</td>
        <td>${esc(projectName(f.projectId))}</td><td>${tag(STATUS[f.status] || f.status)}</td><td>${subs}</td><td>${mine.length}</td><td>${open}</td></tr>`;
    }).join('')}</tbody></table></div>`;
}

// Epics as a table, with the number of stories under each.
function epicRows(epics, features) {
  if (!epics.length) return empty('No epics yet. An epic groups the stories of one module.');
  return `<div class="scroll"><table><thead><tr><th>Epic</th><th>Project</th><th>Status</th><th>Stories</th></tr></thead><tbody>
    ${epics.map(e => `<tr><td><a href="#/item/${e.id}">${esc(e.title)}</a></td><td>${esc(projectName(e.projectId))}</td>
      <td>${tag(STATUS[e.status] || e.status)}</td><td>${features.filter(f => f.parentId === e.id).length}</td></tr>`).join('')}</tbody></table></div>`;
}

// The epic > story > subtask tree for one project, shown on the project page.
function hierarchyBlock(projectItems) {
  const epics = projectItems.filter(i => i.type === 'epic');
  const stories = projectItems.filter(i => i.type === 'feature');
  const subtasks = projectItems.filter(i => i.type === 'subtask');
  if (!epics.length && !stories.length) return empty('No epics or stories yet. Add an epic for each module, then the stories under it.');
  const line = i => `<a href="#/item/${i.id}">${esc(i.title)}</a> ${tag(STATUS[i.status] || i.status, ['fixed', 'done'].includes(i.status) ? 'ok' : '')}`;
  const storyTree = (story) => {
    const subs = subtasks.filter(s => s.parentId === story.id);
    return `<li>${line(story)}${subs.length ? `<ul class="plain">${subs.map(s => `<li>${line(s)}</li>`).join('')}</ul>` : ''}</li>`;
  };
  const orphans = stories.filter(s => !s.parentId || !epics.some(e => e.id === s.parentId));
  return `<ul class="plain">${epics.map(e => {
    const mine = stories.filter(s => s.parentId === e.id);
    return `<li><b>Epic:</b> ${line(e)}${mine.length ? `<ul class="plain">${mine.map(storyTree).join('')}</ul>` : '<p class="muted">No stories under this epic yet.</p>'}</li>`;
  }).join('')}${orphans.length ? `<li><b>Stories without an epic</b><ul class="plain">${orphans.map(storyTree).join('')}</ul></li>` : ''}</ul>`;
}

function importPanel() {
  return `<p class="muted">Download a template, fill in one row per item, and import it here. Use the Excel template for dropdown lists, or the CSV template for plain text. If any row has a problem, nothing is saved and every problem is listed below.</p>
    <div class="actions"><button type="button" class="ghost" data-template="xlsx">Download Excel template</button>
      <button type="button" class="ghost" data-template="csv">Download CSV template</button></div>
    <form class="stack" data-import>
      ${field('Filled-in file', '<input type="file" name="file" accept=".xlsx,.csv" required>', 'An .xlsx or .csv file of up to 5 MB and 1000 rows.')}
      <div class="actions"><button>Import</button></div>
    </form>
    <div data-import-result></div>`;
}

function bindImport() {
  $$('[data-template]').forEach(b => b.onclick = async () => {
    const csv = b.dataset.template === 'csv';
    try { await download(`/api/items/template${csv ? '?format=csv' : ''}`, csv ? 'items-template.csv' : 'items-template.xlsx'); }
    catch (err) { toast(err.message); }
  });
  const form = $('[data-import]');
  if (!form) return;
  form.onsubmit = async e => {
    e.preventDefault();
    const result = $('[data-import-result]');
    const button = $('button', form);
    button.disabled = true;
    try {
      const file = form.elements.file.files[0];
      const csv = /\.csv$/i.test(file.name);
      const { ok, data } = await upload(`/api/items/import${csv ? '?format=csv' : ''}`, file);
      if (ok) {
        toast(`Imported ${data.created}: ${data.features} stories, ${data.bugs} bugs, ${data.enhancements} enhancements, ${data.announcements} announcements`);
        await refresh();
        return;
      }
      result.innerHTML = `<p class="error">${esc(data.error || 'The import failed.')}</p>
        ${data.rows ? `<div class="scroll"><table><thead><tr><th>Row</th><th>Column</th><th>Problem</th></tr></thead><tbody>
          ${data.rows.map(r => `<tr><td>${r.row}</td><td>${esc(r.column)}</td><td>${esc(r.message)}</td></tr>`).join('')}
        </tbody></table></div>` : ''}`;
    } catch (err) { toast(err.message); }
    button.disabled = false;
  };
}

function newItemForm(type) {
  const features = items.filter(i => i.type === 'feature');
  const epics = items.filter(i => i.type === 'epic');
  const parents = items.filter(i => i.type === 'feature' || i.type === 'task');
  return `<form class="stack" data-new-item id="new-item-${type}">
    <input type="hidden" name="type" value="${type}">
    <div class="grid3">
      ${field('Project', `<select name="projectId" required>${opts(projects.map(p => [p.id, p.name]), '', 'Choose...')}</select>`)}
      ${type === 'bug' ? field('Belongs to story', `<select name="parentId" required>${opts(features.map(f => [f.id, f.title]), '', 'Choose a story')}</select>`) : ''}
      ${type === 'feature' ? field('Epic (optional)', `<select name="parentId">${opts(epics.map(e => [e.id, e.title]), '', 'No epic yet')}</select>`) : ''}
      ${type === 'subtask' ? field('Belongs to story or task', `<select name="parentId" required>${opts(parents.map(f => [f.id, `${TYPE_LABEL[f.type]}: ${f.title}`]), '', 'Choose a story or task')}</select>`) : ''}
      ${type === 'bug' ? field('Severity', `<select name="severity">${opts(SEVERITY.map(s => [s, s]), 'medium')}</select>`) : ''}
      ${field('Priority', `<select name="priority">${opts(PRIORITY.map(p => [p, p]), '', 'Not set')}</select>`)}
    </div>
    ${field('Title', `<input name="title" required maxlength="200" placeholder="${type === 'bug' ? 'What went wrong?' : 'What does the client get?'}">`)}
    ${field('Details', '<textarea name="description" rows="3" maxlength="5000" data-voice placeholder="Any background that helps"></textarea>')}
    ${briefFields(type)}
    <div class="actions"><button>Create ${type}</button></div>
  </form>`;
}

// ---------- Morning report: what each person did on the last working day ----------
// Morning report for one day, or a date range, optionally for one person. Supervisors and administrators see
// the people in their reporting line; the server enforces that.
async function viewMorning(_, params) {
  const date = params.get('date') || '';
  const user = params.get('user') || '';
  const from = params.get('from') || date || dayAfter(today(), -1);
  const to = params.get('to') || from;
  const scope = params.get('scope') || 'team';
  const query = new URLSearchParams({ from, to, scope, ...(user ? { userId: user } : {}) });
  const r = await api('GET', `/api/reports/morning?${query}`);
  const scopeOptions = [['team', 'My team'], ['self', 'Only me'], ...(can('reports.management') ? [['all', 'Everyone']] : [])];
  const days = r.days ?? [r];
  const sum = key => days.reduce((n, d) => n + d.summary[key], 0);
  const kpi = (value, label) => `<div class="kpi"><b>${esc(value)}</b><span>${esc(label)}</span></div>`;
  const shownFrom = r.from ?? r.date;
  const shownTo = r.to ?? r.date;
  const people = teamPeople();
  app.innerHTML = pageHead('Morning report', 'What each person did, what is stopping them, and what comes next. Use it to lead the morning meeting.') + `
    <section class="card">
      <form class="row" id="morning-filter">
        ${field('From', `<input type="date" name="from" value="${esc(shownFrom)}" max="${esc(today())}">`)}
        ${field('To', `<input type="date" name="to" value="${esc(shownTo)}" max="${esc(today())}">`)}
        ${field('Who', `<select name="scope">${opts(scopeOptions, scope)}</select>`)}
        ${field('Person', `<select name="user"><option value="">Everyone in this view</option>${people.map(p => `<option value="${p.id}" ${p.id === user ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select>`)}
        <button class="ghost">Show</button>
      </form>
      <p class="muted">${days.length > 1 ? `${days.length} days, person-days shown in the totals.` : `Day: ${fmtDate(shownFrom)}.`}</p>
      <div class="kpis">
        ${kpi(`${sum('present')} of ${sum('team')}`, 'Present')}
        ${kpi(`${sum('logged')} of ${sum('team')}`, 'Logged their work')}
        ${kpi(sum('hours'), 'Hours logged')}
        ${kpi(sum('blockers'), 'Blockers')}
        ${kpi(sum('overdue'), 'Overdue items')}
      </div>
    </section>
    ${days.map(d => `<section class="morning-day"><h2>${fmtDate(d.date)}</h2>
      ${d.people.map(morningPerson).join('') || card('Team', empty('Nobody matches this filter. Supervisors see their reporting line; administrators see everyone.'))}
    </section>`).join('')}`;

  const form = $('#morning-filter');
  form.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(form));
    location.hash = `#/morning?from=${d.from}&to=${d.to}&scope=${d.scope}${d.user ? `&user=${d.user}` : ''}`;
  };
}

// Search any feature, bug, enhancement or task by its text, with optional type and status filters.
async function viewSearch(_, params) {
  const q = params.get('q') || '';
  const type = params.get('type') || '';
  const status = params.get('status') || '';
  const query = new URLSearchParams({ ...(q ? { q } : {}), ...(type ? { type } : {}), ...(status ? { status } : {}) });
  const r = await api('GET', `/api/items/search?${query}`);
  const typeOptions = [['epic', 'Epic'], ['feature', 'Story'], ['subtask', 'Subtask'], ['bug', 'Bug'], ['enhancement', 'Enhancement'], ['announcement', 'Announcement'], ['task', 'Task']];
  const statusOptions = [['open', 'Requested'], ['in-progress', 'In development'], ['ready-for-test', 'Ready for test'],
    ['in-test', 'In test'], ['fixed', 'Delivered'], ['done', 'Accepted by client']];
  app.innerHTML = pageHead('Search items', 'Find any feature, bug, enhancement or task by its title, details, acceptance criteria or steps.') + `
    <section class="card">
      <form class="row" id="item-search">
        ${field('Search for', `<input type="search" name="q" value="${esc(q)}" placeholder="e.g. invoice, SSO, timeout">`)}
        ${field('Type', `<select name="type">${opts(typeOptions, type, 'Any type')}</select>`)}
        ${field('Status', `<select name="status">${opts(statusOptions, status, 'Any status')}</select>`)}
        <button>Search</button>
      </form>
    </section>
    ${card(`Results (${r.total}${r.total > r.rows.length ? `, showing the first ${r.rows.length}` : ''})`, r.rows.length ? `<div class="scroll"><table><thead><tr><th>Title</th><th>Type</th><th>Project</th><th>Status</th><th>Assigned to</th><th>Due</th></tr></thead><tbody>
      ${r.rows.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${tag(i.type)}</td><td>${esc(i.project)}</td>
        <td>${tag(STATUS[i.status] || i.status, ['fixed', 'done'].includes(i.status) ? 'ok' : '')}</td><td>${esc(i.assignees) || '<span class="muted">Nobody yet</span>'}</td>
        <td>${fmtDate(i.dueDate)}</td></tr>`).join('')}
      </tbody></table></div>` : empty('Nothing matches. Try a shorter word or clear the filters.'))}`;

  const form = $('#item-search');
  form.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(form));
    location.hash = `#/search?${new URLSearchParams({ ...(d.q ? { q: d.q } : {}), ...(d.type ? { type: d.type } : {}), ...(d.status ? { status: d.status } : {}) })}`;
  };
}

const itemLink = item => item ? `<a href="#/item/${item.id}">${esc(item.title)}</a> ${tag(item.type)}` : '';

function morningPerson(p) {
  const status = p.attendance.status;
  const note = `${status}${p.hours ? ` · ${p.hours} h logged` : ''}${p.presented ? ' · presented' : ''}`;
  const entries = p.entries.filter(e => e.kind !== 'blocker');
  return collapsible(p.name, `
    ${p.talkingPoints.length ? `<div class="talking"><b>Raise in the meeting</b><ul class="plain">${p.talkingPoints.map(t => `<li>${esc(t)}</li>`).join('')}</ul></div>` : ''}
    <div class="grid2">
      <div>
        <h3>Work done</h3>
        ${entries.length ? `<ul class="logs">${entries.map(e => `<li class="kind-${esc(e.kind)}">
          <div class="meta">${tag(KIND[e.kind] || e.kind)}${tag(`${e.hours} h`)} ${itemLink(e.item)}</div><p>${esc(e.text)}</p></li>`).join('')}</ul>` : empty('Nothing logged.')}
        ${p.steps.length ? `<h3>Steps recorded</h3><ul class="plain">${p.steps.map(t => `<li><b>${esc(t.label)}</b> ${itemLink(t.item)} <span class="muted">${fmtTime(t.at)}</span>${t.note ? `<br><span class="muted">${esc(t.note)}</span>` : ''}</li>`).join('')}</ul>` : ''}
      </div>
      <div>
        ${p.blockers.length ? `<h3>Blockers</h3><ul class="logs">${p.blockers.map(b => `<li class="kind-blocker"><p>${esc(b)}</p></li>`).join('')}</ul>` : ''}
        <h3>Next up (${p.openItems} open)</h3>
        ${p.nextUp.length ? `<ul class="plain">${p.nextUp.map(i => `<li>${itemLink(i)} ${i.overdue ? tag(`overdue ${fmtDate(i.dueDate)}`, 'sev-high') : i.dueDate ? `<span class="muted">due ${fmtDate(i.dueDate)}</span>` : ''}</li>`).join('')}</ul>` : empty('Nothing assigned.')}
      </div>
    </div>`, p.talkingPoints.length > 0, esc(note));
}

// ---------- Insights: each person's productivity over a period ----------
async function viewInsights(_, params) {
  const from = params.get('from') || dayAfter(today(), -29);
  const to = params.get('to') || today();
  const user = params.get('user') || '';
  const r = await api('GET', `/api/reports/insights?${new URLSearchParams({ from, to, ...(user ? { userId: user } : {}) })}`);
  const t = r.totals;
  const kpi = (value, label) => `<div class="kpi"><b>${esc(value)}</b><span>${esc(label)}</span></div>`;
  const noted = r.rows.filter(p => p.observations.length);
  app.innerHTML = pageHead('Insights', 'How much was done, how reliably, and where people need help. Figures come from logged work and recorded steps. Work shared by several people counts in full for each of them.') + `
    <section class="card">
      <form class="row" id="insight-filter">
        ${field('From', `<input type="date" name="from" value="${esc(r.from)}">`)}
        ${field('To', `<input type="date" name="to" value="${esc(r.to)}">`)}
        ${field('Person', `<select name="user">${opts(r.choices.map(c => [c.id, c.name]), user, 'Everyone I can see')}</select>`)}
        <button class="ghost">Show</button>
      </form>
      <div class="kpis">
        ${kpi(t.finished, 'Items finished')}
        ${kpi(t.bugsFixed, 'Bugs fixed')}
        ${kpi(t.points, 'Points delivered')}
        ${kpi(t.hours, 'Hours logged')}
        ${kpi(`${t.attendancePct}%`, 'Average attendance')}
        ${kpi(t.overdue, 'Overdue items')}
        ${kpi(t.blockers, 'Blockers raised')}
      </div>
    </section>
    ${card('Hours logged per day', columnChart(r.days, 'hours', 'h'))}
    ${card('Items finished per day', columnChart(r.days, 'finished', ''))}
    <div class="grid2">
      ${card('Where the hours went, by kind of work', shareTable(r.byKind.map(k => ({ ...k, label: KIND[k.label] || k.label }))))}
      ${card('Where the hours went, by project', shareTable(r.byProject))}
    </div>
    ${card('Person by person', personTable(r.rows, r.from, r.to))}
    ${card('Worth a conversation', noted.length
      ? `<ul class="plain">${noted.map(p => `<li><b>${esc(p.name)}</b><ul>${p.observations.map(o => `<li>${esc(o)}</li>`).join('')}</ul></li>`).join('')}</ul>`
      : empty('Nothing stands out in this period.'))}`;

  const form = $('#insight-filter');
  form.onsubmit = e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(form));
    location.hash = `#/insights?${new URLSearchParams({ from: d.from, to: d.to, ...(d.user ? { user: d.user } : {}) })}`;
  };
}

function personTable(rows, from, to) {
  if (!rows.length) return empty('Nobody to show.');
  return `<div class="scroll"><table><thead><tr><th>Person</th><th>Attendance</th><th>Hours</th><th>Hours a day</th><th>Finished</th><th>Bugs fixed</th><th>Points</th><th>On time</th><th>Reworked</th><th>Open</th><th>Overdue</th><th>Blockers</th></tr></thead><tbody>
    ${rows.map(p => `<tr><td><a href="#/insights?${new URLSearchParams({ from, to, user: p.userId })}">${esc(p.name)}</a></td>
      <td>${p.attendancePct}%</td><td>${p.hours}</td><td>${p.hoursPerPresentDay}</td><td>${p.itemsFinished}</td><td>${p.bugsFixed}</td>
      <td>${p.pointsDelivered}</td><td>${p.onTimePct == null ? '—' : `${p.onTimePct}%`}</td><td>${p.reworked}</td><td>${p.openItems}</td><td>${p.overdueItems}</td><td>${p.blockers}</td></tr>`).join('')}
    </tbody></table></div>`;
}

function shareTable(rows) {
  if (!rows.length) return empty('No hours logged in this period.');
  const total = rows.reduce((sum, r) => sum + r.hours, 0);
  return `<div class="scroll"><table><thead><tr><th>Where</th><th>Hours</th><th>Share</th></tr></thead><tbody>
    ${rows.map(r => { const pct = Math.round(100 * r.hours / total); return `<tr><td>${esc(r.label)}</td><td>${r.hours}</td><td>${bar(pct)}${pct}%</td></tr>`; }).join('')}
    </tbody></table></div>`;
}

// One measure over time, drawn as thin columns. Colours come from classes, because the Content-Security-Policy blocks inline styles.
function columnChart(days, key, unit) {
  const peak = Math.max(...days.map(d => d[key]), 0);
  if (!peak) return empty('Nothing recorded in this period.');
  const width = 720, height = 160, left = 32, base = height - 20;
  const slot = (width - left) / days.length;
  const barWidth = Math.max(2, Math.min(16, slot - 2));
  const y = v => base - (base - 8) * v / peak;
  const bars = days.map((d, i) => {
    const x = left + i * slot;
    const top = y(d[key]);
    const tip = `${fmtDate(d.date)}: ${d[key]}${unit ? ` ${unit}` : ''}`;
    return `<g class="chart-slot"><title>${esc(tip)}</title>
      <rect class="chart-hit" x="${x}" y="0" width="${slot}" height="${base}"></rect>
      ${d[key] > 0 ? `<rect class="chart-bar" x="${x + (slot - barWidth) / 2}" y="${top}" width="${barWidth}" height="${base - top}" rx="2"></rect>` : ''}</g>`;
  }).join('');
  return `<svg class="chart" viewBox="0 0 ${width} ${height}" role="img" aria-label="Column chart, highest value ${peak}">
    <line class="chart-grid" x1="${left}" x2="${width}" y1="${y(peak)}" y2="${y(peak)}"></line>
    <line class="chart-grid" x1="${left}" x2="${width}" y1="${base}" y2="${base}"></line>
    <text class="chart-label" x="${left - 6}" y="${y(peak) + 4}" text-anchor="end">${peak}</text>
    <text class="chart-label" x="${left - 6}" y="${base + 4}" text-anchor="end">0</text>
    ${bars}
    <text class="chart-label" x="${left}" y="${height - 4}">${esc(fmtDate(days[0].date))}</text>
    <text class="chart-label" x="${width}" y="${height - 4}" text-anchor="end">${esc(fmtDate(days[days.length - 1].date))}</text>
  </svg>`;
}

// ---------- Team day: attendance, logs and presentations ----------
async function viewTeam(_, params) {
  const date = params.get('date') || today();
  const day = await api('GET', `/api/day?date=${date}`);
  const presented = new Set(day.presented.map(p => p.userId));
  const rows = day.attendance.map(a => `<tr>
    <td>${esc(a.name)}</td><td>${badge(a.status)}</td><td>${fmtTime(a.firstLogin)}</td>
    <td>${a.lastLogout ? fmtTime(a.lastLogout) : a.stillLoggedIn ? '<span class="muted">still in</span>' : '—'}</td>
    <td>${a.minutes} min</td>
    <td>${a.openSessionId && can('attendance.manage') ? `<button class="link" data-close="${a.openSessionId}">close session</button>` : ''}</td></tr>`).join('');

  const people = day.attendance.map(a => {
    const logs = day.logs.filter(l => l.userId === a.userId);
    const isPresented = presented.has(a.userId);
    const canMark = a.userId === me.id || can('attendance.manage');
    return collapsible(`${a.name}: ${logs.length} entries${isPresented ? ' · presented' : ''}`,
      `${canMark ? `<button class="${isPresented ? 'ok' : 'ghost'}" data-present="${a.userId}" data-on="${isPresented ? 1 : 0}">${isPresented ? '✓ Presented (locked)' : 'Mark presented'}</button>` : ''}
       ${logList(logs, false)}`, false);
  }).join('');

  app.innerHTML = pageHead('Team day', 'Who was in, what each person logged, and who has presented. Day logs are locked once presented.') + `
    <section class="card"><div class="row">${dayPicker(date, 'team')}</div>
      <p class="muted">Present = logged in that day. Late = first login after ${esc(meta.lateAfter)} (${esc(meta.timeZone)}).</p>
      <div class="scroll"><table><thead><tr><th>Name</th><th>Status</th><th>In</th><th>Out</th><th>Time</th><th></th></tr></thead><tbody>${rows}</tbody></table></div>
    </section>
    ${people}`;

  bindCommon();
  $$('[data-close]').forEach(b => {
    b.onclick = async () => { try { await api('POST', `/api/attendance/${b.dataset.close}/close`); await refresh(); } catch (err) { toast(err.message); } };
  });
  $$('[data-present]').forEach(b => {
    b.onclick = async () => {
      const on = b.dataset.on === '1';
      try {
        await api(on ? 'DELETE' : 'POST', `/api/day/${date}/presented?userId=${b.dataset.present}`);
        await refresh();
      } catch (err) { toast(err.message); }
    };
  });
}

// ---------- Client requirements, feature requests and the agile life cycle ----------
const LIFECYCLE_LABEL = {
  open: 'Requested', 'in-progress': 'In development', 'ready-for-test': 'Ready for test',
  'in-test': 'In test', fixed: 'Delivered', done: 'Accepted by client',
};
const lifecycleLabel = s => LIFECYCLE_LABEL[s] || s;

// Features with the bugs and enhancements attached to each one, in their own columns.
function requirementsBlock(id, projectItems, canEdit) {
  const features = projectItems.filter(i => i.type === 'feature');
  const rows = features.length
    ? `<div class="scroll"><table><thead><tr><th>Feature</th><th>Requested by</th><th>Stage</th><th>Attached bugs</th><th>Attached enhancements</th></tr></thead><tbody>
      ${features.map(f => {
        const attached = projectItems.filter(i => i.parentId === f.id);
        const bugs = attached.filter(i => i.type === 'bug');
        const enh = attached.filter(i => i.type === 'enhancement');
        const list = arr => arr.length ? arr.map(x => `<div><a href="#/item/${x.id}">${esc(x.title)}</a> ${tag(lifecycleLabel(x.status))}</div>`).join('') : '<span class="muted">None</span>';
        return `<tr><td><a href="#/item/${f.id}"><b>${esc(f.title)}</b></a></td>
          <td>${f.source === 'client' ? tag('Client request', 'ok') : '<span class="muted">Team</span>'}</td>
          <td>${tag(lifecycleLabel(f.status))}</td><td>${list(bugs)}</td><td>${list(enh)}</td></tr>`;
      }).join('')}</tbody></table></div>`
    : empty('No features yet. Add the features the client is asking for.');
  if (!canEdit) return rows;
  const parents = features.map(f => [f.id, f.title]);
  return rows + `<div class="grid2">
    <form class="stack" data-new-feature>
      <h3>Add a feature the client requested</h3>
      ${field('Feature', '<input name="title" required maxlength="200" data-voice>')}
      ${field('What the client asked for', '<textarea name="description" rows="3" maxlength="5000" data-voice></textarea>')}
      <label class="check"><input type="checkbox" name="requestedByClient" checked> Requested by the client</label>
      <div class="actions"><button>Add feature</button></div>
    </form>
    <form class="stack" data-attach-item>
      <h3>Attach a bug or an enhancement to a feature</h3>
      ${field('Type', `<select name="type">${opts([['bug', 'Bug'], ['enhancement', 'Enhancement']])}</select>`)}
      ${field('Attach to feature', `<select name="parentId" required>${opts(parents, '', parents.length ? 'Choose a feature' : 'Add a feature first')}</select>`)}
      ${field('Title', '<input name="title" required maxlength="200" data-voice>')}
      ${field('Severity (bugs only)', `<select name="severity">${opts(SEVERITY.map(s => [s, s]), 'medium')}</select>`)}
      <div class="actions"><button>Attach</button></div>
    </form></div>`;
}

// The stage board: tick one or many items, choose the stage, and answer its checklist once for the whole batch.
function lifecycleBoard(projectItems, lc) {
  const groups = lc.stages.filter(s => s.key !== 'open').map(s => `<div class="checklist-group" data-group="${s.key}" hidden>
      <h3>Checklist for ${esc(s.label)}</h3>
      ${s.checklist.map(q => `<label class="check"><input type="checkbox" data-answer="${q.key}"> ${esc(q.text)}</label>`).join('')}
    </div>`).join('');
  const rows = projectItems.length
    ? `<div class="scroll"><table><thead><tr><th></th><th>Item</th><th>Type</th><th>Current stage</th></tr></thead><tbody>
      ${projectItems.map(i => `<tr><td><input type="checkbox" name="moveItem" value="${i.id}"></td>
        <td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${esc(i.type)}</td><td>${tag(lifecycleLabel(i.status))}</td></tr>`).join('')}</tbody></table></div>`
    : empty('No features, bugs, enhancements or tasks on this project yet.');
  return `${rows}
    ${projectItems.length ? `<form class="stack" data-move>
      <div class="grid2">${field('Move the ticked items to', `<select name="to" required>${opts(lc.stages.filter(s => s.key !== 'open').map(s => [s.key, s.label]), '', 'Choose a stage')}</select>`,
        'You can move one item, or tick several. Each move goes one stage forward, or back to In development.')}</div>
      ${groups}
      <label class="check"><input type="checkbox" name="confirm"> ${esc(lc.procedureConfirmation)}</label>
      <div class="actions"><button>Move ticked items</button></div>
    </form>` : ''}`;
}

function bindLifecycle(id) {
  const move = $('[data-move]');
  if (move) {
    const to = $('select[name="to"]', move);
    const showGroup = () => $$('.checklist-group', move).forEach(g => { g.hidden = g.dataset.group !== to.value; });
    to.onchange = showGroup;
    showGroup();
    move.onsubmit = async e => {
      e.preventDefault();
      const ids = $$('input[name="moveItem"]:checked', move).map(i => i.value);
      const answers = {};
      $$('input[data-answer]', move).forEach(i => { answers[i.dataset.answer] = i.checked; });
      if (ids.length === 0) return toast('Tick at least one item to move.');
      try {
        const r = await api('POST', '/api/items/move', {
          itemIds: ids, to: to.value, answers, confirm: $('input[name="confirm"]', move).checked,
        });
        toast(`${r.moved} item(s) moved to ${r.to}`);
        await refresh();
      } catch (err) {
        toast(err.message);
        if (err.missing?.length) toast(`Still to answer: ${err.missing.join(' ')}`);
      }
    };
  }
  onSubmit('[data-new-feature]', async (d, f) => api('POST', '/api/items', {
    type: 'feature', title: d.title, description: d.description || '', projectId: id,
    requestedByClient: f.querySelector('[name="requestedByClient"]').checked, assigneeIds: [me.id],
  }), 'Feature added');
  onSubmit('[data-attach-item]', async d => api('POST', '/api/items', {
    type: d.type, title: d.title, projectId: id, parentId: d.parentId, severity: d.type === 'bug' ? d.severity : null,
    assigneeIds: [me.id],
  }), 'Attached to the feature');
}

// ---------- Delivery: product, features, workflow check, test cases, reminders and payments ----------
async function deliveryData(id) {
  const [tests, reminders, workflow, features, products, committee] = await Promise.all([
    api('GET', `/api/projects/${id}/tests`),
    api('GET', `/api/projects/${id}/reminders`),
    api('GET', `/api/projects/${id}/workflow`),
    api('GET', `/api/projects/${id}/feature-summary`),
    api('GET', '/api/products'),
    api('GET', `/api/projects/${id}/committee`),
  ]);
  const payments = can('costs.manage') ? await api('GET', `/api/projects/${id}/payments`) : null;
  return { tests, reminders, workflow, features, products: products.products, payments, committee };
}

function productBlock(id, productId, products, canManage) {
  const current = products.find(p => p.id === productId);
  return `<p>${current ? `Product: <b>${esc(current.name)}</b>` : '<span class="muted">No product chosen yet.</span>'}</p>
    ${canManage ? `<form class="row" data-product-pick>
      ${field('Product from the product list', `<select name="productId">${opts(products.map(p => [p.id, p.name]), productId || '', 'Choose a product')}</select>`)}
      <button>Save product</button></form>` : ''}`;
}

function featureBlock(f) {
  const t = f.totals;
  const rows = f.features.length
    ? `<div class="scroll"><table><thead><tr><th>Feature</th><th>Status</th><th>Bugs open</th><th>Enhancements</th><th>Progress</th></tr></thead><tbody>
      ${f.features.map(x => `<tr><td><a href="#/item/${x.id}">${esc(x.title)}</a></td><td>${tag(STATUS[x.status] || x.status)}</td>
        <td>${x.bugsOpen} of ${x.bugs}</td><td>${x.enhancements}</td><td>${bar(x.progress)} ${x.progress}%</td></tr>`).join('')}</tbody></table></div>`
    : empty('No features recorded yet.');
  return `<p class="muted">${t.features} features (${t.featuresDone} done) · ${t.enhancements} enhancements (${t.enhancementsDone} done) · ${t.bugsOpen} of ${t.bugs} bugs open</p>${rows}`;
}

function workflowBlock(w) {
  return `<p>${w.ready ? tag('Ready to move on', 'ok') : tag('Not ready yet', 'bad')}</p>
    <ul class="checklist">${w.checks.map(c => `<li class="${c.ok ? 'done' : 'todo'}"><span>${c.ok ? '✓' : '○'}</span> ${esc(c.label)}${c.detail && !c.ok ? ` <span class="muted">· ${esc(c.detail)}</span>` : ''}</li>`).join('')}</ul>`;
}

async function testBlock(d) {
  const s = d.tests.summary;
  const cards = [];
  for (const t of d.tests.tests) {
    const thread = (await api('GET', `/api/tests/${t.id}/comments`)).comments;
    cards.push(`<details class="section">
      <summary><span><b>${esc(t.title)}</b> ${tag(t.status === 'pass' ? 'Pass' : t.status === 'fail' ? 'Fail' : t.status === 'blocked' ? 'Blocked' : 'Not run', t.status === 'pass' ? 'ok' : t.status === 'not-run' ? '' : 'bad')}</span>
        <small class="muted">${t.item ? esc(t.item) + ' · ' : ''}${t.comments} comment${t.comments === 1 ? '' : 's'}${t.tester ? ` · last by ${esc(t.tester)}` : ''}</small></summary>
      <div class="section-body">
        ${t.steps ? `<p><b>Steps.</b> ${esc(t.steps)}</p>` : ''}
        ${t.expected ? `<p><b>Expected.</b> ${esc(t.expected)}</p>` : ''}
        <h3>Discussion</h3>
        ${thread.length ? `<ul class="thread">${thread.map(c => `<li><div class="meta"><b>${esc(c.by)}</b> <span class="muted">${fmtDT(c.createdAt)}</span></div><p>${esc(c.text)}</p>
          <button class="link" data-reply="${t.id}" data-parent="${c.id}">reply</button></li>`).join('')}</ul>` : empty('No comments yet.')}
        <form class="stack" data-comment="${t.id}">
          ${field('Add a comment or reply', '<textarea name="text" rows="2" maxlength="5000" data-voice required></textarea>')}
          <div class="actions"><button class="ghost">Post comment</button></div>
        </form>
        ${can('work.edit') ? `<h3>Record the tester's result</h3>
        <form class="stack" data-result="${t.id}">
          <div class="grid2">
            ${field('Result', `<select name="status">${opts([['pass', 'Pass'], ['fail', 'Fail'], ['blocked', 'Blocked']])}</select>`)}
            ${field('What happened (required for fail or blocked)', '<textarea name="note" rows="2" maxlength="5000" data-voice></textarea>')}
          </div>
          <div class="actions"><button>Save result</button></div>
        </form>` : ''}
      </div></details>`);
  }
  return `<p class="muted">${s.total} test cases · ${s.passed} passed · ${s.failed} failed · ${s.blocked} blocked · ${s.notRun} not run</p>
    ${cards.join('') || empty('No test cases yet. Add one for each feature, bug or enhancement.')}`;
}

function testFormHtml(items) {
  return `<form class="stack" data-new-test>
    <div class="grid2">
      ${field('Test case title', '<input name="title" required maxlength="200" placeholder="e.g. Invoice totals include GST">')}
      ${field('Checks which feature, bug or enhancement', `<select name="itemId">${opts(items.map(i => [i.id, `${i.type}: ${i.title}`]), '', 'Not linked to an item')}</select>`)}
    </div>
    ${field('Steps', '<textarea name="steps" rows="3" maxlength="5000" data-voice></textarea>')}
    ${field('Expected result', '<textarea name="expected" rows="2" maxlength="5000" data-voice></textarea>')}
    <div class="actions"><button>Add test case</button></div></form>`;
}

function reminderBlock(r, canManage) {
  const list = r.reminders.length
    ? `<ul class="plain">${r.reminders.map(x => `<li class="${x.done ? 'done-item' : ''}">
        ${canManage ? `<button class="link" data-toggle-reminder="${x.id}" data-done="${x.done ? 0 : 1}">${x.done ? 'reopen' : 'done'}</button> ` : ''}
        ${tag(x.kind)} <b>${esc(x.title)}</b> <span class="${x.overdue ? 'late' : 'muted'}">${fmtDT(x.dueAt)}${x.overdue ? ' · overdue' : ''}</span>
        ${x.owner ? `<span class="muted">· ${esc(x.owner)}</span>` : ''}${x.client ? `<span class="muted">· ${esc(x.client)}</span>` : ''}
        ${canManage ? ` <button class="link" data-del-reminder="${x.id}">remove</button>` : ''}</li>`).join('')}</ul>`
    : empty('No reminders yet.');
  if (!canManage) return list;
  return list + `<form class="stack" data-new-reminder>
    <div class="grid3">
      ${field('What', '<input name="title" required maxlength="200" placeholder="e.g. Client review meeting">')}
      ${field('Kind', `<select name="kind">${opts([['deadline', 'Deadline'], ['milestone', 'Milestone'], ['follow-up', 'Follow-up'], ['client-meeting', 'Client meeting'], ['other', 'Other']], 'deadline')}</select>`)}
      ${field('When', '<input type="datetime-local" name="dueAt" required>')}
    </div>
    <div class="actions"><button>Add reminder</button></div></form>`;
}

function paymentBlock(p, canManage) {
  const totals = p.totals.length ? p.totals.map(t => `<span class="tag">${esc(t.currency)} scheduled ${money(t.scheduled)} · paid ${money(t.paid)}${t.overdue ? ` · <span class="late">overdue ${money(t.overdue)}</span>` : ''}</span>`).join(' ') : '<span class="muted">No payments scheduled.</span>';
  const rows = p.payments.length
    ? `<div class="scroll"><table><thead><tr><th>Due</th><th>Payment</th><th>Client</th><th class="num">Amount</th><th>Status</th><th></th></tr></thead><tbody>
      ${p.payments.map(x => `<tr><td>${fmtDate(x.dueDate)}</td><td>${esc(x.title)}</td><td>${esc(x.client || '—')}</td>
        <td class="num">${esc(x.currency)} ${money(x.amount)}</td>
        <td>${x.status === 'paid' ? tag(`Paid ${fmtDate(x.paidOn)}`, 'ok') : x.status === 'overdue' ? tag('Overdue', 'bad') : tag('Due')}</td>
        <td class="nowrap">${x.status !== 'paid' && canManage ? `<button class="link" data-paid="${x.id}">mark paid</button> · ` : ''}${canManage ? `<button class="link" data-del-payment="${x.id}">remove</button>` : ''}</td></tr>`).join('')}</tbody></table></div>`
    : empty('No payments scheduled for this project.');
  return `<p>${totals}</p>${rows}
    ${canManage ? `<h3>Schedule a payment</h3>
    <form class="stack" data-new-payment>
      <div class="grid3">
        ${field('Payment', '<input name="title" required maxlength="200" placeholder="e.g. Advance">')}
        ${field('Amount', '<input name="amount" type="number" min="0.01" step="0.01" required>')}
        ${field('Currency', '<input name="currency" maxlength="3" value="INR">')}
      </div>
      <div class="grid2">
        ${field('Due date', '<input type="date" name="dueDate" required>')}
        ${field('Notes', '<input name="notes" maxlength="5000">')}
      </div>
      <div class="actions"><button>Schedule payment</button></div></form>` : ''}`;
}

// The client-side committee of this project: the people from the client who are responsible for it.
function committeeBlock(c, canManage) {
  const roleOpts = c.roles.map(r => [r.key, r.label]);
  const rows = c.members.length
    ? `<div class="scroll"><table><thead><tr><th>Role on this project</th><th>Name</th><th>Phone</th><th>Email</th><th></th></tr></thead><tbody>
      ${c.members.map(m => `<tr><td>${canManage ? `<select data-committee-role="${m.id}">${opts(roleOpts, m.role)}</select>` : tag(m.roleLabel)}</td>
        <td>${esc(m.name)}</td><td>${esc(m.phone || '—')}</td><td>${esc(m.email || '—')}</td>
        <td>${canManage ? `<button class="link" data-del-committee="${m.id}">remove</button>` : ''}</td></tr>`).join('')}</tbody></table></div>`
    : empty("No committee yet. Copy in the client's contacts, then set each person's role for this project.");
  if (!canManage) return rows;
  return `<div class="actions"><button class="ghost" data-import-committee>Copy in the client's contacts</button></div>${rows}
    <h3>Add a committee member</h3>
    <form class="stack" data-add-committee>
      <div class="grid3">
        ${field('Role on this project', `<select name="role">${opts(roleOpts, 'other')}</select>`)}
        ${field('Name', '<input name="name" required maxlength="160">')}
        ${field('Phone', '<input name="phone" maxlength="40">')}
      </div>
      <div class="grid2">${field('Email', '<input name="email" type="email" maxlength="200">')}<div></div></div>
      <div class="actions"><button>Add to committee</button></div>
    </form>`;
}

function bindDelivery(id, d) {
  const importBtn = $('[data-import-committee]');
  if (importBtn) importBtn.onclick = async () => {
    try { const r = await api('POST', `/api/projects/${id}/committee/import`); toast(`${r.added} copied from the client`); await refresh(); }
    catch (err) { toast(err.message); }
  };
  $$('[data-committee-role]').forEach(s => s.onchange = async () => {
    try { await api('PATCH', `/api/committee/${s.dataset.committeeRole}`, { role: s.value }); toast('Role updated'); }
    catch (err) { toast(err.message); }
  });
  $$('[data-del-committee]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this person from the committee?')) return;
    try { await api('DELETE', `/api/committee/${b.dataset.delCommittee}`); await refresh(); } catch (err) { toast(err.message); }
  });
  onSubmit('[data-add-committee]', async f => api('POST', `/api/projects/${id}/committee`, {
    role: f.role, name: f.name, phone: f.phone || '', email: f.email || '',
  }), 'Added to the committee');
  onSubmit('[data-product-pick]', async f => api('PATCH', `/api/projects/${id}`, f.productId ? { productId: f.productId } : { clearProduct: true }), 'Product saved');
  onSubmit('[data-new-test]', async f => api('POST', `/api/projects/${id}/tests`, { ...f, itemId: f.itemId || null }), 'Test case added');
  $$('[data-result]').forEach(form => form.onsubmit = async e => {
    e.preventDefault();
    try { await api('POST', `/api/tests/${form.dataset.result}/result`, Object.fromEntries(new FormData(form))); toast('Result saved'); await refresh(); }
    catch (err) { toast(err.message); }
  });
  $$('[data-comment]').forEach(form => form.onsubmit = async e => {
    e.preventDefault();
    const text = new FormData(form).get('text');
    const parentId = form.dataset.parent || null;
    try { await api('POST', `/api/tests/${form.dataset.comment}/comments`, { text, parentId }); toast('Comment posted'); await refresh(); }
    catch (err) { toast(err.message); }
  });
  $$('[data-reply]').forEach(b => b.onclick = () => {
    const form = document.querySelector(`[data-comment="${b.dataset.reply}"]`);
    if (!form) return;
    form.dataset.parent = b.dataset.parent;
    form.querySelector('textarea').focus();
    toast('Replying. Your comment will be posted under that one.');
  });
  onSubmit('[data-new-reminder]', async f => api('POST', `/api/projects/${id}/reminders`, {
    title: f.title, kind: f.kind, dueAt: f.dueAt,
  }), 'Reminder added');
  $$('[data-toggle-reminder]').forEach(b => b.onclick = async () => {
    try { await api('PATCH', `/api/reminders/${b.dataset.toggleReminder}`, { done: b.dataset.done === '1' }); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-del-reminder]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this reminder?')) return;
    try { await api('DELETE', `/api/reminders/${b.dataset.delReminder}`); await refresh(); } catch (err) { toast(err.message); }
  });
  onSubmit('[data-new-payment]', async f => api('POST', `/api/projects/${id}/payments`, {
    title: f.title, amount: Number(f.amount), currency: f.currency || 'INR', dueDate: f.dueDate, notes: f.notes || '',
  }), 'Payment scheduled');
  $$('[data-paid]').forEach(b => b.onclick = async () => {
    try { await api('POST', `/api/payments/${b.dataset.paid}/paid`, {}); toast('Marked paid'); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-del-payment]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this payment from the schedule?')) return;
    try { await api('DELETE', `/api/payments/${b.dataset.delPayment}`); await refresh(); } catch (err) { toast(err.message); }
  });
}

// ---------- Dialogs ----------
// A dialog for adding or editing. It closes on Cancel or Escape, and refreshes the page after a successful save.
function openModal(title, body, submitLabel, onSubmit) {
  const d = document.createElement('dialog');
  d.className = 'modal';
  d.innerHTML = `<form method="dialog" class="modal-body">
    <div class="modal-head"><h2>${esc(title)}</h2></div>
    <div class="modal-fields stack">${body}</div>
    <div class="actions modal-actions">
      <button type="button" class="ghost" data-cancel>Cancel</button>
      <button>${esc(submitLabel)}</button>
    </div></form>`;
  document.body.appendChild(d);
  bindVoice(d);
  $('[data-cancel]', d).onclick = () => d.close();
  d.addEventListener('close', () => d.remove());
  $('form', d).onsubmit = async e => {
    e.preventDefault();
    try {
      await onSubmit(Object.fromEntries(new FormData(e.target)), e.target);
      d.close();
      toast('Saved');
      await refresh();
    } catch (err) { toast(err.message); }
  };
  d.showModal();
  return d;
}

const dateField = (name, value = '', label = '') => field(label, `<input type="date" name="${name}" value="${esc(value || '')}">`);

// ---------- Clients: the organisation record ----------
async function viewClientList() {
  const list = (await api('GET', '/api/clients')).clients;
  app.innerHTML = pageHead('Clients', 'Each client organisation, with its main contact, its contact and escalation list, and the projects it is linked to.') + `
    ${can('projects.manage') ? `<div class="actions page-actions"><button data-add-client>Add a client</button></div>` : ''}
    <div class="cards">${list.map(c => `<a class="project-card" href="#/client/${c.id}">
      <b>${esc(c.name)}</b>
      <span class="muted">Main contact: ${esc(c.mainContact || '—')}</span>
      <span>${c.projects} linked project${c.projects === 1 ? '' : 's'}</span>
    </a>`).join('') || empty('No clients yet. Add the first one.')}</div>`;
  const add = $('[data-add-client]');
  if (add) add.onclick = () => clientModal(null);
}

function clientModal(existing) {
  const c = existing || {};
  const body = `
    ${field('Client name', `<input name="name" required maxlength="160" value="${esc(c.name || '')}">`)}
    <div class="grid2">
      ${field('Main contact (leader)', `<input name="mainContact" maxlength="160" value="${esc(c.mainContact || '')}">`)}
      ${field('Phone', `<input name="phone" maxlength="40" value="${esc(c.phone || '')}" placeholder="+91 ...">`)}
      ${field('Email', `<input name="email" type="email" maxlength="200" value="${esc(c.email || '')}">`)}
      ${field('Website', `<input name="website" maxlength="200" value="${esc(c.website || '')}" placeholder="https://">`)}
    </div>
    ${field('What the client does', `<textarea name="about" rows="4" maxlength="5000" data-voice placeholder="Their business, and the basics the team should know">${esc(c.about || '')}</textarea>`)}
    ${field('Portal login (optional)', `<select name="portalUserId">${opts(customers().map(p => [p.id, p.name]), c.portalUserId || '', 'No portal access')}</select>`,
      'Give this to a customer login to let them see only this client\'s projects and issues.')}`;
  const save = async d => {
    const payload = {
      name: d.name, mainContact: d.mainContact, phone: d.phone, email: d.email, website: d.website, about: d.about,
      portalUserId: d.portalUserId || null,
      clearPortalAccess: !!existing?.portalUserId && !d.portalUserId,
    };
    if (existing) return api('PATCH', `/api/clients/${existing.id}`, payload);
    return api('POST', '/api/clients', payload);
  };
  if (existing) return openModal('Edit client', body, 'Save client', save);
  return openModal('Add a client', body, 'Add client', async d => {
    const created = await save(d);
    location.hash = `#/client/${created.id}`;
  });
}

async function viewClient(id) {
  const d = await api('GET', `/api/clients/${id}`);
  const c = d.client;
  const canManage = can('projects.manage');
  const contactRows = d.contacts.length
    ? `<div class="scroll"><table><thead><tr><th>Escalation</th><th>Name</th><th>Role</th><th>Phone</th><th>Email</th><th></th></tr></thead><tbody>
      ${d.contacts.map(k => `<tr>
        <td>${k.escalationLevel ? tag(`Level ${k.escalationLevel}`, k.escalationLevel >= 3 ? 'bad' : k.escalationLevel === 2 ? 'sev-medium' : 'ok') : '<span class="muted">Not escalated</span>'}</td>
        <td>${esc(k.name)}</td><td>${esc(k.role || '—')}</td><td>${esc(k.phone || '—')}</td><td>${esc(k.email || '—')}</td>
        <td>${canManage ? `<button class="link" data-del-contact="${k.id}">remove</button>` : ''}</td></tr>`).join('')}
      </tbody></table></div>
      <p class="muted">Level 1 is called first. Escalate to level 2, then level 3, only when the level below cannot resolve it.</p>`
    : empty('No contacts yet. Add the people the team should call, and their escalation level.');

  const projectCards = d.projects.length
    ? d.projects.map(p => `<details class="section" open>
        <summary><span>${esc(p.name)}</span>
          <small class="muted">${p.startDate ? fmtDate(p.startDate) : '—'} to ${p.endDate ? fmtDate(p.endDate) : '—'}${p.deadline ? ` · deadline ${fmtDate(p.deadline)}` : ''}</small></summary>
        <div class="section-body">
          <p>${esc(p.shortDescription || 'No short description yet.')}</p>
          ${canManage ? `<div class="actions">
            <button class="ghost" data-edit-link="${p.projectId}">Edit period and description</button>
            <button class="ghost" data-add-resp="${p.projectId}">Add responsibility</button>
            <button class="link" data-unlink="${p.projectId}">unlink project</button></div>` : ''}
          <h3>Responsibility matrix</h3>
          ${p.responsibilities.length
            ? `<div class="scroll"><table><thead><tr><th>Responsible for</th><th>Team owner</th><th>Client owner</th><th>Notes</th><th></th></tr></thead><tbody>
              ${p.responsibilities.map(r => `<tr><td>${esc(r.area)}</td><td>${esc(r.teamOwner || '—')}</td><td>${esc(r.clientOwner || '—')}</td><td>${esc(r.notes || '—')}</td>
                <td>${canManage ? `<button class="link" data-del-resp="${r.id}">remove</button>` : ''}</td></tr>`).join('')}
              </tbody></table></div>`
            : empty('No responsibilities recorded for this project yet.')}
        </div></details>`).join('')
    : empty('This client is not linked to any project yet.');

  app.innerHTML = `<p><a href="#/clients">← All clients</a></p>
    <header class="page-head"><div class="row between"><h1>${esc(c.name)}</h1>
      ${canManage ? '<div class="actions"><button class="ghost" data-edit-client>Edit client</button></div>' : ''}</div>
      <p class="muted">Main contact: ${esc(c.mainContact || '—')}</p></header>
    ${collapsible('Client details', `<div class="grid2 details-list">
      ${[['Phone', c.phone], ['Email', c.email], ['Website', c.website]].map(([k, v]) => `<div><span class="lbl">${k}</span><div>${v ? esc(v) : '<span class="muted">—</span>'}</div></div>`).join('')}
      <div class="span-2"><span class="lbl">What they do</span><div class="prose">${esc(c.about) || '<span class="muted">Not described yet.</span>'}</div></div>
    </div>`, true)}
    ${collapsible('Contacts and escalation matrix', `${contactRows}${canManage ? `<div class="actions"><button data-add-contact>Add a contact</button></div>` : ''}`, true)}
    ${collapsible(`Linked projects (${d.projects.length})`, `${canManage ? `<div class="actions"><button data-link-project>Link a project</button></div>` : ''}${projectCards}`, true)}`;

  bindCommon();
  const edit = $('[data-edit-client]');
  if (edit) edit.onclick = () => clientModal(c);
  const addContact = $('[data-add-contact]');
  if (addContact) addContact.onclick = () => contactModal(id);
  const link = $('[data-link-project]');
  if (link) link.onclick = () => linkModal(id, null);
  $$('[data-del-contact]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this contact?')) return;
    try { await api('DELETE', `/api/clients/${id}/contacts/${b.dataset.delContact}`); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-edit-link]').forEach(b => b.onclick = () => {
    const p = d.projects.find(x => x.projectId === b.dataset.editLink);
    linkModal(id, p);
  });
  $$('[data-unlink]').forEach(b => b.onclick = async () => {
    if (!confirm('Unlink this project from the client? Its responsibilities stay on the project.')) return;
    try { await api('DELETE', `/api/clients/${id}/projects/${b.dataset.unlink}`); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-add-resp]').forEach(b => b.onclick = () => responsibilityModal(b.dataset.addResp));
  $$('[data-del-resp]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this responsibility?')) return;
    try { await api('DELETE', `/api/responsibilities/${b.dataset.delResp}`); await refresh(); } catch (err) { toast(err.message); }
  });
}

function contactModal(clientId) {
  return openModal('Add a contact', `
    <div class="grid2">
      ${field('Name', '<input name="name" required maxlength="160">')}
      ${field('Role or title', '<input name="role" maxlength="120" placeholder="e.g. Head of IT">')}
      ${field('Phone', '<input name="phone" maxlength="40">')}
      ${field('Email', '<input name="email" type="email" maxlength="200">')}
    </div>
    ${field('Escalation level', `<select name="escalationLevel">${opts([['', 'Not part of the escalation list'], ['1', 'Level 1: first call'], ['2', 'Level 2: escalate to'], ['3', 'Level 3: final escalation']])}</select>`)}`,
    'Add contact',
    async d => api('POST', `/api/clients/${clientId}/contacts`, { ...d, escalationLevel: d.escalationLevel ? Number(d.escalationLevel) : null }));
}

// Links a project to the client, or updates the period and short description of an existing link.
function linkModal(clientId, existing) {
  const projectChoices = projects.map(p => [p.id, p.name]);
  return openModal(existing ? 'Edit the project link' : 'Link a project', `
    ${existing ? '' : field('Project', `<select name="projectId" required>${opts(projectChoices, '', 'Choose a project')}</select>`)}
    <div class="grid2">
      ${dateField('startDate', existing?.startDate, 'Start of this work for the client')}
      ${dateField('endDate', existing?.endDate, 'End of this work for the client')}
    </div>
    ${field('Short description', `<textarea name="shortDescription" rows="5" maxlength="1000" data-voice placeholder="A few lines on what this project is for the client">${esc(existing?.shortDescription || '')}</textarea>`)}`,
    'Save link',
    async d => api('POST', `/api/clients/${clientId}/projects`, {
      projectId: existing ? existing.projectId : d.projectId,
      startDate: d.startDate || null, endDate: d.endDate || null, shortDescription: d.shortDescription || '',
    }));
}

// A responsibility on a project: what is covered, the team owner, and the client-side owner.
function responsibilityModal(projectId) {
  return openModal('Add a responsibility', `
    ${field('What is this responsibility for?', '<input name="area" required maxlength="200" data-voice placeholder="e.g. Payments integration">')}
    <div class="grid2">
      ${field('Team owner', `<select name="teamOwnerId">${opts(teamPeople().map(p => [p.id, p.name]), '', 'Nobody yet')}</select>`)}
      ${field('Client owner (their person)', '<input name="clientOwner" maxlength="160" placeholder="Name on the client side">')}
    </div>
    ${field('Notes', '<textarea name="notes" rows="3" maxlength="5000" data-voice></textarea>')}`,
    'Add responsibility',
    async d => api('POST', `/api/projects/${projectId}/responsibilities`, {
      area: d.area, teamOwnerId: d.teamOwnerId || null, clientOwner: d.clientOwner || '', notes: d.notes || '',
    }));
}

// ---------- Project document: requirements, approach and the milestones that track the timeline ----------
function documentBlock(doc, projectId) {
  const today = meta.today;
  const rows = doc.milestones.length
    ? `<div class="scroll"><table><thead><tr><th>Milestone</th><th>Due</th><th>Owner</th><th>Status</th><th></th></tr></thead><tbody>
      ${doc.milestones.map(m => `<tr>
        <td>${esc(m.title)}</td>
        <td class="${m.overdue ? 'late' : ''}">${fmtDate(m.dueDate)}${m.overdue ? ' · overdue' : ''}</td>
        <td>${m.owner ? `<span class="person">${esc(m.owner)}</span>` : '<span class="muted">Nobody yet</span>'}</td>
        <td>${m.status === 'done' ? tag(`Done ${fmtDate(m.completedAt)}`, 'ok') : tag('Open')}</td>
        <td class="nowrap">
          <button class="link" data-toggle-milestone="${m.id}" data-to="${m.status === 'done' ? 'open' : 'done'}">${m.status === 'done' ? 'reopen' : 'mark done'}</button>
          · <button class="link" data-del-milestone="${m.id}">remove</button></td>
      </tr>`).join('')}</tbody></table></div>`
    : empty('No milestones yet. Add the dates the project must hit.');
  return `<form class="stack" data-document>
      ${field('Requirements: what must be built', `<textarea name="requirements" rows="6" maxlength="5000" data-voice placeholder="The features, rules and outcomes the client needs">${esc(doc.requirements)}</textarea>`)}
      ${field('How it will be done', `<textarea name="approach" rows="5" maxlength="5000" data-voice placeholder="The method, the stages, and who does what">${esc(doc.approach)}</textarea>`)}
      ${field('Business case: why this project is done and what the client needs', `<textarea name="businessCase" rows="5" maxlength="5000" data-voice placeholder="The problem, the value to the business and the outcome the client expects">${esc(doc.businessCase || '')}</textarea>`)}
      ${field('Tech stack: what must be built with', `<textarea name="techStack" rows="3" maxlength="5000" data-voice placeholder="Languages, frameworks, databases, hosting. Name who set the stack.">${esc(doc.techStack || '')}</textarea>`)}
      ${field('Architecture: for .NET Core code and databases', `<textarea name="architecture" rows="4" maxlength="5000" data-voice placeholder="Solution layout, database design, integrations and hosting">${esc(doc.architecture || '')}</textarea>`)}
      ${field('Workflow and data-flow diagram (DFD): the steps the work goes through', `<textarea name="workflow" rows="6" maxlength="5000" data-voice placeholder="Where data enters, how it moves, where it is stored, and who signs at each step">${esc(doc.workflow || '')}</textarea>`)}
      <div class="actions"><button>Save document</button></div>
    </form>
    <h3>Timeline milestones (${doc.milestones.length})</h3>
    ${rows}
    ${can('projects.manage') ? `<div class="actions"><button data-add-milestone>Add a milestone</button></div>` : ''}
    <p class="muted">Milestones show their due date, who owns them, and whether they are done. Overdue ones are flagged.</p>`;
}

function milestoneModal(projectId) {
  return openModal('Add a milestone', `
    ${field('Milestone', '<input name="title" required maxlength="200" data-voice placeholder="e.g. UAT signed off">')}
    <div class="grid2">
      ${dateField('dueDate', '', 'Due date')}
      ${field('Owner', `<select name="ownerId">${opts(teamPeople().map(p => [p.id, p.name]), '', 'Nobody yet')}</select>`)}
    </div>`,
    'Add milestone',
    async d => api('POST', `/api/projects/${projectId}/milestones`, { title: d.title, dueDate: d.dueDate, ownerId: d.ownerId || null }));
}

function bindDocument(projectId) {
  onSubmit('[data-document]', async d => api('PUT', `/api/projects/${projectId}/document`, {
    requirements: d.requirements, approach: d.approach, workflow: d.workflow || '',
    businessCase: d.businessCase || '', techStack: d.techStack || '', architecture: d.architecture || '',
  }), 'Document saved');
  const add = $('[data-add-milestone]');
  if (add) add.onclick = () => milestoneModal(projectId);
  $$('[data-toggle-milestone]').forEach(b => b.onclick = async () => {
    try { await api('PATCH', `/api/milestones/${b.dataset.toggleMilestone}`, { status: b.dataset.to }); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-del-milestone]').forEach(b => b.onclick = async () => {
    if (!confirm('Remove this milestone?')) return;
    try { await api('DELETE', `/api/milestones/${b.dataset.delMilestone}`); await refresh(); } catch (err) { toast(err.message); }
  });
}

// ---------- Clients: responsibility, contact and escalation metrics ----------
async function viewCustomers() {
  const map = (await api('GET', '/api/customers')).customers;
  const contacts = (await api('GET', '/api/contacts')).contacts;
  const escalations = (await api('GET', '/api/escalations')).escalations;
  const metricsReport = can('customers.metrics') ? await api('GET', '/api/reports/customers') : null;
  const metrics = metricsReport?.rows ?? null;
  const cadence = metricsReport?.cadenceDays ?? 7;

  const mapRows = map.flatMap(c => c.projects.map(p => {
    const m = metrics?.find(r => r.customerId === c.customerId && r.projectId === p.projectId);
    return `<tr>
      <td>${esc(c.name)}</td><td>${esc(p.project)}</td><td>${esc(p.responsibility || '—')}</td><td>${esc(p.contactOwner || '—')}</td>
      ${metrics ? `<td>${m ? `${m.contactsLast30Days} · ${m.lastContact ? `last ${fmtDate(m.lastContact)}` : 'never'}${m.contactOverdue ? ' <span class="late">overdue</span>' : ''}` : '—'}</td>
      <td>${m ? `${m.issuesRaised} raised · ${m.issuesOpen} open` : '—'}</td>
      <td>${m?.averageHoursToFirstResponse != null ? fmtMinutes(m.averageHoursToFirstResponse * 60) : '—'}</td>
      <td>${m ? `${m.escalationsOpen} open / ${m.escalationsTotal}` : '—'}</td>
      <td>${m?.averageHoursToResolveEscalation != null ? fmtMinutes(m.averageHoursToResolveEscalation * 60) : '—'}</td>` : ''}
    </tr>`;
  })).join('');

  const projectOpts = opts(projects.map(p => [p.id, p.name]), '', 'Choose...');
  const customerOpts = opts(customers().map(c => [c.id, c.name]), '', 'Choose...');

  app.innerHTML = pageHead('Clients', 'Who is responsible for what on the client side, how often we are in touch, and how escalations are going.') + `
    ${card('Responsibility map', `<div class="scroll"><table><thead><tr><th>Client</th><th>Project</th><th>Responsible for</th><th>Keeps in touch</th>
      ${metrics ? '<th>Contacts (30 days)</th><th>Issues</th><th>First response</th><th>Escalations</th><th>Time to resolve</th>' : ''}</tr></thead>
      <tbody>${mapRows || '<tr><td colspan="9" class="muted">No clients are linked to projects yet.</td></tr>'}</tbody></table></div>
      ${metrics ? `<p class="muted">A client with no contact for more than ${cadence} days is marked overdue.</p>` : ''}`)}
    ${can('projects.manage') ? collapsible('Add a client', `<form class="stack" data-new-customer>
      <div class="grid2">
        ${field('Client name', '<input name="name" required maxlength="120">')}
        ${field('Username for the portal', '<input name="username" required pattern="[a-zA-Z0-9._-]{3,64}" placeholder="letters, digits, dot, dash">')}
      </div>
      <div class="grid2">
        ${field('Project', `<select name="projectId" required>${projectOpts}</select>`)}
        ${field('Keeps in touch (team member)', `<select name="contactOwnerId">${opts(teamPeople().map(p => [p.id, p.name]), '', 'Nobody yet')}</select>`)}
      </div>
      ${field('What they are responsible for', '<textarea name="responsibility" rows="3" maxlength="500" data-voice placeholder="e.g. signs off user acceptance testing; raises day-to-day issues"></textarea>')}
      ${field('Temporary password (12+ characters)', pwField('password'), 'Press Generate, then give the client their username and password.')}
      <div class="actions"><button>Add client</button></div>
    </form>`, true) : ''}
    ${can('work.edit') ? collapsible('Log a contact with a client', `<form class="stack" data-contact>
      <div class="grid3">
        ${field('Project', `<select name="projectId" required>${projectOpts}</select>`)}
        ${field('Client', `<select name="customerId" required>${customerOpts}</select>`)}
        ${field('How', `<select name="channel">${opts(Object.entries(CHANNELS))}</select>`)}
      </div>
      ${field('What was said or agreed', '<textarea name="summary" rows="2" maxlength="5000" data-voice required></textarea>')}
      <div class="actions"><button>Save contact</button></div>
    </form>`, true) : ''}
    ${card(`Contact history (${contacts.length})`, contacts.length ? `<ul class="logs">${contacts.map(c => `<li><div class="meta">${tag(CHANNELS[c.channel] || c.channel)} ${esc(c.customer)} with ${esc(c.staff)}</div><p>${esc(c.summary)}</p><small class="muted">${fmtDT(c.at)}</small></li>`).join('')}</ul>` : empty('No contacts logged yet.'))}
    ${can('work.edit') ? collapsible('Raise an escalation', `<form class="stack" data-escalate>
      <div class="grid3">
        ${field('Project', `<select name="projectId" required>${projectOpts}</select>`)}
        ${field('Client', `<select name="customerId">${opts(customers().map(c => [c.id, c.name]), '', 'Not a specific client')}</select>`)}
        ${field('Level', `<select name="level">${opts([['1', 'Level 1: team lead'], ['2', 'Level 2: manager'], ['3', 'Level 3: executive']], '1')}</select>`)}
      </div>
      ${field('Why it is being escalated', '<textarea name="reason" rows="2" maxlength="5000" data-voice required></textarea>')}
      <div class="actions"><button>Escalate</button></div>
    </form>`, true) : ''}
    ${card(`Escalations (${escalations.length})`, escalations.length ? `<div class="scroll"><table><thead><tr><th>Raised</th><th>Level</th><th>Project</th><th>Reason</th><th>Status</th><th></th></tr></thead><tbody>
      ${escalations.map(e => `<tr><td>${fmtDT(e.raisedAt)}</td><td>${tag(`Level ${e.level}`, e.level >= 2 ? 'bad' : '')}</td><td>${esc(projectName(e.projectId))}</td><td>${esc(e.reason)}</td>
        <td>${e.open ? tag('open', 'bad') : `${tag('resolved', 'ok')} ${fmtDT(e.resolvedAt)}`}</td>
        <td>${e.open && can('work.edit') ? `<details><summary>resolve</summary><form class="stack" data-resolve="${e.id}"><textarea name="resolution" rows="2" maxlength="5000" data-voice required></textarea><button>Mark resolved</button></form></details>` : esc(e.resolution || '')}</td></tr>`).join('')}
      </tbody></table></div>` : empty('No escalations.'))}`;

  bindCommon();
  onSubmit('[data-new-customer]', async d => {
    await api('POST', '/api/customers', {
      name: d.name, username: d.username, password: d.password, projectId: d.projectId,
      responsibility: d.responsibility || '', contactOwnerId: d.contactOwnerId || null,
    });
  }, 'Client added and linked to the project');
  onSubmit('[data-contact]', async d => {
    await api('POST', '/api/contacts', { projectId: d.projectId, customerId: d.customerId, channel: d.channel, summary: d.summary });
  }, 'Contact saved');
  onSubmit('[data-escalate]', async d => {
    await api('POST', '/api/escalations', { projectId: d.projectId, customerId: d.customerId || null, level: Number(d.level), reason: d.reason });
  }, 'Escalation raised');
  $$('[data-resolve]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('POST', `/api/escalations/${f.dataset.resolve}/resolve`, Object.fromEntries(new FormData(f))); toast('Resolved'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
}

// ---------- Reports (each tab needs its own permission) ----------
async function viewReports(_, params) {
  const end = params.get('to') || today();
  const start = params.get('from') || dayAfter(end, -6);
  const range = `from=${start}&to=${end}`;
  const tabs = [
    ['management', 'Management summary', can('reports.management')],
    ['stages', 'Stages', can('reports.management')],
    ['customers', 'Clients', can('customers.metrics')],
    ['staff', 'Staff performance', can('reports.team')],
    ['bugs', 'Bugs', can('reports.team')],
    ['features', 'Feature progress', can('reports.team')],
    ['velocity', 'Velocity', can('reports.team')],
    ['lead', 'Lead briefing', can('reports.team')],
    ['ops', 'Operations and controls', can('reports.management')],
    ['exports', 'Exports', can('reports.export')],
  ].filter(t => t[2]);
  const tab = params.get('tab') || tabs[0]?.[0] || 'exports';
  if (!tabs.length) { app.innerHTML = empty('Your role has no report access.'); return; }

  let body = '';
  if (tab === 'management') {
    const m = await api('GET', `/api/reports/management?${range}`);
    body = `<div class="kpis">${[
      ['People', m.people], ['Average attendance', `${m.averageAttendancePct}%`], ['Presented on time', `${m.averagePresentationPct}%`],
      ['Hours logged', m.totalHours], ['Bugs raised', m.bugsRaised], ['Bugs fixed', m.bugsResolved], ['Bugs open', m.bugsOpen],
      ['Mean time to fix (hours)', m.meanHoursToFix ?? '—'], ['Open critical or high', m.openCritical],
      ['Features', m.features], ['Fully fixed features', m.featuresFullyFixed], ['Blockers raised', m.blockersRaised],
      ['Escalations open', m.escalationsOpen], ['Projects past deadline', m.projectsPastDeadline],
    ].map(([k, v]) => `<div class="kpi"><b>${esc(v)}</b><span>${esc(k)}</span></div>`).join('')}</div>`;
  } else if (tab === 'staff') {
    const r = await api('GET', `/api/reports/staff?${range}`);
    body = `<div class="scroll"><table><thead><tr><th>Name</th><th>Attendance</th><th>Days in</th><th>Late</th><th>Hours</th><th>Entries</th><th>Bug fixes</th><th>Tasks done</th><th>Presented</th><th>Blockers</th></tr></thead><tbody>
      ${r.rows.map(s => `<tr><td>${esc(s.name)}</td><td>${bar(s.attendancePct)} ${s.attendancePct}%</td><td>${s.presentDays} of ${s.workingDays}</td><td>${s.lateDays}</td>
        <td>${s.hours}</td><td>${s.entries}</td><td>${s.bugFixEntries}</td><td>${s.tasksDone}</td><td>${bar(s.presentationPct)} ${s.presentationPct}%</td><td>${s.blockerEntries}</td></tr>`).join('')}
      </tbody></table></div><p class="muted">Working days are Monday to Friday in the chosen range.</p>`;
  } else if (tab === 'bugs') {
    const b = await api('GET', `/api/reports/bugs?${range}`);
    body = `<div class="kpis"><div class="kpi"><b>${b.total}</b><span>Raised</span></div><div class="kpi"><b>${b.resolved}</b><span>Fixed</span></div>
      <div class="kpi"><b>${b.open}</b><span>Open</span></div><div class="kpi"><b>${b.meanHoursToFix ?? '—'}</b><span>Mean hours to fix</span></div></div>
      <h3>Open bugs by severity</h3><p>${SEVERITY.map(s => `${tag(s, `sev-${s}`)} ${b.openBySeverity[s] ?? 0}`).join(' &nbsp; ')}</p>
      <h3>Open critical and high bugs</h3>${bugRows(b.openCritical)}`;
  } else if (tab === 'features') {
    const f = await api('GET', '/api/reports/features');
    body = `<div class="scroll"><table><thead><tr><th>Feature</th><th>Project</th><th>Status</th><th>Bugs</th><th>Open</th><th>Fixed</th><th>Progress</th></tr></thead><tbody>
      ${f.rows.map(r => `<tr><td><a href="#/item/${r.featureId}">${esc(r.title)}</a></td><td>${esc(projectName(r.projectId))}</td><td>${tag(STATUS[r.status] || r.status)}</td>
        <td>${r.bugs}</td><td>${r.bugsOpen}</td><td>${r.bugsFixed}</td><td>${bar(r.percentFixed)} ${r.percentFixed}%</td></tr>`).join('')}</tbody></table></div>`;
  } else if (tab === 'velocity') {
    const v = await api('GET', '/api/reports/velocity');
    body = `<p>Average points finished per closed sprint: <b>${v.averageVelocity}</b></p>
      <div class="scroll"><table><thead><tr><th>Sprint</th><th>Ended</th><th>Committed</th><th>Finished</th></tr></thead><tbody>
      ${v.rows.map(r => `<tr><td>${esc(r.name)}</td><td>${fmtDate(r.end)}</td><td>${r.committed}</td><td>${r.done}</td></tr>`).join('') || '<tr><td colspan="4" class="muted">No closed sprints yet.</td></tr>'}
      </tbody></table></div>`;
  } else if (tab === 'stages') {
    const s = await api('GET', '/api/reports/stages');
    body = `<div class="scroll"><table><thead><tr><th>Project</th><th>Stage</th><th>Status</th><th>Planned</th><th>Consulted client</th><th>Timing agreed</th><th>Acceptance</th><th>Answered</th></tr></thead><tbody>
      ${s.rows.map(r => `<tr><td>${esc(r.project)}</td><td>${esc(r.stage)}</td><td>${tag(STAGE_STATUS[r.status])}</td>
        <td>${fmtDate(r.plannedStart)} – ${fmtDate(r.plannedEnd)}</td><td>${esc(r.consultedCustomer || '—')}</td><td>${esc(r.timingAgreed || '—')}</td>
        <td>${esc(r.acceptance)}</td><td>${bar(r.answeredPct)} ${r.answeredPct}%</td></tr>`).join('')}</tbody></table></div>`;
  } else if (tab === 'customers') {
    const c = await api('GET', '/api/reports/customers');
    body = `<p class="muted">A client with no contact for more than ${c.cadenceDays} days is marked overdue.</p>
      <div class="scroll"><table><thead><tr><th>Client</th><th>Project</th><th>Responsible for</th><th>Keeps in touch</th><th>Contacts (30 days)</th><th>Last contact</th><th>Issues raised</th><th>Open</th><th>First response (avg)</th><th>Escalations</th><th>Time to resolve</th><th>Accepted / rejected</th></tr></thead><tbody>
      ${c.rows.map(r => `<tr><td>${esc(r.customer)}</td><td>${esc(r.project)}</td><td>${esc(r.responsibility || '—')}</td><td>${esc(r.contactOwner || '—')}</td>
        <td>${r.contactsLast30Days}</td><td>${r.lastContact ? fmtDate(r.lastContact) : 'never'}${r.contactOverdue ? ' <span class="late">overdue</span>' : ''}</td>
        <td>${r.issuesRaised}</td><td>${r.issuesOpen}</td>
        <td>${r.averageHoursToFirstResponse != null ? fmtMinutes(r.averageHoursToFirstResponse * 60) : '—'}</td>
        <td>${r.escalationsOpen} open of ${r.escalationsTotal}${r.highestEscalationLevel ? `, highest level ${r.highestEscalationLevel}` : ''}</td>
        <td>${r.averageHoursToResolveEscalation != null ? fmtMinutes(r.averageHoursToResolveEscalation * 60) : '—'}</td>
        <td>${r.stagesAccepted} / ${r.stagesRejected}</td></tr>`).join('') || '<tr><td colspan="12" class="muted">No clients linked yet.</td></tr>'}
      </tbody></table></div>`;
  } else if (tab === 'lead') {
    body = await leadBriefingHtml(end, params.get('user') || '');
  } else if (tab === 'ops') {
    body = await opsChecksHtml(end);
  } else if (tab === 'exports') {
    body = `<p>Date range: ${esc(start)} to ${esc(end)}. Exports contain decrypted content and are recorded in the audit trail.</p>
      <div class="row"><button id="exp-logs">Download daily logs (CSV)</button><button class="ghost" id="exp-att">Download attendance (CSV)</button></div>`;
  }

  const dayTabs = tab === 'lead' || tab === 'ops';
  app.innerHTML = pageHead('Reports', 'Each report shows what your role allows.') + `
    <section class="card no-print">
      <div class="tabs">${tabs.map(([k, l]) => `<a href="#/reports?tab=${k}&from=${start}&to=${end}" class="${k === tab ? 'on' : ''}">${l}</a>`).join('')}</div>
      ${tab === 'exports' || dayTabs ? '' : `<form class="row" id="range">
        ${field('From', `<input type="date" name="from" value="${start}" class="auto">`)}
        ${field('To', `<input type="date" name="to" value="${end}" class="auto">`)}
        <button>Show</button></form>`}
    </section>
    <section class="card">${body}</section>`;

  const range_ = $('#range');
  if (range_) range_.onsubmit = e => { e.preventDefault(); const d = Object.fromEntries(new FormData(range_)); location.hash = `#/reports?tab=${tab}&from=${d.from}&to=${d.to}`; };
  if (can('reports.export') && tab === 'exports') {
    $('#exp-logs').onclick = () => download(`/api/reports/export/logs.csv?${range}`, `daily-logs-${start}-${end}.csv`).catch(e => toast(e.message));
    $('#exp-att').onclick = () => download(`/api/reports/export/attendance.csv?${range}`, `attendance-${start}-${end}.csv`).catch(e => toast(e.message));
  }
  if (dayTabs) {
    const dayForm = $('[data-day-form]');
    dayForm.onsubmit = e => {
      e.preventDefault();
      const d = Object.fromEntries(new FormData(dayForm));
      const user = d.user ? `&user=${d.user}` : '';
      location.hash = `#/reports?tab=${tab}&to=${d.date}${user}`;
    };
  }
  $$('[data-ops-form]').forEach(f => f.onsubmit = async e => {
    e.preventDefault();
    const d = Object.fromEntries(new FormData(f));
    try {
      await api('PUT', `/api/ops/checks/${f.dataset.opsForm}?date=${f.dataset.day}`, { answer: d.answer, notes: d.notes });
      toast('Saved');
      await refresh();
    } catch (err) { toast(err.message); }
  });
}

// The lead's briefing: the development questions for the previous working day, and today's plan. Filter by person.
async function leadBriefingHtml(day, user) {
  const q = new URLSearchParams({ date: day, ...(user ? { userId: user } : {}) });
  const r = await api('GET', `/api/reports/lead-briefing?${q}`);
  const [completed, planned, behind, qa, critical, production, standards, qaControls, notify, constraints] = r.questions.map(x => x.answer);
  const people = teamPeople();
  const picker = `<form class="row" data-day-form>
    ${field('Day', `<input type="date" name="date" value="${day}" class="auto">`)}
    ${field('Person', `<select name="user"><option value="">Everyone</option>${people.map(p => `<option value="${p.id}" ${p.id === user ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select>`)}
    <button>Show</button></form>`;
  const section = (title, html) => `<h3>${esc(title)}</h3>${html}`;
  return `${picker}
    <p class="muted">Yesterday: ${fmtDate(r.yesterday)}${r.userName ? ` · showing ${esc(r.userName)}` : ''}. Development questions for the Development Head.</p>
    ${section('What did the team complete yesterday?', itemTable(completed))}
    ${section('What is planned for today?', itemTable(planned))}
    ${section('Which projects are behind schedule?', behindList(behind))}
    ${section('Which deliverables are awaiting QA?', itemTable(qa))}
    ${section('What critical bugs are open?', itemTable(critical))}
    ${section('Are there any production issues?', itemTable(production))}
    ${section('Are developers following coding and documentation standards?', controlList(standards))}
    ${section('Have all changes been tested before deployment?', controlList(qaControls))}
    ${section('Are there any changes deployed without customer notification?', controlList(notify))}
    ${section('Are there any dependencies or resource constraints?', constraintsHtml(constraints))}`;
}

// Lists work items. When the rows carry a time (for example, when it was finished), that time is shown too.
function itemTable(list) {
  if (!list.length) return empty('Nothing here.');
  const showAt = list.some(i => i.at);
  return `<div class="scroll"><table><thead><tr><th>Title</th><th>Project</th><th>Assigned to</th><th>Status</th><th>Due</th><th>Tests passed</th>${showAt ? '<th>Finished at</th>' : ''}</tr></thead><tbody>
    ${list.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${esc(i.project)}</td>
      <td>${esc(i.assignees) || '<span class="muted">Nobody yet</span>'}</td><td>${tag(STATUS[i.status] || i.status)}</td>
      <td>${fmtDate(i.dueDate)}</td><td>${i.testCases ? `${i.testsPassed} of ${i.testCases}` : '<span class="muted">No test cases</span>'}</td>
      ${showAt ? `<td>${i.at ? fmtDT(i.at) : ''}</td>` : ''}</tr>`).join('')}
    </tbody></table></div>`;
}

function behindList(list) {
  if (!list.length) return empty('No project is behind schedule.');
  return `<ul class="plain">${list.map(p => `<li><b>${esc(p.project)}</b> · deadline ${fmtDate(p.deadline)}${p.pastDeadline ? ' · past deadline' : ''} · ${p.openItems} open item(s)
    ${p.overdueMilestones.map(m => `<br><span class="muted">Overdue milestone: ${esc(m.title)} (due ${fmtDate(m.dueDate)}${m.owner ? `, owner ${esc(m.owner)}` : ''})</span>`).join('')}</li>`).join('')}</ul>`;
}

const CONTROL_LABELS = { pass: 'In place', fail: 'Gap', 'not-tracked': 'Not tracked', 'by-design': 'Enforced in code' };

function controlList(list) {
  if (!list.length) return empty('No controls to show.');
  return `<ul class="plain">${list.map(c => `<li>${tag(CONTROL_LABELS[c.status] || c.status, c.status === 'pass' ? 'ok' : '')} <b>${c.no}. ${esc(c.title)}</b>
    ${c.issues.length ? `<ul class="plain">${c.issues.map(x => `<li class="muted">${esc(x)}</li>`).join('')}</ul>` : ''}</li>`).join('')}</ul>`;
}

function constraintsHtml(c) {
  const blockers = c.blockers.length
    ? `<ul class="plain">${c.blockers.map(b => `<li><b>${esc(b.person)}</b> <span class="muted">${fmtDT(b.at)}</span>: ${esc(b.text)}</li>`).join('')}</ul>`
    : empty('No blockers logged since yesterday.');
  const load = c.workload.length
    ? `<div class="scroll"><table><thead><tr><th>Person</th><th>Open items</th></tr></thead><tbody>${c.workload.map(w => `<tr><td>${esc(w.person)}</td><td>${w.open}</td></tr>`).join('')}</tbody></table></div>`
    : empty('Nobody has open items.');
  return `<h4>Blockers</h4>${blockers}<h4>Open work per person</h4>${load}`;
}

// The operations and security checks for one day, answered by the product and delivery head, and the standing controls.
async function opsChecksHtml(day) {
  const r = await api('GET', `/api/ops/checks?date=${day}`);
  const row = x => `<form class="row ops-row" data-ops-form="${x.key}" data-day="${day}">
    <div class="ops-q"><b>${esc(x.text)}</b> ${tag(x.status === 'attention' ? 'Needs attention' : x.status === 'not-answered' ? 'Not answered' : x.status === 'unknown' ? 'Unknown' : 'OK', x.status === 'attention' ? 'sev-critical' : '')}
      ${x.answeredBy ? `<br><span class="muted">Answered by ${esc(x.answeredBy)} ${fmtDT(x.answeredAt)}</span>` : ''}</div>
    <select name="answer" ${can('ops.answer') ? '' : 'disabled'}>${['yes', 'no', 'unknown'].map(a => `<option value="${a}" ${x.answer === a ? 'selected' : ''}>${a}</option>`).join('')}</select>
    <input name="notes" maxlength="2000" value="${esc(x.notes)}" placeholder="Notes, ticket or evidence" ${can('ops.answer') ? '' : 'disabled'}>
    ${can('ops.answer') ? '<button class="ghost">Save</button>' : ''}</form>`;
  const group = (title, section) => card(title, r.rows.filter(x => x.section === section).map(row).join(''));
  return `<p class="muted">Answers for ${fmtDate(r.date)}. ${r.attention} need attention, ${r.notAnswered} not answered.</p>
    ${group('Operations and security, yesterday', 'Operations and security, yesterday')}
    ${group('Non-negotiable controls', 'Non-negotiable controls')}`;
}

function bar(pct) { return `<span class="bar small"><i data-w="${Math.max(0, Math.min(100, pct || 0))}"></i></span>`; }

// ---------- Users and Roles: two separate pages ----------
async function viewUsers() {
  const users = (await api('GET', '/api/admin/users')).users;
  const roles = (await api('GET', '/api/admin/roles')).roles;
  app.innerHTML = pageHead('Users', 'Add people, give each a role, and deactivate someone who leaves. A role decides what a person can do: see Roles.') + `
    ${card('People', `<p class="muted">"Reports to" decides who sees whose work on the dashboard. A supervisor sees their own work and the work of everyone below them.</p>
      <div class="scroll"><table><thead><tr><th>Name</th><th>Username</th><th>Role</th><th>Reports to</th><th>Active</th><th></th></tr></thead><tbody>
      ${users.map(u => `<tr>
        <td>${esc(u.name)}</td><td>${esc(u.username)}</td>
        <td><select data-role="${u.id}" ${u.id === me.id ? 'disabled' : ''}>${opts(roles.map(r => [r.key, r.name]), u.role)}</select></td>
        <td><select data-supervisor="${u.id}" ${u.id === me.id ? 'disabled' : ''}>${opts(users.filter(x => x.id !== u.id && x.role !== 'customer').map(x => [x.id, x.name]), u.supervisorId ?? '', 'Nobody (top of the line)')}</select></td>
        <td><button class="${u.isActive ? 'ok' : 'bad'}" data-active="${u.id}" data-on="${u.isActive ? 1 : 0}" ${u.id === me.id ? 'disabled' : ''}>${u.isActive ? 'Active' : 'Inactive'}</button></td>
        <td><details><summary>reset password</summary><form class="stack" data-reset="${u.id}">${pwField('newPassword')}<div class="actions"><button class="ghost">Set new password</button></div></form></details></td>
      </tr>`).join('')}</tbody></table></div>`)}
    ${collapsible('Add a person', `<form class="stack" data-user>
      <div class="grid2">
        ${field('Full name', '<input name="name" required maxlength="120">')}
        ${field('Username', '<input name="username" required pattern="[a-zA-Z0-9._-]{3,64}" placeholder="letters, digits, dot, dash">')}
        ${field('Temporary password (12+ characters)', pwField('password'), 'Press Generate for a strong one. Note it down or copy it before saving, then give it to the person.')}
        ${field('Role', `<select name="role">${opts(roles.map(r => [r.key, r.name]), 'member')}</select>`, 'Clients use the Client role and see only the portal.')}
        ${field('Reports to', `<select name="supervisorId">${opts(users.filter(x => x.role !== 'customer').map(x => [x.id, x.name]), '', 'Nobody (top of the line)')}</select>`)}
      </div>
      <div class="actions"><button>Add person</button></div>
    </form>`, true)}`;

  bindVoice(app);
  $$('[data-role]').forEach(s => {
    s.onchange = async () => { try { await api('PATCH', `/api/admin/users/${s.dataset.role}`, { role: s.value }); toast('Role updated'); await refresh(); } catch (err) { toast(err.message); } };
  });
  $$('[data-active]').forEach(b => {
    b.onclick = async () => { try { await api('PATCH', `/api/admin/users/${b.dataset.active}`, { isActive: b.dataset.on !== '1' }); toast('Updated'); await refresh(); } catch (err) { toast(err.message); } };
  });
  $$('[data-supervisor]').forEach(s => {
    s.onchange = async () => {
      try {
        await api('PATCH', `/api/admin/users/${s.dataset.supervisor}`, s.value ? { supervisorId: s.value } : { clearSupervisor: true });
        toast('Reporting line updated'); await refresh();
      } catch (err) { toast(err.message); }
    };
  });
  $$('[data-reset]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('POST', `/api/admin/users/${f.dataset.reset}/reset-password`, Object.fromEntries(new FormData(f))); toast('Password set. They should change it after logging in.'); }
      catch (err) { toast(err.message); }
    };
  });
  onSubmit('[data-user]', async d => { await api('POST', '/api/admin/users', { ...d, supervisorId: d.supervisorId || null }); }, 'Person added');
}

async function viewRoles() {
  const roles = (await api('GET', '/api/admin/roles')).roles;
  const catalog = (await api('GET', '/api/admin/permissions')).permissions;
  app.innerHTML = pageHead('Roles', 'A role is a named set of permissions. Change what a role can do here; the Administrator role always keeps everything.') + `
    ${roles.map(r => `<section class="card">
      <h2>${esc(r.name)} ${r.isBuiltIn ? tag('built in', '') : tag('custom', 'ok')} <small class="muted">${r.users} ${r.users === 1 ? 'person' : 'people'}</small></h2>
      <p class="muted">${esc(r.description)}</p>
      <form class="stack" data-role-form="${r.key}">
        <div class="checks">${catalog.map(p => `<label class="check" title="${esc(p.explanation)}"><input type="checkbox" name="permissions" value="${p.key}" ${r.permissions.includes(p.key) ? 'checked' : ''} ${r.key === 'admin' ? 'disabled' : ''}> ${esc(p.label)}</label>`).join('')}</div>
        <div class="row">${r.key === 'admin' ? '<span class="muted">The Administrator role cannot be reduced.</span>' : '<button>Save permissions</button>'}
          ${!r.isBuiltIn && r.users === 0 ? `<button class="bad" type="button" data-delete-role="${r.key}">Delete role</button>` : ''}</div>
      </form>
    </section>`).join('')}
    ${collapsible('Create a role', `<form class="stack" data-new-role>
      <div class="grid3">
        ${field('Role name', '<input name="name" required maxlength="120" placeholder="e.g. QA lead">')}
        ${field('Short key (letters, digits, dashes)', '<input name="key" required pattern="[a-z0-9-]{3,64}" placeholder="qa-lead">')}
        ${field('What it is for', '<input name="description" maxlength="500">')}
      </div>
      <div class="checks">${catalog.map(p => `<label class="check" title="${esc(p.explanation)}"><input type="checkbox" name="permissions" value="${p.key}"> ${esc(p.label)}</label>`).join('')}</div>
      <div class="actions"><button>Create role</button></div>
    </form>`, false)}`;

  bindVoice(app);
  $$('[data-role-form]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('PATCH', `/api/admin/roles/${f.dataset.roleForm}`, { permissions: checked(f, 'permissions') }); toast('Permissions saved'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  $$('[data-delete-role]').forEach(b => {
    b.onclick = async () => {
      if (!confirm('Delete this role?')) return;
      try { await api('DELETE', `/api/admin/roles/${b.dataset.deleteRole}`); toast('Role deleted'); await refresh(); } catch (err) { toast(err.message); }
    };
  });
  onSubmit('[data-new-role]', async (d, f) => {
    await api('POST', '/api/admin/roles', { key: d.key, name: d.name, description: d.description, permissions: checked(f, 'permissions') });
  }, 'Role created');
}

// ---------- Audit trail ----------
async function viewAudit(_, params) {
  const from = params.get('from') || dayAfter(today(), -6);
  const to = params.get('to') || today();
  const type = params.get('type') || '';
  const qs = new URLSearchParams({ from, to });
  if (type) qs.set('entityType', type);
  const events = (await api('GET', `/api/admin/audit?${qs}`)).events;

  app.innerHTML = pageHead('Audit trail', 'Every sign-in, change, presentation and export, with who did it and when.') + `
    <section class="card"><form class="row" id="audit-filter">
      ${field('From', `<input type="date" name="from" value="${from}" class="auto">`)}
      ${field('To', `<input type="date" name="to" value="${to}" class="auto">`)}
      ${field('Type', `<select name="type">${opts([['', 'All'], ['item', 'Tasks and bugs'], ['user', 'Users'], ['project', 'Projects'], ['stage', 'Stages'], ['role', 'Roles'], ['escalation', 'Escalations'], ['export', 'Exports']], type)}</select>`)}
      <button>Show</button></form></section>
    ${card(`${events.length} events`, `<div class="scroll"><table><thead><tr><th>When</th><th>Who</th><th>What</th><th>Type</th><th>Detail</th></tr></thead><tbody>
      ${events.map(e => `<tr><td>${fmtDT(e.at)}</td><td>${esc(personName(e.actorId) || 'System')}</td><td>${esc(e.action)}</td><td>${esc(e.entityType)}</td><td>${esc(e.detail)}</td></tr>`).join('') || '<tr><td colspan="5" class="muted">No events in this range.</td></tr>'}
      </tbody></table></div>`)}`;

  const f = $('#audit-filter');
  f.onsubmit = e => { e.preventDefault(); const d = Object.fromEntries(new FormData(f)); location.hash = `#/audit?from=${d.from}&to=${d.to}&type=${d.type}`; };
}

// ---------- Client portal ----------
async function viewPortal() {
  const list = (await api('GET', '/api/portal/projects')).projects;
  app.innerHTML = pageHead('My projects', 'Follow your projects, accept each stage, and tell us about problems by typing or speaking.') + `
    <div class="cards">${list.map(p => `<a class="project-card" href="#/project/${p.id}">
      <b>${esc(p.name)}</b>
      <span class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)}` : 'No deadline set'}</span>
      <span>Stages ${p.stagesDone} of ${p.stagesTotal} complete · ${p.issuesOpen} open issue(s)</span>
    </a>`).join('') || empty('No projects have been shared with you yet.')}</div>`;
}

async function viewPortalProject(id) {
  const d = await api('GET', `/api/portal/projects/${id}`);
  app.innerHTML = `<p><a href="#/portal">← My projects</a></p>
    <header class="page-head"><h1>${esc(d.project.name)}</h1><p class="muted">${esc(d.project.description || '')}${d.project.deadline ? ` · Deadline ${fmtDate(d.project.deadline)}` : ''}</p></header>
    ${collapsible('Stages and your decisions', d.stages.map(s => `<details class="stage" ${s.status === 'in-progress' ? 'open' : ''}>
      <summary><span><b>${s.order}. ${esc(s.name)}</b> ${tag(STAGE_STATUS[s.status], s.status === 'completed' ? 'ok' : '')}
        ${s.acceptance === 'accepted' ? tag('you accepted', 'ok') : s.acceptance === 'rejected' ? tag('you rejected', 'bad') : s.needsYourAcceptance ? tag('needs your acceptance', 'bad') : ''}</span></summary>
      <div class="section-body">
        <p>${esc(s.nature)}</p>
        ${s.needsYourAcceptance ? `<form class="stack" data-accept="${s.id}">
          <div class="grid3">
            ${field('Your decision', `<select name="decision">${opts([['accepted', 'I accept this stage'], ['rejected', 'I do not accept yet']], '')}</select>`)}
            ${field('Name of the person signing', '<input name="signedBy" required maxlength="120">')}
            ${field('Comment (optional)', '<input name="comment" maxlength="2000">')}
          </div>
          <div class="actions"><button>Record my decision</button></div>
        </form>` : ''}
      </div></details>`).join(''), true)}
    ${collapsible('Raise an issue', `<form class="stack" data-issue>
      ${field('What is the problem?', '<textarea name="text" rows="3" maxlength="5000" data-voice required placeholder="Describe what you saw. You can type, or press Speak."></textarea>')}
      <div class="grid2">
        ${field('How serious is it?', `<select name="severity">${opts(SEVERITY.map(s => [s, s]), 'medium')}</select>`)}
        ${field('Which stage is it about?', `<select name="stageId">${opts(d.stages.map(s => [s.id, s.name]), '', 'Not sure')}</select>`)}
      </div>
      <div class="actions"><button>Send issue</button></div>
    </form>`, true)}
    ${collapsible(`Issues and how they are going (${d.issues.length})`, d.issues.length ? d.issues.map(i => `<details class="task-report">
      <summary><span><b>${esc(i.title)}</b> ${tag(STATUS[i.status] || i.status, ['fixed', 'done'].includes(i.status) ? 'ok' : '')} ${i.mine ? tag('raised by you', '') : ''}</span>
        <small class="muted">${fmtDT(i.createdAt)}</small></summary>
      <div class="section-body">
        ${i.description ? `<p class="prose">${esc(i.description)}</p>` : ''}
        <ol class="timeline">${i.steps.map(s => `<li><div class="step"><b>${esc(s.label)}</b> <span class="muted">${fmtDT(s.at)}</span></div></li>`).join('') || '<li class="muted">Not started yet.</li>'}</ol>
        <form class="stack" data-feedback="${i.id}">
          ${field('Your feedback', '<textarea name="note" rows="2" maxlength="5000" data-voice></textarea>')}
          <label class="check"><input type="checkbox" name="confirm"> I confirm this is resolved to my satisfaction</label>
          <div class="actions"><button>Send</button></div>
        </form>
      </div></details>`).join('') : empty('You have not raised any issues on this project.'), true)}`;

  bindVoice(app);
  $$('[data-accept]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('POST', `/api/portal/stages/${f.dataset.accept}/acceptance`, Object.fromEntries(new FormData(f))); toast('Your decision is recorded'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  const issue = $('[data-issue]');
  issue.onsubmit = async e => {
    e.preventDefault();
    const v = Object.fromEntries(new FormData(issue));
    try { await api('POST', `/api/portal/projects/${id}/issues`, { text: v.text, severity: v.severity, stageId: v.stageId || null }); toast('Issue sent. The team has been told.'); await refresh(); }
    catch (err) { toast(err.message); }
  };
  $$('[data-feedback]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      const v = new FormData(f);
      try {
        await api('POST', `/api/portal/items/${f.dataset.feedback}/feedback`, { note: v.get('note') || '', confirm: v.get('confirm') === 'on' });
        toast('Thank you. Your feedback is recorded.');
        await refresh();
      } catch (err) { toast(err.message); }
    };
  });
}

// ---------- My account ----------
async function viewAccount() {
  app.innerHTML = pageHead('My account', `${me.name} · ${roleName(me.role)}`) + `
    ${card('Change my password', `<form class="stack narrow-form" data-pass>
      ${field('Current password', '<input name="current" type="password" required maxlength="128">')}
      ${field('New password (12+ characters)', '<input name="next" type="password" minlength="12" maxlength="128" required>')}
      <div class="actions"><button>Change password</button></div>
    </form>`)}
    ${card('What I can do', `<ul class="plain">${[...perms].sort().map(p => `<li>${esc(p)}</li>`).join('')}</ul>`)}`;
  onSubmit('[data-pass]', async d => { await api('POST', '/api/auth/change-password', d); }, 'Password changed');
}

start();
