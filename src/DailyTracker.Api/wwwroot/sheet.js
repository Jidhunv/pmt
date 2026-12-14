// The sheet: every feature, bug, enhancement and announcement in one list that can be filtered and assigned from.
// Every filter takes several choices. The filters live in the address, so a filtered list can be bookmarked or sent on.

const SHEET_TYPES = [['feature', 'Features'], ['bug', 'Bugs'], ['enhancement', 'Enhancements'], ['announcement', 'Announcements'], ['epic', 'Epics']];
const SHEET_DATES = [['overdue', 'Overdue'], ['today', 'Today'], ['week', 'Next 7 days'], ['month', 'Next 30 days'], ['past', 'Last 30 days'], ['range', 'Choose dates…']];
// The stages work goes through, plus the two states that sit beside them.
const SHEET_STAGES = [...STAGES, ['rework', 'Sent back after testing'], ['aside', 'Kept aside']];

// The local calendar day of a moment in time.
const dayOf = iso => { const d = new Date(iso); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const clientsOf = i => projects.find(p => p.id === i.projectId)?.clients || [];

// ---------- Multi-select filters ----------

// A filter value as a list: arrays stay as they are, a comma-separated address value is split.
const listOf = v => (Array.isArray(v) ? v : String(v ?? '').split(',')).map(s => s.trim()).filter(Boolean);

// A filter with several choices: tick boxes behind a button. `selected` is a list or a comma-separated value.
function multiField(name, label, options, selected, placeholder = 'All') {
  const chosen = listOf(selected);
  const names = options.filter(([v]) => chosen.includes(v)).map(([, l]) => l);
  const summary = !chosen.length ? placeholder : names.length === 1 ? names[0] : `${chosen.length} chosen`;
  return `<div class="field multi-filter"><span class="lbl">${esc(label)}</span>
    <details><summary>${esc(summary)}</summary>
      <div class="multi-list">${options.map(([v, l]) => `<label><input type="checkbox" name="${esc(name)}" value="${esc(v)}" ${chosen.includes(String(v)) ? 'checked' : ''}> ${esc(l)}</label>`).join('') || '<span class="muted">Nothing to choose</span>'}</div>
    </details></div>`;
}

// Dropdown filters close when you click anywhere else, or press Escape, so only one is open at a time.
document.addEventListener('click', e => {
  document.querySelectorAll('.multi-filter details[open]').forEach(d => { if (!d.contains(e.target)) d.open = false; });
});
document.addEventListener('keydown', e => {
  if (e.key === 'Escape') document.querySelectorAll('.multi-filter details[open]').forEach(d => { d.open = false; });
});

// Reads a filter form. Names listed in `multi` come back as comma-separated lists (empty when none is ticked).
function readFilterForm(form, multi = []) {
  const d = {};
  for (const el of form.elements) if (el.name && !multi.includes(el.name)) d[el.name] = el.value;
  for (const name of multi) d[name] = [...form.querySelectorAll(`input[name="${name}"]:checked`)].map(x => x.value).join(',');
  return d;
}

// The address for a filter set. Empty values and the default "which date" are left out.
const filterAddress = (base, f) => `#/${base}?${new URLSearchParams(Object.entries(f)
  .map(([k, v]) => [k, Array.isArray(v) ? v.join(',') : String(v ?? '')])
  .filter(([k, v]) => v && !(k === 'by' && v === 'planned')))}`;

// The date window for one choice ("today", "range", and so on).
function windowOf(w, f) {
  const t = today();
  return { today: [t, t], week: [t, dayAfter(t, 6)], month: [t, dayAfter(t, 29)], past: [dayAfter(t, -29), t], range: [f.from || '0000-01-01', f.to || '9999-12-31'] }[w];
}

// Does this work match the filters? Any of the chosen clients, projects, people, types or date windows will do.
function sheetMatch(i, f) {
  const clients = listOf(f.client), projectIds = listOf(f.project), people = listOf(f.person), whens = listOf(f.when);
  if (clients.length && !clientsOf(i).some(c => clients.includes(c.id))) return false;
  if (projectIds.length && !projectIds.includes(i.projectId)) return false;
  if (people.length) {
    const nobody = people.includes('none') && !i.assignees.length;
    const someone = people.some(p => p !== 'none' && i.assignees.some(a => a.userId === p));
    if (!nobody && !someone) return false;
  }
  if (f.q && !`${i.title} ${i.description}`.toLowerCase().includes(f.q.toLowerCase())) return false;
  if (!whens.length) return true;
  return whens.some(w => {
    if (w === 'overdue') return isLate(i);
    const [from, to] = windowOf(w, f);
    const within = iso => !!iso && dayOf(iso) >= from && dayOf(iso) <= to;
    if (f.by === 'raised') return within(i.createdAt);
    if (f.by === 'finished') return isResolved(i) && within(i.fixedAt);
    // Planned: any overlap between the window and the work's own from and to dates.
    const start = i.startDate || i.dueDate, end = i.dueDate || i.startDate;
    return !!start && start <= to && end >= from;
  });
}

// Stage choices. With none ticked, the list shows what is not finished yet (`openByDefault`), or everything.
function stageMatch(i, f, openByDefault) {
  const stages = listOf(f.stage);
  if (!stages.length) return openByDefault ? !isResolved(i) : true;
  return stages.some(s => s === 'rework' ? !isResolved(i) && i.round > 1 : s === 'aside' ? !!i.onHoldSince : i.status === s);
}

// The filter form shared by the sheet and Tasks. `types` are the work types offered; `clearHref` clears every filter.
function sheetFilterForm(f, types, clearHref, stageHint) {
  const clients = [...new Map(projects.flatMap(p => p.clients || []).map(c => [c.id, c.name]))].sort((a, b) => a[1].localeCompare(b[1]));
  const clientIds = listOf(f.client);
  const projectChoices = projects.filter(p => !clientIds.length || (p.clients || []).some(c => clientIds.includes(c.id))).map(p => [p.id, p.name]);
  const whens = listOf(f.when);
  const filtered = ['client', 'project', 'person', 'type', 'stage', 'when', 'q'].some(k => listOf(f[k]).length || f[k]);
  return `<form id="sheet-filter" class="sheet-filter card">
    ${f.view ? `<input type="hidden" name="view" value="${esc(f.view)}">` : ''}
    ${multiField('client', 'Client', clients, f.client, 'All clients')}
    ${multiField('project', 'Project', projectChoices, f.project, 'All projects')}
    ${multiField('person', 'Assigned to', [['none', 'Nobody yet'], ...teamPeople().map(p => [p.id, p.name])], f.person, 'Everyone')}
    ${multiField('type', 'Type', types, f.type, stageHint.types)}
    ${multiField('stage', 'Stage', SHEET_STAGES, f.stage, stageHint.stage)}
    ${multiField('when', 'Dates', SHEET_DATES, f.when, 'Any date')}
    ${whens.some(w => w !== 'overdue') ? field('Which date', `<select name="by">${opts([['planned', 'Planned from–to'], ['raised', 'Raised on'], ['finished', 'Finished on']], f.by)}</select>`) : ''}
    ${whens.includes('range') ? field('From', `<input type="date" name="from" value="${esc(f.from)}">`) + field('To', `<input type="date" name="to" value="${esc(f.to)}">`, 'For one day, use the same date twice.') : ''}
    ${field('Words', `<input type="search" name="q" maxlength="100" value="${esc(f.q)}" placeholder="Search the title and details">`)}
    <div class="actions"><button>Show</button>${filtered ? `<a class="clear" href="${esc(clearHref)}">Clear filters</a>` : ''}</div>
  </form>`;
}

async function viewWork(_, params) {
  const f = { client: '', project: '', person: '', type: '', stage: '', when: '', by: 'planned', from: '', to: '', q: '', view: '', ...Object.fromEntries(params) };
  // A link such as #/work?show=bugs opens that list. Older links said "stories", which are features now.
  const SHOW_TYPE = { stories: 'feature', features: 'feature', bugs: 'bug', epics: 'epic', enhancements: 'enhancement', announcements: 'announcement' };
  if (!f.type && SHOW_TYPE[params.get('show')]) f.type = SHOW_TYPE[params.get('show')];
  const kanban = f.view === 'kanban';
  const types = listOf(f.type);
  const epicsOnly = types.length === 1 && types[0] === 'epic';
  const sheetTypes = types.length ? types : SHEET_TYPES.map(([t]) => t).filter(t => t !== 'epic');
  const matching = items.filter(i => sheetMatch(i, f) && sheetTypes.includes(i.type));
  const rows = epicsOnly ? [] : matching.filter(i => stageMatch(i, f, !kanban))
    .sort((a, b) => isLate(b) - isLate(a) || (a.dueDate || '9999').localeCompare(b.dueDate || '9999') || a.title.localeCompare(b.title));

  const address = change => filterAddress('work', { ...f, ...change });
  const pending = items.filter(i => sheetTypes.includes(i.type) && sheetMatch(i, { ...f, stage: '', person: '', when: '' }) && !isResolved(i));
  const tiles = [
    ['Pending', pending.length, { stage: '' }, !listOf(f.stage).length && !listOf(f.person).length && !listOf(f.when).length],
    ['Nobody assigned', pending.filter(i => !i.assignees.length).length, { person: 'none' }, listOf(f.person).includes('none')],
    ['Overdue', pending.filter(isLate).length, { when: 'overdue' }, listOf(f.when).includes('overdue'), true],
    ['In development', pending.filter(i => i.status === 'in-progress').length, { stage: 'in-progress' }, listOf(f.stage).includes('in-progress')],
    ['Sandbox', pending.filter(i => i.status === 'ready-for-test').length, { stage: 'ready-for-test' }, listOf(f.stage).includes('ready-for-test')],
    ['Testing', pending.filter(i => i.status === 'in-test').length, { stage: 'in-test' }, listOf(f.stage).includes('in-test')],
  ];

  const body = epicsOnly ? card('Epics', epicRows(matching.filter(i => i.type === 'epic'), items.filter(i => i.type === 'feature')))
    : kanban ? `<section class="card"><div class="row between"><h2>Kanban (${rows.length})</h2></div>${kanbanBoard(rows)}</section>`
    : `<section class="card"><div class="row between"><h2>${listOf(f.stage).length ? 'Chosen stages' : 'Not finished'} (${rows.length})</h2><div id="sheet-picked" class="row" hidden><b></b>
        <button type="button" class="small" data-assign-picked>Assign them</button></div></div>${sheetTable(rows, types.length !== 1)}</section>`;

  app.innerHTML = pageHead('Work', 'Features, bugs, enhancements, announcements, spikes and tech debt. Filter to what you want to see, and assign work straight from the sheet.') + `
    <div class="actions page-actions">${newButton('feature', 'Feature', 'class="small"')}${newButton('bug', 'Bug', 'class="small ghost"')}${newButton('enhancement', 'Enhancement', 'class="small ghost"')}${newButton('announcement', 'Announcement', 'class="small ghost"')}${newButton('epic', 'Epic', 'class="small ghost"')}${newButton('spike', 'Spike', 'class="small ghost"')}${newButton('tech_debt', 'Tech debt', 'class="small ghost"')}${can('work.edit') ? '<button type="button" class="small ghost" data-act="new" data-type="feature" data-additional="1">＋ Additional feature</button>' : ''}</div>
    <div class="tabs view-switch" role="group" aria-label="Choose a view">${[['', 'List'], ['kanban', 'Kanban']].map(([v, l]) => `<a href="${esc(address({ view: v }))}" class="${v === (kanban ? 'kanban' : '') ? 'on' : ''}" ${v === (kanban ? 'kanban' : '') ? 'aria-current="true"' : ''}>${l}</a>`).join('')}</div>
    ${sheetFilterForm({ ...f, view: kanban ? 'kanban' : '' }, SHEET_TYPES, kanban ? '#/work?view=kanban' : '#/work', { types: 'Features, bugs, enhancements and announcements', stage: 'Not finished' })}
    <div class="kpis sheet-tiles">${tiles.map(([l, n, change, on, bad]) => `<a class="kpi ${on ? 'on' : ''} ${bad && n ? 'bad' : ''}" href="${esc(address(change))}"><b>${n}</b><span>${l}</span></a>`).join('')}</div>
    ${body}
    ${can('work.edit') ? collapsible('Import a file', importPanel(), false, 'CSV or Excel: many items at once') : ''}`;

  bindCommon();
  bindImport();
  bindSheet(address);
}

function sheetTable(list, showType) {
  if (!list.length) return empty('Nothing matches these filters.');
  const assign = can('work.edit') && can('tasks.assign');
  return `<div class="scroll"><table class="work-table"><thead><tr>${assign ? '<th><input type="checkbox" data-pick-all aria-label="Tick every row"></th>' : ''}
    <th>Work</th><th>Client and project</th><th>Assigned to</th><th>From → to</th><th>Time left</th><th>Stage</th><th>Timer</th><th></th></tr></thead><tbody>
    ${list.map(i => `<tr class="${isLate(i) ? 'is-late' : ''}">
      ${assign ? `<td><input type="checkbox" data-pick="${i.id}" aria-label="Tick ${esc(i.title)}"></td>` : ''}
      <td><a href="#/item/${i.id}"><b>${esc(i.title)}</b></a>${i.type === 'feature' ? `<br><small class="muted">${(() => { const e = items.find(x => x.id === i.parentId && x.type === 'epic'); return e ? `Epic: ${esc(e.title)}` : 'No epic'; })()}</small>` : ''}<div class="meta">${showType ? tag(TYPE_LABEL[i.type], `type-${i.type}`) : ''}${i.severity ? tag(i.severity, `sev-${i.severity}`) : ''}${i.isAdditional ? tag('Additional') : ''}${i.source !== 'team' ? tag('From client', 'ok') : ''}
        ${i.attachments ? `<span class="muted nowrap" title="${i.attachments} ${i.attachments === 1 ? 'file' : 'files'}">${icon('clip')}${i.attachments}</span>` : ''}</div></td>
      <td>${clientsOf(i).map(c => esc(c.name)).join(', ') || '<span class="muted">No client</span>'}<br><small class="muted">${esc(projectName(i.projectId))}</small></td>
      <td><div class="meta">${i.assignees.map(a => `<span class="person" title="Assigned by ${esc(a.assignedByName)}">${esc(a.name)}</span>`).join('')}
        ${assign ? `<button type="button" class="small ${i.assignees.length ? 'link' : 'ghost'}" data-assign-one="${i.id}">${i.assignees.length ? 'Change' : 'Assign'}</button>` : i.assignees.length ? '' : '<span class="muted">Nobody yet</span>'}</div></td>
      <td>${dateRange(i)}</td><td>${i.estimateMinutes ? leftClock(i) : '—'}</td>
      <td><div class="meta"><a class="status-link" href="#/item/${i.id}" title="Change the status on the item page">${tag(STATUS[i.status] || i.status, isResolved(i) ? 'ok' : `st-${i.status}`)}</a>${i.round > 1 ? tag(`Round ${i.round}`, 'warn') : ''}${i.onHoldSince ? tag('Kept aside', 'warn') : ''}</div></td>
      <td>${timerButton(i)}</td><td>${historyButton(i.id, i.title)}</td></tr>`).join('')}</tbody></table></div>`;
}

// Start or pause the timer on an item. Only the person it is assigned to can run it, and only while it is not finished.
// One timer runs at a time for each person, so starting one here pauses the one that was running.
function timerButton(i) {
  if (!can('log.work') || isResolved(i) || !i.assignees.some(a => a.userId === me.id)) return '';
  const label = esc(i.title);
  return meta?.runningItemId === i.id
    ? `<button type="button" class="small" data-act="pause" data-id="${i.id}" aria-label="Pause the timer on ${label}">Pause</button>`
    : `<button type="button" class="small ghost" data-act="start" data-id="${i.id}" aria-label="Start the timer on ${label}">Start</button>`;
}

// The Kanban view: one column for each stage. Work that is kept aside or sent back gets a column of its own.
function kanbanBoard(rows) {
  const column = i => (i.onHoldSince ? 'aside' : !isResolved(i) && i.round > 1 ? 'rework' : i.status);
  const extra = [['rework', 'Sent back after testing'], ['aside', 'Kept aside']].filter(([k]) => rows.some(i => column(i) === k));
  const cols = [...STAGES, ...extra];
  return `<div class="k-board">${cols.map(([k, l]) => {
    const list = rows.filter(i => column(i) === k);
    return `<section class="k-col" aria-label="${esc(l)}, ${list.length} items"><header><b>${esc(l)}</b><span class="k-count">${list.length}</span></header>
      ${list.map(kanbanCard).join('') || '<p class="muted k-empty">Nothing here</p>'}</section>`;
  }).join('')}</div>`;
}

function kanbanCard(i) {
  return `<a class="k-card ${isLate(i) ? 'is-late' : ''}" href="#/item/${i.id}">
    <b>${esc(i.title)}</b>
    <div class="meta">${tag(TYPE_LABEL[i.type], `type-${i.type}`)}${i.severity ? tag(i.severity, `sev-${i.severity}`) : ''}</div>
    <small class="muted">${esc(projectName(i.projectId))}</small>
    <small>${dateRange(i)}</small>
    <div class="meta">${i.assignees.map(a => `<span class="person">${esc(a.name)}</span>`).join('') || '<span class="muted">Nobody yet</span>'}</div>
  </a>`;
}

// Applies the filter form: reads every field, drops clients' projects that no longer apply, and moves the address.
function bindSheet(address) {
  const form = $('#sheet-filter');
  form.onsubmit = e => {
    e.preventDefault();
    const d = readFilterForm(form, ['client', 'project', 'person', 'type', 'stage', 'when']);
    if (d.from && d.to && d.from > d.to) { toast('The To date is before the From date.'); return; }
    const clientIds = listOf(d.client);
    if (clientIds.length) d.project = listOf(d.project).filter(pid => (projects.find(p => p.id === pid)?.clients || []).some(c => clientIds.includes(c.id))).join(',');
    if (!listOf(d.when).includes('range')) { d.from = ''; d.to = ''; }
    const windows = listOf(d.when);
    if (!windows.length || windows.every(w => w === 'overdue')) d.by = 'planned';
    location.hash = address(d);
  };

  const ticked = () => $$('[data-pick]').filter(x => x.checked).map(x => x.dataset.pick);
  const show = () => {
    const n = ticked().length, box = $('#sheet-picked');
    if (!box) return;
    box.hidden = !n;
    $('b', box).textContent = `${n} ticked`;
  };
  $$('[data-pick]').forEach(x => { x.onchange = show; });
  const all = $('[data-pick-all]');
  if (all) all.onchange = () => { $$('[data-pick]').forEach(x => { x.checked = all.checked; }); show(); };
  $$('[data-assign-one]').forEach(b => { b.onclick = () => assignDialog([b.dataset.assignOne]); });
  const many = $('[data-assign-picked]');
  if (many) many.onclick = () => assignDialog(ticked());
}

// One item: the ticked people become its assignees. Several items: the ticked people are added to each.
function assignDialog(ids) {
  const list = ids.map(itemById).filter(Boolean);
  if (!list.length) return;
  const one = list.length === 1;
  const now = one ? list[0].assignees.map(a => a.userId) : [];
  openModal(one ? `Who will do “${list[0].title}”?` : `Assign ${list.length} items`, `
    ${one ? '' : '<p class="muted">The people you tick are added to each item. Nobody is taken off.</p>'}
    <div class="people-ticks">${teamPeople().map(p => {
      const open = items.filter(i => !isResolved(i) && i.assignees.some(a => a.userId === p.id)).length;
      return `<label class="check"><input type="checkbox" name="assignees" value="${p.id}" ${now.includes(p.id) ? 'checked' : ''}><span class="grow">${esc(p.name)}</span><small class="muted">${open} open</small></label>`;
    }).join('')}</div>`, 'Assign', async (_, form) => {
    const people = checked(form, 'assignees');
    if (!one && !people.length) throw new Error('Tick at least one person.');
    for (const i of list) {
      await api('PATCH', `/api/items/${i.id}`, { assigneeIds: one ? people : [...new Set([...i.assignees.map(a => a.userId), ...people])] });
    }
  });
}
