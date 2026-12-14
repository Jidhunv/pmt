// The working day: live timers, today's assignment, the board, the Gantt chart, history, files and time reports.
// Loaded before app.js. It uses the helpers defined there (api, esc, tag, field, toast, refresh...) when its functions run.

const STAGES = [['open', 'To do'], ['in-progress', 'In development'], ['ready-for-test', 'Sandbox'],
  ['in-test', 'Testing'], ['fixed', 'Delivered'], ['done', 'Accepted']];
const STAGE_ORDER = STAGES.map(s => s[0]);
const isResolved = i => ['fixed', 'done'].includes(i.status);
const isMine = i => i.assignees.some(a => a.userId === me.id);
const isLate = i => !!i.dueDate && i.dueDate < today() && !isResolved(i);
const WORK_TYPES = ['feature', 'bug', 'enhancement', 'task', 'subtask', 'spike', 'tech_debt']; // things people build, test and deliver

// Starting text for the types that have a standard shape. The person edits it; nothing is saved until they press Create.
// What a subtask can belong to (the server checks the same list).
const SUBTASK_PARENTS = ['feature', 'bug', 'task', 'spike', 'tech_debt'];

// Types that must belong to a project (the server checks the same list).
const PROJECT_ITEM_TYPES = ['task', 'subtask', 'spike', 'tech_debt'];

const ITEM_TEMPLATES = {
  spike: {
    title: 'Spike: what do we need to find out?',
    description: 'Question to answer:\n\nTime-box (for example 2 days, 16 hours at most):\n\nAcceptance criteria:\n- Options tested in a sandbox or prototype\n- Comparison written up (cost, reliability, effort)\n- Recommendation made to the tech lead\n- Follow-up stories created in the backlog',
  },
  tech_debt: {
    title: 'Refactor: what should be cleaned up?',
    description: 'Why it matters (impact on users, speed or delivery):\n\nAcceptance criteria:\n- Existing behaviour and API stay the same\n- Tests cover the changed code\n- Measured improvement, if it is about speed',
  },
};
let itemsAt = Date.now();     // when the items were loaded, so running timers keep counting from there

// ---------- Icons ----------
const ICONS = {
  history: '<path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l3 2"/>',
  clip: '<path d="m21 11-9 9a5 5 0 0 1-7-7l9-9a3.5 3.5 0 0 1 5 5l-9 9a1.8 1.8 0 0 1-2.5-2.5L15 7"/>',
  bell: '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 8 3 8H3s3-1 3-8"/><path d="M10 20a2 2 0 0 0 4 0"/>',
  play: '<path d="M7 4v16l13-8z" fill="currentColor"/>',
  pause: '<path d="M7 5v14M17 5v14" stroke-width="4"/>',
  aside: '<circle cx="12" cy="12" r="9"/><path d="M10 9v6M14 9v6"/>',
};
const icon = name => `<svg class="icon" viewBox="0 0 24 24" aria-hidden="true">${ICONS[name]}</svg>`;
const iconButton = (name, label, attrs) => `<button type="button" class="icon-btn" title="${esc(label)}" aria-label="${esc(label)}" ${attrs}>${icon(name)}</button>`;
const historyButton = (id, title, stage = '') =>
  iconButton('history', stage ? `History of this stage` : `History of ${title}`, `data-act="history" data-id="${id}" ${stage ? `data-stage="${stage}"` : ''}`);

// ---------- Live clocks ----------
// Seconds as h:mm:ss. A negative time means the work has gone past its estimate.
function clockText(seconds) {
  const s = Math.abs(Math.trunc(seconds));
  const two = n => String(n).padStart(2, '0');
  return `${seconds < 0 ? '−' : ''}${Math.floor(s / 3600)}:${two(Math.floor(s / 60) % 60)}:${two(s % 60)}`;
}

// rate: how many timers are running. down: counts down towards and past zero, instead of up.
function clock(seconds, rate = 0, down = false, since = Date.now()) {
  return `<span class="clock ${down && seconds < 0 ? 'over' : ''}" data-clock="${Math.trunc(seconds)}" data-rate="${rate}" data-down="${down ? 1 : 0}" data-since="${since}">${clockText(seconds)}</span>`;
}
const remaining = i => i.estimateMinutes ? i.estimateMinutes * 60 - i.spentSeconds : null;
const spentClock = i => clock(i.spentSeconds, i.running, false, itemsAt);
const leftClock = i => i.estimateMinutes ? clock(remaining(i), i.running, true, itemsAt) : '<span class="muted">No estimate</span>';

setInterval(() => {
  document.querySelectorAll('[data-clock]').forEach(el => {
    const rate = Number(el.dataset.rate);
    if (!rate) return;
    const gone = rate * Math.floor((Date.now() - Number(el.dataset.since)) / 1000);
    const down = el.dataset.down === '1';
    const value = Number(el.dataset.clock) + (down ? -gone : gone);
    el.textContent = clockText(value);
    if (down && value < 0 && !el.classList.contains('over')) {
      el.classList.add('over');
      if (el.closest('#running')) toast('You have reached the estimated time. The timer now counts the extra time.');
    }
  });
}, 1000);

const fmtEstimate = m => m ? fmtMinutes(m) : '—';
const fmtSpent = s => s > 0 ? fmtMinutes(Math.floor(s / 60)) : '—';

// ---------- The header: what is running now, and what needs attention ----------
// The attendance timer: how long this person has been logged in today. Shown on every page, next to the running work.
function paintAttendance() {
  const box = document.getElementById('attendance');
  if (!box) return;
  const since = meta?.attendanceSince;
  box.hidden = !since || isCustomer();
  if (box.hidden) { box.innerHTML = ''; return; }
  // The link goes to My day, where the day's work is started, paused and stopped.
  box.innerHTML = `<a href="#/day" class="att-link" title="Open My day to start, pause or stop work">
    <span class="att-dot" aria-hidden="true"></span>
    <span>Logged in ${esc(fmtTime(since))}</span></a>`;
}

setInterval(() => {
  document.querySelectorAll('[data-att-since]').forEach(el => {
    el.textContent = clockText((Date.now() - Date.parse(el.dataset.attSince)) / 1000);
  });
}, 1000);

// The two-hour check. After two hours the running timer asks "still working?". It keeps running until the person
// stops it or the day ends; an unanswered check is recorded again every two hours on the server.
const CHECK_BEEP_MS = 5 * 60 * 1000;
const checkState = { shownDue: null, beepAt: 0 };
const checkMuted = () => { try { return localStorage.getItem('dt-check-mute') === '1'; } catch { return false; } };
const setCheckMuted = on => { try { localStorage.setItem('dt-check-mute', on ? '1' : '0'); } catch { /* storage blocked */ } };

function checkDue() {
  const check = meta?.timerCheck;
  return check && Date.now() >= Date.parse(check.dueAt) ? check : null;
}

function beepOnce() {
  try {
    const ctx = beepOnce.ctx || (beepOnce.ctx = new (window.AudioContext || window.webkitAudioContext)());
    const osc = ctx.createOscillator(), gain = ctx.createGain();
    osc.frequency.value = 880; gain.gain.value = 0.04;          // quiet: a reminder, not an alarm
    osc.connect(gain); gain.connect(ctx.destination);
    osc.start(); osc.stop(ctx.currentTime + 0.15);
  } catch { /* no sound available: the red light still shows */ }
}

function paintRunning() {
  paintAttendance();
  const box = document.getElementById('running');
  const item = meta?.runningItemId && itemById(meta.runningItemId);
  box.hidden = !item;
  if (!item) { box.innerHTML = ''; box.classList.remove('checking'); checkState.shownDue = null; return; }
  const due = checkDue();
  checkState.shownDue = due ? meta.timerCheck.dueAt : null;
  if (!due) checkState.beepAt = 0; // answered or not yet due: the next reminder starts from zero
  box.classList.toggle('checking', !!due);
  const controls = due
    ? `<span class="check-q"><b>Still working on this?</b> <span class="muted">It keeps running until you stop it or the day ends.</span></span>
       <button type="button" class="small" data-act="check-continue">Continue</button>
       <button type="button" class="small ghost" data-act="check-stop">Stop</button>
       <button type="button" class="icon-btn" data-act="check-mute" aria-pressed="${checkMuted()}" title="${checkMuted() ? 'Turn the reminder sound on' : 'Mute the reminder sound'}">${checkMuted() ? 'Sound off' : 'Sound on'}</button>`
    : iconButton('pause', 'Pause my timer', `data-act="pause" data-id="${item.id}"`);
  box.innerHTML = `<a href="#/item/${item.id}" title="${esc(item.title)}">${esc(item.title)}</a>
    ${item.estimateMinutes ? leftClock(item) : spentClock(item)}
    ${controls}`;
}

// Admins only: the stored data must be re-encrypted under the current data key. Due when it was never done, when it is
// 30 days old, or when the key changed since the last run. The banner stays until the re-encrypt is run.
function paintKeyAlert() {
  const box = document.getElementById('key-alert');
  if (!box) return;
  const k = meta?.keyRotation;
  if (!k?.due) { box.hidden = true; box.innerHTML = ''; return; }
  const why = k.reason === 'never' ? 'The stored data has never been re-encrypted under the current key.'
    : k.reason === 'key-changed' ? 'The data key changed, and the stored data has not been re-encrypted under it yet.'
    : `The stored data was last re-encrypted on ${new Date(k.lastAt).toLocaleDateString()}, more than 30 days ago.`;
  box.innerHTML = `<p><b>Data key rotation is due.</b> ${esc(why)}</p>
    <button type="button" class="small" data-act="reencrypt">Re-encrypt all data now</button>`;
  box.hidden = false;
}

// Once a second: shows the check when it falls due and sounds the reminder every five minutes.
setInterval(() => {
  const check = meta?.timerCheck;
  if (!check) return;
  const now = Date.now();
  if (now < Date.parse(check.dueAt)) return;
  if (checkState.shownDue !== check.dueAt) paintRunning();
  if (!checkMuted() && now - checkState.beepAt >= CHECK_BEEP_MS) { beepOnce(); checkState.beepAt = now; }
}, 1000);

async function paintBell() {
  const bell = document.getElementById('bell');
  if (!token || isCustomer() || !can('team.view')) { bell.hidden = true; return; }
  try {
    const { urgent } = await api('GET', '/api/attention');
    bell.hidden = false;
    bell.innerHTML = `${icon('bell')}${urgent ? `<b>${urgent}</b>` : ''}`;
    bell.classList.toggle('alert', urgent > 0);
    const label = urgent ? `${urgent} things need attention` : 'Nothing urgent';
    bell.title = label;
    bell.setAttribute('aria-label', label);
  } catch { /* the bell is a convenience; the page itself reports errors */ }
}
setInterval(() => { if (typeof token !== 'undefined' && token && me) paintBell(); }, 5 * 60 * 1000);

const ATTENTION = {
  overdue: 'Overdue', 'over-time': 'Over time', 'sent-back': 'Sent back', 'on-hold': 'Kept aside',
  'due-today': 'Due today', 'not-started': 'Not started', reminder: 'Reminder', milestone: 'Milestone',
};

function attentionList(rows, showPeople, limit = 0) {
  if (!rows.length) return empty('Nothing needs attention. Well done.');
  const shown = limit ? rows.slice(0, limit) : rows;
  return `<ul class="attention">${shown.map(r => `<li class="${r.urgent ? 'urgent' : ''}">
      ${tag(ATTENTION[r.kind] || r.kind, r.urgent ? 'bad' : 'warn')}
      <span class="grow"><a href="#/${r.itemId ? `item/${r.itemId}` : `project/${r.projectId}`}">${esc(r.title)}</a>
        <small class="muted">${esc(r.detail)}${r.projectId ? ` · ${esc(projectName(r.projectId))}` : ''}${showPeople ? ` · ${esc(r.people || 'Nobody assigned')}` : ''}</small></span>
      ${r.itemId ? historyButton(r.itemId, r.title) : ''}</li>`).join('')}</ul>
    ${shown.length < rows.length ? `<p><a href="#/attention${showPeople ? '?scope=team' : ''}">See all ${rows.length}</a></p>` : ''}`;
}

async function viewAttention(_, params) {
  const team = params.get('scope') === 'team';
  const { rows } = await api('GET', `/api/attention${team ? '?scope=team' : ''}`);
  const groups = Object.keys(ATTENTION).map(k => [k, rows.filter(r => r.kind === k)]).filter(([, list]) => list.length);
  app.innerHTML = pageHead('Needs attention', 'Work that is late, over its estimate, sent back, kept aside or not started, and reminders that are due.') + `
    <div class="tabs"><a href="#/attention" class="${team ? '' : 'on'}">Mine</a><a href="#/attention?scope=team" class="${team ? 'on' : ''}">My team</a></div>
    ${groups.length ? groups.map(([k, list]) => card(`${ATTENTION[k]} (${list.length})`, attentionList(list, team))).join('') : card('All clear', empty('Nothing needs attention. Well done.'))}`;
}

// ---------- My day ----------
const dateRange = i => i.startDate || i.dueDate
  ? `<span class="${isLate(i) ? 'late' : ''}">${fmtDate(i.startDate)} → ${fmtDate(i.dueDate)}${isLate(i) ? ' · overdue' : ''}</span>${i.startDate && i.dueDate && i.dueDate < i.startDate ? ' <span class="tag bad">Due before start</span>' : ''}`
  : '<span class="muted">No dates</span>';

const itemTags = i => `${tag(TYPE_LABEL[i.type] || i.type)} ${tag(STATUS[i.status] || i.status, isResolved(i) ? 'ok' : `st-${i.status}`)}
  ${i.round > 1 ? tag(`Round ${i.round}`, 'warn') : ''} ${i.onHoldSince ? tag('Kept aside', 'warn') : ''}`;

// The one or two things that can happen next to a piece of work. Everything else is on its own page.
function nextButtons(i) {
  if (!can('work.edit')) return '';
  const b = (act, label, cls = 'ghost', extra = '') => `<button type="button" class="${cls} small" data-act="${act}" data-id="${i.id}" ${extra}>${label}</button>`;
  const running = meta.runningItemId === i.id;
  const timer = isMine(i) && !isResolved(i)
    ? running ? b('pause', `${icon('pause')} Pause`, '') : b('start', `${icon('play')} ${i.status === 'open' ? 'Start' : 'Resume'}`, '') : '';
  const simple = ['task', 'subtask'].includes(i.type);
  const next = {
    open: b('move', 'Start work', 'ghost', 'data-to="in-progress"'),
    'in-progress': `${b('move', 'Send to sandbox', 'ghost', 'data-to="ready-for-test"')}${simple ? b('finish', 'Mark done') : ''}`,
    'ready-for-test': b('move', 'Start testing', 'ghost', 'data-to="in-test"'),
    'in-test': `${b('move', 'Test passed', 'ok', 'data-to="fixed"')}${b('fail', 'Test failed', 'bad')}`,
    fixed: b('move', 'Client accepted', 'ghost', 'data-to="done"'),
  }[i.status] || '';
  return `${timer}${next}`;
}

// ---------- My work record: any date range, yesterday by default ----------
const hashQuery = () => new URLSearchParams(location.hash.split('?')[1] || '');

function trackerFilter(q) {
  return { from: q.get('from') || dayAfter(today(), -1), to: q.get('to') || dayAfter(today(), -1), person: q.get('person') || '',
    project: q.get('project') || '', type: q.get('type') || '', stage: q.get('stage') || '' };
}

// Quick ranges, computed on the server's day. Each keeps the other filters.
function trackerPresets(f) {
  const t = today(), y = dayAfter(t, -1);
  const d = new Date(`${t}T00:00:00Z`);
  const lastFirst = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() - 1, 1)).toISOString().slice(0, 10);
  const lastLast = new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), 0)).toISOString().slice(0, 10);
  const rest = { person: f.person, project: f.project, type: f.type, stage: f.stage, ...pickParams() };
  return [['Yesterday', y, y], ['Today', t, t], ['Last 7 days', dayAfter(t, -6), t], ['This month', `${t.slice(0, 8)}01`, t], ['Last month', lastFirst, lastLast]]
    .map(([label, from, to]) => [label, filterAddress('day', { from, to, ...rest })]);
}

function trackerCard(f, canPick) {
  return `<section class="card" id="tracker">
    <div class="row between"><h2>My work record</h2>${can('export') ? '<button type="button" class="ghost small" id="tracker-export">Export CSV</button>' : ''}</div>
    <p class="muted">Yesterday is shown first. Choose any dates. Each day lists the work ticked for it and the time the timers recorded.</p>
    <div class="tabs">${trackerPresets(f).map(([label, href]) => `<a href="${esc(href)}">${label}</a>`).join('')}</div>
    <form class="sheet-filter" id="tracker-filter">
      ${field('From', `<input type="date" name="from" value="${esc(f.from)}">`)}
      ${field('To', `<input type="date" name="to" value="${esc(f.to)}">`)}
      ${canPick ? multiField('person', 'Person', teamPeople().map(p => [p.id, p.name]), f.person, 'Me') : ''}
      ${multiField('project', 'Project', projects.map(p => [p.id, p.name]), f.project, 'All projects')}
      ${multiField('type', 'Type', WORK_TYPES.map(t => [t, TYPE_LABEL[t] || t]), f.type, 'All types')}
      ${multiField('stage', 'Stage', STAGES, f.stage, 'All stages')}
      <div class="actions"><button>Show</button></div>
    </form>
    <div id="tracker-body"><p class="muted">Loading…</p></div>
  </section>`;
}

// Fills the record. Each chosen person is fetched; the project, type and stage filters are applied to their lines.
async function paintTracker(f) {
  const body = $('#tracker-body');
  if (!body) return;
  const people = listOf(f.person);
  const targets = people.length ? people : [''];
  const query = id => new URLSearchParams({ from: f.from, to: f.to, ...(id ? { person: id } : {}) });
  let results;
  try {
    results = await Promise.all(targets.map(id => api('GET', `/api/my-day/tracker?${query(id)}`)));
  } catch (err) {
    body.innerHTML = `<p class="error">${esc(err.message)}</p>`;
    return;
  }
  const projectIds = listOf(f.project), types = listOf(f.type), stages = listOf(f.stage);
  const keep = l => (!projectIds.length || projectIds.includes(l.projectId)) && (!types.length || types.includes(l.type))
    && (!stages.length || stages.includes(l.status));
  const entries = [];
  results.forEach(r => r.days.forEach(d => {
    const lines = d.lines.filter(keep);
    if (lines.length) entries.push({ date: d.date, who: r.person.name, lines, seconds: lines.reduce((s, l) => s + l.seconds, 0) });
  }));
  entries.sort((a, b) => b.date.localeCompare(a.date) || a.who.localeCompare(b.who));
  const total = entries.reduce((s, e) => s + e.seconds, 0);
  const lineCount = entries.reduce((n, e) => n + e.lines.length, 0);
  const showWho = people.length > 1;
  body.innerHTML = `<div class="kpis"><div class="kpi"><b>${fmtSpent(total)}</b><span>Time recorded</span></div>
      <div class="kpi"><b>${lineCount}</b><span>Work items</span></div></div>
    ${entries.length ? entries.map(e => `<section class="tracker-day"><h3>${fmtDate(e.date)}${showWho ? ` · ${esc(e.who)}` : ''} <small class="muted">${fmtSpent(e.seconds)}</small></h3>
      <div class="scroll"><table><thead><tr><th>Work</th><th>Project</th><th>Type</th><th>Stage</th><th>Ticked for the day</th><th>Time that day</th><th>Estimate</th></tr></thead><tbody>
      ${e.lines.map(l => `<tr><td><a href="#/item/${l.itemId}">${esc(l.title)}</a></td><td>${esc(l.project)}</td><td>${tag(TYPE_LABEL[l.type] || l.type)}</td>
        <td>${tag(STATUS[l.status] || l.status, isResolved(l) ? 'ok' : `st-${l.status}`)}</td><td>${l.planned ? 'Yes' : '—'}</td>
        <td>${fmtSpent(l.seconds)}</td><td>${fmtEstimate(l.estimateMinutes)}</td></tr>`).join('')}
      </tbody></table></div></section>`).join('') : empty('No work recorded in these dates.')}`;

  const exp = $('#tracker-export');
  if (exp) exp.onclick = async () => {
    try {
      for (const id of targets) {
        const q = query(id).toString();
        await download(`/api/my-day/tracker.csv?${q}`, `day-tracker-${f.from}-${f.to}.csv`);
      }
    } catch (err) { toast(err.message); }
  };
}

// The pick list's own filters, kept in the address so the work record does not clear them.
const pickParams = () => { const q = hashQuery(); return { pickType: q.get('pickType') || '', pickProject: q.get('pickProject') || '', pickMine: q.get('pickMine') || '' }; };

function bindTracker() {
  const form = $('#tracker-filter');
  if (!form) return;
  form.onsubmit = e => {
    e.preventDefault();
    const d = readFilterForm(form, ['person', 'project', 'type', 'stage']);
    location.hash = filterAddress('day', { ...d, ...pickParams() });
  };
}

async function viewToday() {
  const f = trackerFilter(hashQuery());
  const canPick = can('reports.team') || can('reports.compare');
  const [d, day, attention] = await Promise.all([
    api('GET', '/api/my-day'), api('GET', `/api/day?date=${today()}`), api('GET', '/api/attention')]);
  const att = day.attendance.find(a => a.userId === me.id);
  const logs = day.logs.filter(l => l.userId === me.id);
  const presented = day.presented.some(p => p.userId === me.id);
  const withItem = list => list.map(r => ({ ...r, item: itemById(r.itemId) })).filter(r => r.item);
  const plan = withItem(d.plan), last = withItem(d.last), choose = withItem(d.choose), toTest = withItem(d.toTest);
  // The pick list filters (kept in the address with the work record's filters).
  const pq = hashQuery();
  const pick = { type: pq.get('pickType') || '', project: pq.get('pickProject') || '', mine: pq.get('pickMine') || '' };
  const pickList = choose.filter(r => (!listOf(pick.type).length || listOf(pick.type).includes(r.item.type))
    && (!listOf(pick.project).length || listOf(pick.project).includes(r.item.projectId)) && (!pick.mine || r.mine));
  const runs = r => r.running ? 1 : 0;
  const todayTotal = clock(d.todaySeconds, plan.some(r => r.running) ? 1 : 0);

  const planRow = r => `<li class="work ${r.running ? 'running' : ''} ${isLate(r.item) ? 'is-late' : ''}">
    <div class="work-main">
      <a class="work-title" href="#/item/${r.item.id}">${esc(r.item.title)}</a>
      <div class="meta">${itemTags(r.item)} <small class="muted">${esc(projectName(r.item.projectId))} · ${dateRange(r.item)}</small></div>
    </div>
    <dl class="times">
      <div><dt>Today</dt><dd>${clock(r.daySeconds, runs(r))}</dd></div>
      <div><dt>Spent of ${fmtEstimate(r.item.estimateMinutes)}</dt><dd>${spentClock(r.item)}</dd></div>
      <div class="big"><dt>Time left</dt><dd>${leftClock(r.item)}</dd></div>
    </dl>
    <div class="work-actions">${nextButtons(r.item)}
      ${isResolved(r.item) ? '' : iconButton('aside', 'Keep this aside', `data-act="hold" data-id="${r.item.id}"`)}
      ${historyButton(r.item.id, r.item.title)}
      ${r.running ? '' : `<button type="button" class="icon-btn" title="Take off today's list" aria-label="Take off today's list" data-act="unplan" data-id="${r.item.id}">✕</button>`}</div></li>`;

  app.innerHTML = pageHead('My day', 'Tick what you will do today, press Start when you begin, and the timer does the rest.') + `
    ${trackerCard(f, canPick)}
    ${d.forgotten.map(f => `<form class="notice" data-correct="${f.itemId}">
      <span class="grow"><b>Your timer on “${esc(f.title)}” ran past the end of ${fmtDate(f.date)}</b><br>
        <small>It was closed at 23:59. You started at ${fmtTime(f.startedAt)}. When did you really stop?</small></span>
      <input type="time" name="time" class="auto" required aria-label="Time you stopped"><button>Save</button></form>`).join('')}
    <section class="card day-bar">
      <div><b>${fmtDate(today())}</b><br><small class="muted">${att?.firstLogin ? `Logged in at ${fmtTime(att.firstLogin)}` : 'Not logged in yet'} ${att ? badge(att.status) : ''}</small></div>
      <div><small class="muted">Worked today</small><br><b class="day-total">${todayTotal}</b></div>
      <div class="grow"></div>
      ${presented ? tag('Day presented and locked', 'ok') : '<button id="present" class="ghost" title="Locks your log for today">Present my day</button>'}
    </section>
    ${attention.rows.length ? `<section class="card attention-card"><h2>Needs attention (${attention.rows.length})</h2>${attentionList(attention.rows, false, 4)}</section>` : ''}
    <section class="card" id="today-list"><div class="row between"><h2>Today's assignment (${plan.length})</h2>
        <button type="button" class="ghost small" id="pick-open">Pick from existing work</button></div>
      ${plan.length ? `<ul class="works">${plan.map(planRow).join('')}</ul>` : empty('Nothing ticked for today yet. Tick the work you will do from the list below.')}</section>
    <section class="card" id="to-test"><h2>To test (${toTest.length})</h2>
      <p class="muted">Everything given for testing: in the sandbox, or being tested. Take the ones you will check, then pass or fail them.</p>
      ${toTest.length ? `<ul class="picks">${toTest.map(r => `<li class="${isLate(r.item) ? 'is-late' : ''}">
        <span class="grow"><a href="#/item/${r.item.id}"><b>${esc(r.item.title)}</b></a>
          <small class="muted">${esc(projectName(r.item.projectId))} · ${dateRange(r.item)}</small>
          <small class="muted">Testers: ${r.item.assignees.length ? esc(r.item.assignees.map(a => a.name).join(', ')) : 'nobody yet'}</small></span>
        <span class="meta">${tag(STATUS[r.item.status] || r.item.status, `st-${r.item.status}`)}${r.mine ? tag('Yours', 'ok') : ''}</span>
        <span class="work-actions">${r.mine ? nextButtons(r.item) : `<button type="button" class="small" data-take="${r.item.id}">Take to test</button>`}</span></li>`).join('')}</ul>`
        : empty('Nothing is waiting for testing.')}
    </section>
    <section class="card" id="choose-list"><h2>Pick what you will do today (${pickList.length})</h2>
      <p class="muted">Open features, bugs, enhancements and tasks: yours, and any nobody has taken yet. Ticking one takes it on for you. Work carried over from the last day is at the top.</p>
      <form class="sheet-filter" id="pick-filter">
        ${multiField('pickType', 'Type', WORK_TYPES.map(t => [t, TYPE_LABEL[t] || t]), pick.type, 'All types')}
        ${multiField('pickProject', 'Project', projects.map(p => [p.id, p.name]), pick.project, 'All projects')}
        ${field('Assigned', `<select name="pickMine">${opts([['mine', 'Only mine']], pick.mine, 'Mine and nobody’s yet')}</select>`)}
        <div class="actions"><button class="ghost">Show</button></div>
      </form>
      ${pickList.length ? `<ul class="picks">${pickList.map(r => `<li class="${isLate(r.item) ? 'is-late' : ''}">
        <label><input type="checkbox" data-plan="${r.item.id}" data-mine="${r.mine ? 1 : 0}"> <span class="grow"><b>${esc(r.item.title)}</b>
          <small class="muted">${esc(projectName(r.item.projectId))} · ${dateRange(r.item)}</small></span></label>
        <span class="meta">${r.carriedOver ? tag('Carried over', 'warn') : ''}${r.mine ? tag('Yours', 'ok') : tag('Nobody yet', '')}${itemTags(r.item)}</span>
        <span class="nowrap muted">${fmtSpent(r.mySeconds)} of ${fmtEstimate(r.item.estimateMinutes)}</span>
        <a href="#/item/${r.item.id}">Open</a></li>`).join('')}</ul>` : empty('Nothing matches. Clear the filters, or everything open is already on today’s list.')}</section>
    <section class="card" id="last-list"><h2>What you did on ${fmtDate(d.yesterday)}</h2>
      ${last.length ? `<div class="scroll"><table><thead><tr><th>Work</th><th>Project</th><th>Time that day</th><th>Total time</th><th>Estimate</th><th>Where it is now</th></tr></thead><tbody>
        ${last.map(r => `<tr><td><a href="#/item/${r.item.id}">${esc(r.item.title)}</a></td><td>${esc(projectName(r.item.projectId))}</td>
          <td>${fmtSpent(r.daySeconds)}</td><td>${fmtSpent(r.mySeconds)}</td><td>${fmtEstimate(r.item.estimateMinutes)}</td>
          <td>${isResolved(r.item) ? `✓ ${tag(STATUS[r.item.status], 'ok')}` : itemTags(r.item)}</td></tr>`).join('')}
        <tr><th colspan="2">Total</th><th>${fmtSpent(d.yesterdaySeconds)}</th><th colspan="3"></th></tr></tbody></table></div>` : empty('No work was planned or timed that day.')}</section>
    ${collapsible(`Notes on my day (${logs.length})`, logForm(meta.runningItemId || '', presented) + logList(logs), false, 'anything the timer cannot tell')}`;

  bindCommon();
  bindTracker(f);
  paintTracker(f);
  // Today's list is filled from the existing features, bugs, enhancements and tasks below, not by creating new work.
  $$('[data-take]').forEach(b => {
    b.onclick = async () => {
      b.disabled = true;
      try { await api('POST', '/api/my-day/take', { itemId: b.dataset.take }); toast('Taken to test'); await refresh(); }
      catch (err) { b.disabled = false; toast(err.message); }
    };
  });
  const pickOpen = $('#pick-open');
  if (pickOpen) pickOpen.onclick = () => $('#choose-list')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  const pickForm = $('#pick-filter');
  pickForm.onsubmit = e => {
    e.preventDefault();
    const d = readFilterForm(pickForm, ['pickType', 'pickProject']);
    location.hash = filterAddress('day', { ...Object.fromEntries(pq), pickType: d.pickType, pickProject: d.pickProject, pickMine: d.pickMine });
  };
  $$('[data-plan]').forEach(box => {
    box.onchange = async () => {
      box.disabled = true;
      const taken = box.dataset.mine !== '1';
      try { await api('POST', '/api/my-day/plan', { itemId: box.dataset.plan, planned: true }); toast(taken ? 'Added to today and assigned to you' : 'Added to today'); await refresh(); }
      catch (err) { box.checked = false; box.disabled = false; toast(err.message); }
    };
  });
  $$('[data-correct]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('POST', `/api/items/${f.dataset.correct}/timer/correct`, { time: f.elements.time.value }); toast('Time corrected'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  const p = $('#present');
  if (p) p.onclick = async () => {
    try { await api('POST', `/api/day/${today()}/presented`); toast('Day presented'); await refresh(); } catch (err) { toast(err.message); }
  };
}

// ---------- Buttons that work on every page ----------
document.addEventListener('click', async e => {
  const b = e.target.closest?.('[data-act]');
  if (!b) return;
  e.preventDefault();
  const { act, id, to, stage, type, project, parent } = b.dataset;
  const run = async (method, path, body, message) => {
    b.disabled = true;
    try { await api(method, path, body); toast(message); await refresh(); }
    catch (err) { b.disabled = false; toast(err.message); }
  };
  const actions = {
    start: () => run('POST', `/api/items/${id}/timer/start`, undefined, 'Timer started'),
    pause: () => run('POST', `/api/items/${id}/timer/stop`, undefined, 'Timer paused'),
    reencrypt: async () => {
      if (!await askConfirm('Re-encrypt all stored data under the current data key now? Keep this page open until it finishes.', 'Re-encrypt now')) return;
      b.disabled = true;
      try {
        const r = await api('POST', '/api/admin/key-rotation');
        toast(`Re-encrypted ${r.rows} rows under the current key`);
        await refresh();
      } catch (err) { b.disabled = false; toast(err.message); }
    },
    'check-continue': () => run('POST', '/api/timers/check', { continue: true }, 'Timer continues for two more hours'),
    'check-stop': () => run('POST', '/api/timers/check', { continue: false }, 'Timer stopped'),
    'check-mute': () => { setCheckMuted(!checkMuted()); paintRunning(); },
    finish: () => run('POST', `/api/items/${id}/steps`, { kind: 'finished' }, 'Marked as done'),
    unplan: () => run('POST', '/api/my-day/plan', { itemId: id, planned: false }, 'Taken off today'),
    resume: () => run('POST', `/api/items/${id}/hold`, { hold: false }, 'Back in work'),
    move: () => moveDialog(itemById(id), to),
    fail: () => moveDialog(itemById(id), 'in-progress'),
    hold: () => holdDialog(itemById(id)),
    history: () => historyDialog(id, stage),
    'stage-history': () => stageHistoryDialog(project, stage),
    new: () => newItemDialog(type, { projectId: project, parentId: parent, additional: b.dataset.additional === '1' }),
    'view-file': () => viewFile(id, b.dataset.name),
    'remove-file': async () => (await askConfirm('Remove this file?')) && run('DELETE', `/api/attachments/${id}`, undefined, 'File removed'),
  };
  if (actions[act]) await actions[act]();
});

// ---------- Moving work between stages ----------
let stageRules = null;

async function moveDialog(item, to) {
  const from = STAGE_ORDER.indexOf(item.status), target = STAGE_ORDER.indexOf(to);
  if (from === target) return;
  if (to === 'in-progress' && from > target) {
    openModal(`Send back to development: ${item.title}`,
      field('What went wrong?', '<textarea name="note" rows="4" maxlength="2000" data-voice required placeholder="What failed, and what the developer must fix"></textarea>',
        `This starts round ${item.round + 1}. The reason is shown to the developer and kept in the history.`),
      'Send back', async d => api('POST', '/api/items/move', { itemIds: [item.id], to, note: d.note }));
    return;
  }
  if (target !== from + 1) { toast('Work moves one stage at a time, or back to In development.'); return; }
  stageRules ??= await api('GET', '/api/lifecycle');
  const rule = stageRules.stages.find(s => s.key === to);
  openModal(`Move to ${STATUS[to]}: ${item.title}`, `
    <p class="muted">Answer these before it moves.</p>
    ${rule.checklist.map(q => `<label class="check"><input type="checkbox" name="q:${q.key}" required> ${esc(q.text)}</label>`).join('')}
    <label class="check"><input type="checkbox" name="confirm" required> ${esc(stageRules.procedureConfirmation)}</label>`,
    'Move', async d => api('POST', '/api/items/move', {
      itemIds: [item.id], to, confirm: !!d.confirm, answers: Object.fromEntries(rule.checklist.map(q => [q.key, !!d[`q:${q.key}`]])),
    }));
}

function holdDialog(item) {
  openModal(`Keep aside: ${item.title}`,
    field('Why is it being kept aside?', '<textarea name="reason" rows="3" maxlength="2000" data-voice required placeholder="For example, waiting for the client’s answer"></textarea>',
      'It stays on the attention list until someone starts it again.'),
    'Keep aside', async d => api('POST', `/api/items/${item.id}/hold`, { hold: true, reason: d.reason }));
}

// ---------- History ----------
function changeText(c) {
  const day = v => v ? fmtDate(v) : 'none';
  const est = v => v ? fmtMinutes(Number(v)) : 'none';
  switch (c.kind) {
    case 'created': return `Created in ${c.to}`;
    case 'moved': return `Moved from ${c.from} to ${c.to}`;
    case 'sent-back': return `Sent back from ${c.from} to ${c.to}`;
    case 'start-date': return `From date changed: ${day(c.from)} → ${day(c.to)}`;
    case 'due-date': return `To date changed: ${day(c.from)} → ${day(c.to)}`;
    case 'estimate': return `Estimate changed: ${est(c.from)} → ${est(c.to)}`;
    case 'held': return 'Kept aside';
    case 'resumed': return 'Taken up again';
    case 'assigned': return `${c.to} assigned`;
    case 'unassigned': return `${c.to} taken off`;
    case 'file-added': return `File added: ${c.to}`;
    case 'file-removed': return `File removed: ${c.to}`;
    default: return c.kind;
  }
}
const CHANGE_CLASS = { 'sent-back': 'bad', 'start-date': 'warn', 'due-date': 'warn', estimate: 'warn', held: 'warn' };

function infoDialog(title, body) {
  const d = document.createElement('dialog');
  d.className = 'modal';
  d.innerHTML = `<div class="modal-head row between"><h2>${esc(title)}</h2><button type="button" class="icon-btn" aria-label="Close" data-close-dialog>✕</button></div>
    <div class="modal-fields">${body}</div>`;
  document.body.appendChild(d);
  d.addEventListener('click', e => { if (e.target === d || e.target.closest('[data-close-dialog]') || e.target.closest('a')) d.close(); });
  d.addEventListener('close', () => d.remove());
  d.showModal();
  return d;
}

function historyHtml(h, stage) {
  const rows = h.changes.filter(c => !stage || c.stage === stage);
  const entry = (text, at, whoDid, note, cls = '') => `<li class="${cls}"><div class="step"><b>${esc(text)}</b> <span class="muted">${fmtDT(at)}${whoDid ? ` · ${esc(whoDid)}` : ''}</span></div>${note ? `<p class="note">${esc(note)}</p>` : ''}</li>`;
  return `${rows.length ? `<ol class="timeline">${rows.map(c => entry(changeText(c), c.at, c.who, c.note, CHANGE_CLASS[c.kind])).join('')}</ol>` : empty(stage ? 'Nothing was recorded in this stage.' : 'No changes recorded yet.')}
    ${!stage && h.earlier.length ? `<h3>Before detailed history began</h3><ol class="timeline">${h.earlier.map(e => entry(e.what, e.at, e.who, e.note)).join('')}</ol>` : ''}`;
}

async function historyDialog(id, stage) {
  try {
    const h = await api('GET', `/api/items/${id}/history`);
    const s = stage && h.stages.find(x => x.key === stage);
    const title = itemById(id)?.title || 'History';
    infoDialog(s ? `${s.label}: ${title}` : `History: ${title}`,
      `${s ? `<p class="muted">${s.visits ? `Been here ${s.visits} time${s.visits === 1 ? '' : 's'}, ${fmtMinutes(s.minutes)} in all.` : 'It has not reached this stage.'}</p>` : ''}${historyHtml(h, stage)}`);
  } catch (err) { toast(err.message); }
}

async function stageHistoryDialog(project, stage) {
  try {
    const { rows } = await api('GET', `/api/projects/${project}/stage-history?stage=${stage}`);
    infoDialog(`${STATUS[stage]}: what came in and went out`, rows.length ? `<ol class="timeline">${rows.map(r => `<li class="${r.kind === 'sent-back' ? 'bad' : ''}">
      <div class="step"><a href="#/item/${r.itemId}">${esc(r.title)}</a> <span class="muted">${fmtDT(r.at)}${r.who ? ` · ${esc(r.who)}` : ''}</span></div>
      <p class="note">${r.kind === 'created' ? 'Created here' : r.entered ? `Came in from ${esc(r.from)}` : `${r.kind === 'sent-back' ? 'Sent back' : 'Went on'} to ${esc(r.to)}`}${r.note ? `: ${esc(r.note)}` : ''}</p></li>`).join('')}</ol>` : empty('Nothing has moved through this stage yet.'));
  } catch (err) { toast(err.message); }
}

// The stages as a line, with where the item is, how long it spent in each, and a history button on every stage.
function stageStepper(h, item) {
  const at = STAGE_ORDER.indexOf(item.status);
  return `<ol class="lc-track">${h.stages.map((s, n) => `<li class="lc-step ${n < at || isResolved(item) && n === at ? 'done' : n === at ? 'current' : 'todo'}">
    <div class="row between wide"><span class="lc-dot">${n < at ? '✓' : n + 1}</span>${historyButton(item.id, item.title, s.key)}</div>
    <span class="lc-name">${esc(STATUS[s.key])}</span>
    <span class="lc-state">${s.visits ? `${fmtMinutes(s.minutes)}${s.visits > 1 ? ` · ${s.visits} times` : ''}` : n < at ? 'Passed' : 'Not reached'}</span></li>`).join('')}</ol>`;
}

// ---------- Files ----------
const fileSize = n => n < 1024 * 1024 ? `${Math.max(1, Math.round(n / 1024))} KB` : `${(n / 1048576).toFixed(1)} MB`;
const isImage = name => /\.(png|jpe?g|gif|webp)$/i.test(name);
const FILE_ACCEPT = '.png,.jpg,.jpeg,.gif,.webp,.pdf,.txt,.csv,.log,.docx,.xlsx,.pptx';

function filesPanel(files) {
  return `${files.length ? `<ul class="files">${files.map(f => `<li>${icon('clip')}
      <span class="grow"><b>${esc(f.fileName)}</b> <small class="muted">${fileSize(f.size)} · ${esc(f.by)} · ${fmtDT(f.uploadedAt)}</small></span>
      <button type="button" class="link" data-act="view-file" data-id="${f.id}" data-name="${esc(f.fileName)}">${isImage(f.fileName) ? 'View' : 'Download'}</button>
      ${f.canRemove ? `<button type="button" class="link" data-act="remove-file" data-id="${f.id}">Remove</button>` : ''}</li>`).join('')}</ul>` : empty('No files yet.')}
    ${can('work.edit') ? `<form class="row" data-add-files>${field('Add screenshots or documents', `<input type="file" name="files" multiple required accept="${FILE_ACCEPT}">`, `Images, PDF, text, Word, Excel or PowerPoint. ${FILE_LIMIT}`)}
      <button>Attach</button></form>` : ''}`;
}

// The same limits the server applies, checked first so nothing is half sent.
const MAX_FILES = 10, MAX_FILE_MB = 3;
const FILE_LIMIT = `Choose several at once: up to ${MAX_FILES} for each item, ${MAX_FILE_MB} MB each.`;
function checkFiles(files, already = 0) {
  const big = [...files].filter(f => f.size > MAX_FILE_MB * 1024 * 1024).map(f => f.name);
  if (big.length) throw new Error(`Larger than ${MAX_FILE_MB} MB: ${big.join(', ')}`);
  if (already + files.length > MAX_FILES) throw new Error(`An item can have up to ${MAX_FILES} files${already ? `, and this one has ${already}` : ''}.`);
}

async function uploadFiles(itemId, files) {
  for (const file of files) {
    const r = await upload(`/api/items/${itemId}/attachments?name=${encodeURIComponent(file.name)}`, file);
    if (!r.ok) throw new Error(`${file.name}: ${r.data.error || 'could not be attached'}`);
  }
}

function bindFiles(itemId) {
  const f = $('[data-add-files]');
  if (f) f.onsubmit = async e => {
    e.preventDefault();
    const button = f.querySelector('button');
    try { checkFiles(f.elements.files.files, itemById(itemId)?.attachments || 0); } catch (err) { toast(err.message); return; }
    button.disabled = true;
    try { await uploadFiles(itemId, f.elements.files.files); toast('Attached'); }
    catch (err) { toast(err.message); }
    await refresh();
  };
}

async function viewFile(id, name) {
  if (!isImage(name)) {
    try { await download(`/api/attachments/${id}`, name); } catch (err) { toast(err.message); }
    return;
  }
  try {
    const res = await fetch(`/api/attachments/${id}`, { headers: { Authorization: `Bearer ${token}` } });
    if (!res.ok) throw new Error('The file could not be opened.');
    // Read as a data address, because the content policy allows images only from this site or as data.
    const type = `image/${name.split('.').pop().toLowerCase().replace('jpg', 'jpeg')}`;
    const reader = new FileReader();
    reader.onload = () => {
      const d = infoDialog(name, '<img class="preview" alt="">');
      d.classList.add('wide');
      const img = d.querySelector('img');
      img.alt = name;
      img.src = reader.result;
    };
    reader.readAsDataURL(new Blob([await res.arrayBuffer()], { type }));
  } catch (err) { toast(err.message); }
}

// ---------- Adding work: one short form for every type ----------
// Hours on a task need "Set task hours". Hours on a feature or enhancement also come from project managers.
const canSetEstimate = type => can('hours.update') || (['feature', 'enhancement'].includes(type) && can('projects.manage'));

function estimateField(minutes, required, type = 'task') {
  // People who may not set hours see them, but cannot change them.
  const locked = !canSetEstimate(type);
  return field(`Time it will take${required ? '' : ' (optional)'}`, `<span class="estimate">
    <input type="number" name="estH" min="0" max="1000" value="${minutes ? Math.floor(minutes / 60) : ''}" placeholder="0" aria-label="Hours" ${locked ? 'disabled' : ''}> h
    <input type="number" name="estM" min="0" max="59" value="${minutes ? minutes % 60 : ''}" placeholder="0" aria-label="Minutes" ${locked ? 'disabled' : ''}> min</span>`,
    locked ? 'Only the supervisor, or a project manager for features, can set the hours.' : 'The timer counts down from this, and goes negative if the work runs over.');
}
const readEstimate = d => Number(d.estH || 0) * 60 + Number(d.estM || 0);

function newItemDialog(type, { projectId = '', parentId = '', additional = false } = {}) {
  const label = additional ? 'additional feature' : type === 'feature' ? 'feature' : TYPE_LABEL[type].toLowerCase();
  const timed = WORK_TYPES.includes(type);
  const buildsHours = type === 'feature' || type === 'enhancement' || additional;
  const choices = list => list.map(i => [i.id, projectId ? i.title : `${i.title} (${projectName(i.projectId)})`]);
  const here = i => !projectId || i.projectId === projectId;
  const features = items.filter(i => i.type === 'feature');
  const product = projects.find(p => p.id === projectId)?.productId;
  // An additional feature can extend anything already built for the same product, in this project or another.
  const earlier = features.filter(f => here(f) || (product && projects.find(p => p.id === f.projectId)?.productId === product));
  const parentField = {
    bug: () => field('Which feature is it in?', `<select name="parentId" required>${opts(choices(features.filter(here)), parentId, 'Choose the feature')}</select>`, 'Every bug belongs to a feature.'),
    enhancement: () => field('Which feature does it improve?', `<select name="parentId">${opts(choices(features.filter(here)), parentId, 'Not sure yet')}</select>`),
    feature: () => additional
      ? field('Builds on which earlier feature?', `<select name="buildsOnId">${opts(earlier.map(i => [i.id, `${i.title} (${projectName(i.projectId)})`]), parentId, 'None in particular')}</select>`)
      : field('Epic (optional)', `<select name="parentId">${opts(choices(items.filter(i => i.type === 'epic' && here(i))), parentId, 'No epic')}</select>`),
    subtask: () => field('Part of', `<select name="parentId" required>${opts(choices(items.filter(i => SUBTASK_PARENTS.includes(i.type) && here(i))), parentId, 'Choose a feature, bug, task, spike or tech debt')}</select>`),
  }[type];

  const dlg = openModal(`New ${label}`, `
    ${field('Title', `<input name="title" required maxlength="200" placeholder="${esc(ITEM_TEMPLATES[type]?.title ?? (type === 'bug' ? 'What went wrong?' : type === 'announcement' ? 'What is the news?' : 'What needs doing?'))}">`)}
    <div class="grid2">
      ${field('Project', `<select name="projectId" required>${opts(projects.map(p => [p.id, p.name]), projectId, 'Choose a project')}</select>`, PROJECT_ITEM_TYPES.includes(type) ? 'Every task, spike and tech debt item belongs to a project. Leave it in the backlog, or give it a sprint later.' : '')}
      ${parentField ? parentField() : ''}
      ${type === 'bug' ? field('How bad is it?', `<select name="severity" required>${opts(SEVERITY.map(s => [s, s]), '', 'Choose how bad it is')}</select>`) : ''}
    </div>
    <div class="grid2">
      ${field('From date', `<input type="date" name="startDate" value="${today()}" ${timed ? 'required' : ''}>`)}
      ${field('To date', `<input type="date" name="dueDate" value="${timed ? today() : ''}" ${timed ? 'required' : ''}>`)}
      ${estimateField(null, buildsHours, type)}
      ${timed ? field('Who will do it?', assigneeDropdown(['task', 'subtask'].includes(type) ? [me.id] : []), ['task', 'subtask'].includes(type) ? '' : 'Leave it empty to assign it later from the sheet.') : ''}
    </div>
    ${field('Description', `<textarea name="description" required rows="${ITEM_TEMPLATES[type] ? 8 : 3}" maxlength="5000" data-voice>${esc(ITEM_TEMPLATES[type]?.description ?? '')}</textarea>`, 'Every item needs a description.')}
    ${field('Files (optional)', `<input type="file" name="files" multiple accept="${FILE_ACCEPT}">`, `Screenshots or documents. ${FILE_LIMIT}`)}
    ${type === 'task' || type === 'subtask' ? '' : `<details ${REQUIRED_BRIEF[type] ? 'open' : ''}><summary>More details</summary><div class="stack">
      ${field('Priority', `<select name="priority">${opts(PRIORITY.map(p => [p, p]), '', 'Not set')}</select>`)}
      <label class="check"><input type="checkbox" name="requestedByClient"> The client asked for this</label>${briefFields(type)}</div></details>`}`,
    'Create', async (d, form) => {
      if (!String(d.title ?? '').trim()) throw new Error('Give it a title. Every item needs one.');
      if (!String(d.description ?? '').trim()) throw new Error('Describe it. Every item needs a description.');
      if (type === 'bug' && !d.parentId) throw new Error('Choose the feature this bug is in. Every bug belongs to a feature.');
      if (type === 'bug' && !d.severity) throw new Error('Choose how bad the bug is.');
      const missingBrief = (REQUIRED_BRIEF[type] ?? []).find(key => !String(d[key] ?? '').trim());
      if (missingBrief) throw new Error(`Fill in "${BRIEF.find(([key]) => key === missingBrief)[1]}". A ${type} needs it.`);
      if (PROJECT_ITEM_TYPES.includes(type) && !d.projectId) throw new Error('Choose a project. Every task, spike and tech debt item belongs to a project.');
      const canSetHours = canSetEstimate(type);
      if (!canSetHours && (buildsHours || timed)) throw new Error('Only the supervisor can set the hours for this item.');
      const estimateMinutes = canSetHours ? readEstimate(d) : 0;
      // A feature or enhancement adds its build hours to the project's hours, so it must have them.
      if (buildsHours && !estimateMinutes) throw new Error('Enter the hours to build this feature (more than 0).');
      if (timed && !estimateMinutes) throw new Error('Say how long it will take, so the timer has something to count down from.');
      checkFiles(form.elements.files.files);
      const created = await api('POST', '/api/items', {
        type, title: d.title, description: d.description, projectId: d.projectId || null, parentId: d.parentId || null,
        severity: d.severity || null, priority: d.priority || null, startDate: d.startDate || null, dueDate: d.dueDate || null,
        estimateMinutes: estimateMinutes || null, assigneeIds: timed ? checked(form, 'assignees') : [me.id],
        isAdditional: additional, buildsOnId: d.buildsOnId || null, requestedByClient: !!d.requestedByClient,
        ...(['task', 'subtask'].includes(type) ? {} : briefValues(d, type)),
      });
      // The item exists now. A file that is refused must not make the form create it a second time.
      try { await uploadFiles(created.id, form.elements.files.files); }
      catch (err) { toast(`Saved, but a file was not attached. ${err.message}`); }
    }, { novalidate: true });
  // The feature or task list follows the chosen project, so another project's work is not offered.
  const projectPick = $('[name="projectId"]', dlg), parentPick = $('[name="parentId"]', dlg);
  if (projectPick && parentPick && ['bug', 'enhancement', 'subtask'].includes(type)) {
    projectPick.onchange = () => {
      const pid = projectPick.value;
      const pool = type === 'subtask' ? items.filter(i => SUBTASK_PARENTS.includes(i.type)) : features;
      parentPick.innerHTML = opts(pool.filter(i => !pid || i.projectId === pid)
        .map(i => [i.id, pid ? i.title : `${i.title} (${projectName(i.projectId)})`]), '', type === 'subtask' ? 'Choose a feature, bug, task, spike or tech debt' : 'Choose the feature');
    };
  }
}
const newButton = (type, label, attrs = '') => can('work.edit') ? `<button type="button" data-act="new" data-type="${type}" ${attrs}>＋ ${label}</button>` : '';

// ---------- One table for every list of work ----------
function workTable(list, { feature = false, project = true } = {}) {
  if (!list.length) return empty('Nothing here.');
  return `<div class="scroll"><table class="work-table"><thead><tr><th>Work</th>${project ? '<th>Project</th>' : ''}${feature ? '<th>Feature</th>' : ''}<th>Who</th><th>From → to</th><th>Estimate</th><th>Spent</th><th>Time left</th><th>Stage</th><th>Timer</th><th></th></tr></thead><tbody>
    ${list.map(i => {
      const f = feature && itemById(i.parentId);
      return `<tr class="${isLate(i) ? 'is-late' : ''}">
        <td><a href="#/item/${i.id}">${esc(i.title)}</a> ${i.severity ? tag(i.severity, `sev-${i.severity}`) : ''}${i.attachments ? `<span class="muted nowrap" title="${i.attachments} files">${icon('clip')}${i.attachments}</span>` : ''}
          ${i.source !== 'team' ? tag('Client', 'ok') : ''}</td>
        ${project ? `<td>${esc(projectName(i.projectId))}</td>` : ''}
        ${feature ? `<td>${f ? `<a href="#/item/${f.id}">${esc(f.title)}</a>` : '<span class="muted">—</span>'}</td>` : ''}
        <td>${i.assignees.map(a => `<span class="person" title="Assigned by ${esc(a.assignedByName)}">${esc(a.name)}</span>`).join(' ') || '<span class="muted">Nobody yet</span>'}</td>
        <td>${dateRange(i)}</td><td class="nowrap">${fmtEstimate(i.estimateMinutes)}</td><td>${i.spentSeconds || i.running ? spentClock(i) : '—'}</td>
        <td>${i.estimateMinutes ? leftClock(i) : '—'}</td>
        <td><a class="status-link" href="#/item/${i.id}" title="Change the status on the item page">${tag(STATUS[i.status] || i.status, isResolved(i) ? 'ok' : `st-${i.status}`)}</a> ${i.round > 1 ? tag(`Round ${i.round}`, 'warn') : ''} ${i.onHoldSince ? tag('Kept aside', 'warn') : ''}</td>
        <td>${timerButton(i)}</td><td>${historyButton(i.id, i.title)}</td></tr>`;
    }).join('')}</tbody></table></div>`;
}

// ---------- The board ----------
function boardHtml(list, projectId) {
  return `<div class="board">${STAGES.map(([key, label]) => {
    const here = list.filter(i => i.status === key);
    return `<section class="col" data-drop="${key}" aria-label="${label}">
      <header><b>${label}</b> <span class="count">${here.length}</span>
        ${projectId ? iconButton('history', `History of ${label}`, `data-act="stage-history" data-stage="${key}" data-project="${projectId}"`) : ''}</header>
      <div class="col-body">${here.map(i => `<article class="bcard ${isLate(i) ? 'is-late' : ''} ${i.running ? 'running' : ''}" draggable="${can('work.edit')}" data-card="${i.id}">
        <div class="row between wide"><span class="meta">${tag(TYPE_LABEL[i.type] || i.type, `type-${i.type}`)}${i.round > 1 ? tag(`Round ${i.round}`, 'warn') : ''}${i.onHoldSince ? tag('Aside', 'warn') : ''}</span>${historyButton(i.id, i.title)}</div>
        <a href="#/item/${i.id}" draggable="false">${esc(i.title)}</a>
        ${projectId ? '' : `<small class="muted">${esc(projectName(i.projectId))}</small>`}
        <small class="${isLate(i) ? 'late' : 'muted'}">${isResolved(i) && i.fixedAt ? `Finished ${fmtDate(i.fixedAt.slice(0, 10))}` : i.dueDate ? `To ${fmtDate(i.dueDate)}${isLate(i) ? ' · overdue' : ''}` : 'No date'}</small>
        ${i.estimateMinutes ? `<small>Left ${leftClock(i)}</small>` : ''}
        <small class="muted">${i.assignees.map(a => esc(a.name)).join(', ') || 'Nobody yet'}</small>
        <div class="card-actions">${nextButtons(i)}</div></article>`).join('') || '<p class="muted empty">Empty</p>'}</div></section>`;
  }).join('')}</div>`;
}

function bindBoard(root = app) {
  let dragged = null;
  $$('[data-card]', root).forEach(c => {
    c.ondragstart = e => { dragged = c.dataset.card; e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', ''); c.classList.add('dragging'); };
    c.ondragend = () => { dragged = null; c.classList.remove('dragging'); $$('.col.over', root).forEach(x => x.classList.remove('over')); };
  });
  $$('[data-drop]', root).forEach(col => {
    col.ondragover = e => { if (dragged) { e.preventDefault(); col.classList.add('over'); } };
    col.ondragleave = e => { if (!col.contains(e.relatedTarget)) col.classList.remove('over'); };
    col.ondrop = e => {
      e.preventDefault();
      col.classList.remove('over');
      const item = dragged && itemById(dragged);
      if (item) moveDialog(item, col.dataset.drop);
    };
  });
}

async function viewBoard(_, params) {
  const project = params.get('project') || '', person = params.get('person') || '';
  const list = items.filter(i => WORK_TYPES.includes(i.type) && (!project || i.projectId === project) && (!person || i.assignees.some(a => a.userId === person)));
  app.innerHTML = pageHead('Board', 'Every piece of work and the stage it is in. Drag a card to the next stage, or use its button. A failed test sends it back to development.') + `
    <form class="row page-actions" id="board-filter">
      ${field('Project', `<select name="project" class="auto">${opts(projects.map(p => [p.id, p.name]), project, 'All projects')}</select>`)}
      ${field('Person', `<select name="person" class="auto">${opts(teamPeople().map(p => [p.id, p.name]), person, 'Everyone')}</select>`)}
    </form>${boardHtml(list, project)}`;
  const f = $('#board-filter');
  f.onchange = () => {
    const d = Object.fromEntries([...new FormData(f)].filter(([, v]) => v));
    location.hash = `#/board?${new URLSearchParams(d)}`;
  };
  bindBoard();
}

// ---------- Gantt chart ----------
// Project stages, then each feature with the work under it. The bar is the planned from-to span; red is time past the plan.
function ganttChart(list, t) {
  const dated = list.filter(i => (i.startDate || i.dueDate) && i.type !== 'announcement');
  const undated = list.filter(i => !i.startDate && !i.dueDate && WORK_TYPES.includes(i.type));
  const span = i => ({ id: i.id, label: i.title, who: i.assignees.map(a => a.name).join(', '), status: i.status, type: i.type, late: isLate(i), hold: !!i.onHoldSince,
    start: i.startDate || i.dueDate, end: i.dueDate || i.startDate, finished: isResolved(i) && i.fixedAt ? i.fixedAt.slice(0, 10) : null });
  const stages = t.stages.filter(s => s.start || s.end).map(s => ({
    label: s.name, who: '', type: 'stage', status: s.status === 'completed' ? 'done' : s.status === 'in-progress' ? 'in-progress' : 'open',
    start: s.start || s.end, end: s.end || s.start, late: s.status !== 'completed' && !!s.end && s.end < today() }));
  const tops = dated.filter(i => !i.parentId || !dated.some(p => p.id === i.parentId));
  const byDate = (a, b) => (a.startDate || a.dueDate).localeCompare(b.startDate || b.dueDate);
  const rows = [];
  const add = (i, depth) => { rows.push({ ...span(i), depth }); dated.filter(c => c.parentId === i.id).sort(byDate).forEach(c => add(c, depth + 1)); };
  tops.sort(byDate).forEach(i => add(i, 0));
  const missing = undated.length ? `<details><summary>${undated.length} without dates, so not on the chart</summary><ul class="plain">${undated.map(i => `<li><a href="#/item/${i.id}">${esc(i.title)}</a></li>`).join('')}</ul></details>` : '';
  if (!rows.length && !stages.length) return empty('Give the work from and to dates to see the chart.') + missing;

  const all = [...stages, ...rows];
  const points = all.flatMap(r => [r.start, r.end, r.finished]).concat(t.project.deadline, today()).filter(Boolean).sort();
  const min = dayAfter(points[0], -2), max = dayAfter(points[points.length - 1], 3);
  const total = daysBetween(min, max);
  const pos = d => (100 * daysBetween(min, d) / total).toFixed(2);
  const width = (a, b) => Math.max(0.6, 100 * (daysBetween(a, b) + 1) / total).toFixed(2);
  // Monday marks while they fit, then the first of each month.
  const ticks = [];
  for (let d = min; d <= max; d = dayAfter(d, 1)) {
    const at = new Date(`${d}T00:00:00`);
    if (total <= 100 ? at.getDay() === 1 : at.getDate() === 1) ticks.push([d, at.toLocaleDateString([], total <= 100 ? { day: 'numeric', month: 'short' } : { month: 'short', year: '2-digit' })]);
  }
  const line = (d, cls, label) => `<i class="g-line ${cls}" data-left="${pos(d)}" title="${label}"></i>`;
  const marks = line(today(), 'today', 'Today') + (t.project.deadline ? line(t.project.deadline, 'deadline', `Deadline ${fmtDate(t.project.deadline)}`) : '');
  const row = r => {
    // Red runs from the planned end to today, or to the day it was really finished.
    const ranOver = r.late ? today() : r.finished && r.finished > r.end ? r.finished : null;
    return `<div class="g-row"><div class="g-name depth-${Math.min(r.depth || 0, 2)}">
        ${r.id ? `<a href="#/item/${r.id}">${esc(r.label)}</a>` : `<b>${esc(r.label)}</b>`}
        <small class="muted">${r.type === 'stage' ? 'Project stage' : `${TYPE_LABEL[r.type]} · ${esc(r.who) || 'Nobody yet'}`}</small></div>
      <div class="g-track">${marks}
        <span class="g-bar st-${r.status} ${r.type === 'stage' ? 'is-stage' : ''} ${r.hold ? 'hold' : ''}" data-left="${pos(r.start)}" data-w="${width(r.start, r.end)}" title="${esc(r.label)}: ${fmtDate(r.start)} to ${fmtDate(r.end)} · ${STATUS[r.status]}${r.who ? ` · ${esc(r.who)}` : ''}"></span>
        ${ranOver ? `<span class="g-bar ran-over" data-left="${pos(dayAfter(r.end, 1))}" data-w="${width(dayAfter(r.end, 1), ranOver)}" title="Past the plan by ${daysBetween(r.end, ranOver)} days"></span>` : ''}</div>
      <div class="g-state">${tag(r.type === 'stage' ? { open: 'Not started', 'in-progress': 'In progress', done: 'Completed' }[r.status] : STATUS[r.status], ['fixed', 'done'].includes(r.status) ? 'ok' : `st-${r.status}`)}</div></div>`;
  };
  // Today and the deadline are named on their own row under the dates, so they never sit on top of a date label.
  // Near the right edge the label is drawn to the left of its line, so it stays inside the chart.
  const markLabel = (d, cls, text) => `<span class="g-mark ${cls} ${Number(pos(d)) > 80 ? 'end' : ''}" data-left="${pos(d)}">${esc(text)}</span>`;
  const markRow = `<div class="g-row g-marks"><div class="g-name"></div><div class="g-track">${markLabel(today(), 'today', 'Today')}${t.project.deadline ? markLabel(t.project.deadline, 'deadline', `Deadline ${fmtDate(t.project.deadline)}`) : ''}</div><div class="g-state"></div></div>`;
  return `<div class="legend">${STAGES.map(([k, l]) => `<span><i class="swatch st-${k}"></i>${l}</span>`).join('')}<span><i class="swatch ran-over"></i>Past the plan</span>
      <span><i class="swatch line today"></i>Today</span>${t.project.deadline ? `<span><i class="swatch line deadline"></i>Deadline ${fmtDate(t.project.deadline)}</span>` : ''}</div>
    <div class="gantt2"><div class="g-inner"><div class="g-row g-head"><div class="g-name">Work and who does it</div><div class="g-track">${ticks.map(([d, l]) => `<span class="g-tick" data-left="${pos(d)}">${esc(l)}</span>`).join('')}</div><div class="g-state">Stage</div></div>
      ${markRow}
      ${all.map(row).join('')}</div></div>${missing}`;
}

// ---------- A project's features: what the product does, and what was added afterwards ----------
function featuresTab(id, productId, summary, editable) {
  const mine = items.filter(i => i.projectId === id && i.type === 'feature');
  const progress = new Map(summary.features.map(f => [f.id, f]));
  const siblings = productId ? projects.filter(p => p.id !== id && p.productId === productId).map(p => p.id) : [];
  const elsewhere = items.filter(i => i.type === 'feature' && siblings.includes(i.projectId));
  const table = (list, extra) => list.length ? `<div class="scroll"><table><thead><tr><th>Feature</th>${extra ? '<th>Builds on</th>' : ''}<th>Who</th><th>From → to</th><th>Estimate</th><th>Spent</th><th>Bugs open</th><th>Enhancements</th><th>Stage</th><th></th></tr></thead><tbody>
    ${list.map(f => {
      const s = progress.get(f.id), base = itemById(f.buildsOnId);
      return `<tr class="${isLate(f) ? 'is-late' : ''}"><td><a href="#/item/${f.id}"><b>${esc(f.title)}</b></a> ${f.source !== 'team' ? tag('Client request', 'ok') : ''}</td>
        ${extra ? `<td>${base ? `<a href="#/item/${base.id}">${esc(base.title)}</a>` : '<span class="muted">—</span>'}</td>` : ''}
        <td>${f.assignees.map(a => `<span class="person">${esc(a.name)}</span>`).join(' ') || '<span class="muted">Nobody yet</span>'}</td><td>${dateRange(f)}</td>
        <td>${fmtEstimate(f.estimateMinutes)}</td><td>${fmtSpent(f.spentSeconds)}</td><td>${s ? `${s.bugsOpen} of ${s.bugs}` : '—'}</td><td>${s ? s.enhancements : '—'}</td>
        <td>${tag(STATUS[f.status], isResolved(f) ? 'ok' : `st-${f.status}`)}</td><td>${historyButton(f.id, f.title)}</td></tr>`;
    }).join('')}</tbody></table></div>` : '';
  const base = mine.filter(f => !f.isAdditional), added = mine.filter(f => f.isAdditional);
  return `${editable ? `<div class="actions page-actions">${newButton('feature', 'Product feature', `data-project="${id}"`)}
      <button type="button" class="ghost" data-act="new" data-type="feature" data-additional="1" data-project="${id}">＋ Additional feature</button></div>` : ''}
    ${card(`Product features (${base.length})`, table(base) || empty('No features yet. Every project starts with the features of its product.'))}
    ${card(`Additional features (${added.length})`, table(added, true) || empty('Nothing added yet. Features added later are listed here, with the feature they build on.'))}
    ${elsewhere.length ? collapsible(`Already in this product, from other projects (${elsewhere.length})`, workTable(elsewhere), false) : ''}
    ${collapsible('Epics, features and subtasks as a tree', hierarchyBlock(items.filter(i => i.projectId === id)), false)}`;
}

function changesTab(id) {
  const of = type => items.filter(i => i.projectId === id && i.type === type);
  const block = (type, title, label) => `<section class="card"><div class="row between"><h2>${title} (${of(type).length})</h2>${newButton(type, label, `class="small" data-project="${id}"`)}</div>
    ${workTable(of(type), { feature: ['bug', 'enhancement'].includes(type), project: false })}</section>`;
  // The backlog: open work on this project that is not in a sprint yet. Items added here start in the backlog.
  // Bugs sit under their feature, so they are not listed here, the same as the server's backlog.
  const backlog = items.filter(i => i.projectId === id && !i.sprintId && i.type !== 'bug' && WORK_TYPES.includes(i.type) && !isResolved(i));
  const backlogCard = `<section class="card"><div class="row between"><h2>Backlog (${backlog.length})</h2>
      <div class="actions">${newButton('task', 'Backlog task', `class="small" data-project="${id}"`)}${newButton('spike', 'Spike', `class="small ghost" data-project="${id}"`)}${newButton('tech_debt', 'Tech debt', `class="small ghost" data-project="${id}"`)}</div></div>
    <p class="muted">Work not yet in a sprint. Choose a sprint on a row to add it, or leave it in the backlog.</p>
    ${backlog.length ? `<div class="scroll"><table class="work-table"><thead><tr><th>Work</th><th>Type</th><th>Estimate</th><th>Add to sprint</th></tr></thead><tbody>
      ${backlog.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${esc(TYPE_LABEL[i.type] || i.type)}</td><td>${fmtEstimate(i.estimateMinutes)}</td>
        <td><select data-to-sprint="${i.id}" aria-label="Sprint for ${esc(i.title)}">${sprintOptions(id)}</select></td></tr>`).join('')}</tbody></table></div>`
      : empty('The backlog is empty. Every item here is in a sprint.')}</section>`;
  return backlogCard + block('bug', 'Bugs and errors', 'Bug') + block('enhancement', 'Enhancements', 'Enhancement') + block('task', 'Tasks', 'Task')
    + block('spike', 'Spikes', 'Spike') + block('tech_debt', 'Tech debt', 'Tech debt') + block('announcement', 'Announcements', 'Announcement');
}

// ---------- Tabs inside a page ----------
// Every panel is on the page, so forms keep what was typed. The open tab is in the address, so a refresh keeps it.
function tabbed(tabs, open) {
  const current = tabs.some(t => t[0] === open) ? open : tabs[0][0];
  return `<div class="tabs" role="tablist">${tabs.map(([k, l]) => `<a href="#" role="tab" data-tab="${k}" aria-selected="${k === current}" class="${k === current ? 'on' : ''}">${esc(l)}</a>`).join('')}</div>
    ${tabs.map(([k, , body]) => `<div data-panel="${k}" role="tabpanel" ${k === current ? '' : 'hidden'}>${body}</div>`).join('')}`;
}

document.addEventListener('click', e => {
  const t = e.target.closest?.('[data-tab]');
  if (!t) return;
  e.preventDefault();
  openTab(t.dataset.tab);
});

function openTab(key) {
  $$('[data-tab]').forEach(x => { x.classList.toggle('on', x.dataset.tab === key); x.setAttribute('aria-selected', x.dataset.tab === key); });
  $$('[data-panel]').forEach(x => { x.hidden = x.dataset.panel !== key; });
  history.replaceState(null, '', `${location.hash.split('?')[0]}?tab=${key}`);
  document.dispatchEvent(new CustomEvent('routechange'));
}

// ---------- Time and efficiency, for leads and management ----------
async function viewTime(_, params) {
  const f = { from: params.get('from') || dayAfter(today(), -6), to: params.get('to') || today(), person: params.get('person') || '',
    project: params.get('project') || '', type: params.get('type') || '', stage: params.get('stage') || '' };
  const r = await api('GET', `/api/reports/time?${new URLSearchParams({ from: f.from, to: f.to })}`);
  // Person filters the rows. Project, type and stage filter the work inside each row, and the row totals are worked out again from what is left.
  const people = listOf(f.person), projectIds = listOf(f.project), types = listOf(f.type), stages = listOf(f.stage);
  const itemFilter = projectIds.length || types.length || stages.length;
  const itemOk = i => (!projectIds.length || projectIds.includes(i.projectId)) && (!types.length || types.includes(i.type)) && (!stages.length || stages.includes(i.status));
  const rows = r.rows.filter(p => !people.length || people.includes(p.userId)).map(p => {
    if (!itemFilter) return p;
    const kept = p.items.filter(itemOk);
    return { ...p, items: kept, seconds: kept.reduce((s, i) => s + i.periodSeconds, 0), worked: kept.length,
      finished: kept.filter(isResolved).length, overEstimate: kept.filter(i => i.remainingSeconds != null && i.remainingSeconds < 0).length,
      estimatedSeconds: 0, takenSeconds: 0, efficiencyPct: null, now: p.now && kept.some(i => i.id === p.now.id) ? p.now : null };
  }).filter(p => !itemFilter || p.items.length);
  const sum = k => rows.reduce((s, p) => s + p[k], 0);
  const avg = r.average, pts = p => p.efficiencyPct == null || avg.efficiencyPct == null ? '' : ` <small class="${p.efficiencyPct >= avg.efficiencyPct ? 'good' : 'late'}">${p.efficiencyPct - avg.efficiencyPct >= 0 ? '+' : ''}${p.efficiencyPct - avg.efficiencyPct} pts vs team</small>`;
  const estimated = sum('estimatedSeconds'), taken = sum('takenSeconds');
  const eff = (pct) => pct == null ? '<span class="muted">—</span>' : `<b class="${pct < 80 ? 'late' : ''}">${pct}%</b>`;
  const kpi = (v, l) => `<div class="kpi"><b>${v}</b><span>${esc(l)}</span></div>`;
  const working = rows.filter(p => p.now);
  const personOptions = r.rows.map(p => [p.userId, p.name]);
  app.innerHTML = pageHead('Time and efficiency', 'Time recorded by the timers, against the time each piece of work was expected to take.') + `
    <section class="card"><form class="sheet-filter" id="time-filter">
        ${field('From', `<input type="date" name="from" value="${r.from}" required>`)}${field('To', `<input type="date" name="to" value="${r.to}" required>`)}
        ${r.canCompare ? multiField('person', 'Person', personOptions, f.person, 'Everyone') : ''}
        ${multiField('project', 'Project', projects.map(p => [p.id, p.name]), f.project, 'All projects')}
        ${multiField('type', 'Type', WORK_TYPES.map(t => [t, TYPE_LABEL[t]]), f.type, 'All types')}
        ${multiField('stage', 'Stage', STAGES, f.stage, 'All stages')}
        <div class="actions"><button>Show</button></div></form>
      <div class="kpis">${kpi(fmtSpent(sum('seconds')), 'Time recorded')}${kpi(working.length, 'Working right now')}${kpi(sum('finished'), 'Items finished')}
        ${kpi(sum('overEstimate'), 'Items over estimate')}${kpi(taken ? `${Math.round(100 * estimated / taken)}%` : '—', 'Efficiency')}</div>
      <p class="muted">Efficiency is the estimated time as a share of the time taken, on finished work that had an estimate. 100% is on estimate; below 100% took longer.
        It depends on fair estimates, so use it to start a conversation and not as a score on its own.</p></section>
    ${card(`Working right now (${working.length})`, working.length ? `<ul class="plain">${working.map(p => `<li><b>${esc(p.name)}</b>: <a href="#/item/${p.now.id}">${esc(p.now.title)}</a></li>`).join('')}</ul>` : empty('No timers are running.'))}
    ${card('Team average', `<p class="muted">The average of the ${avg.people} people who logged time in this period. Your own figures are compared with it.</p>
      <div class="kpis">${kpi(fmtSpent(avg.seconds), 'Average time recorded')}${kpi(avg.finished.toFixed(1), 'Average items finished')}
        ${kpi(avg.overEstimate.toFixed(1), 'Average items over estimate')}${kpi(avg.efficiencyPct == null ? '—' : `${avg.efficiencyPct}%`, 'Team efficiency')}</div>`)}
    ${card(r.canCompare ? 'Person by person' : 'My time', `${rows.map(p => `<details class="task-report" ${!r.canCompare ? 'open' : ''}><summary><span><b>${esc(p.name)}</b> ${p.now ? tag('working', 'ok') : ''}</span>
        <span class="time-line"><span>${fmtSpent(p.seconds)}</span><span>${p.worked} worked on</span><span>${p.finished} finished</span>
          <span class="${p.overEstimate ? 'late' : ''}">${p.overEstimate} over estimate</span><span>Efficiency ${eff(p.efficiencyPct)}${pts(p)}</span></span></summary>
      <div class="section-body">${p.items.length ? `<div class="scroll"><table><thead><tr><th>Work</th><th>Project</th><th>In this period</th><th>Total, everyone</th><th>Estimate</th><th>Time left</th><th>Stage</th></tr></thead><tbody>
        ${p.items.map(i => `<tr><td><a href="#/item/${i.id}">${esc(i.title)}</a></td><td>${esc(i.project)}</td><td>${fmtSpent(i.periodSeconds)}</td><td>${fmtSpent(i.totalSeconds)}</td><td>${fmtEstimate(i.estimateMinutes)}</td>
          <td>${i.remainingSeconds == null ? '—' : clock(i.remainingSeconds, 0, true)}</td><td>${tag(STATUS[i.status], isResolved(i) ? 'ok' : `st-${i.status}`)}</td></tr>`).join('')}</tbody></table></div>` : empty('No time recorded in this period.')}</div></details>`).join('') || empty('Nobody to show.')}`)}`;
  const form = $('#time-filter');
  form.onsubmit = e => { e.preventDefault(); const d = readFilterForm(form, ['person', 'project', 'type', 'stage']); location.hash = filterAddress('time', d); };
}
