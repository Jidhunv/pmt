// The guide: a helper in the corner that knows every page, takes people to the right one, and walks them through it.
// It works in the browser from the map below. Nothing typed here is sent anywhere.
// It only offers pages the person's role can open, because it asks the same PAGES list the menu uses.

const GUIDE = [
  { key: 'home', say: 'The Dashboard shows what is pending, what has been achieved and what needs attention, for you and the people reporting to you. It also has panels for your role: Project Cost for super admins, project health for anyone who can see a project, and your own open work.',
    words: 'dashboard home overview summary start achieved pending progress health bleeding money panel' },
  { key: 'day', say: 'My day is where you work from. Tick what you will do today, press Start, and the timer runs until you pause or finish.',
    words: 'my day today assignment tick plan yesterday daily log attendance check present worked timer start stop pause running clock hours',
    tour: [['#choose-list', 'Tick the work you will do today. Anything left over from last time is marked “Carried over”.'],
      ['#today-list', 'Your ticked work lands here. Press Start when you begin. Time left counts down, and turns red and negative once you pass the estimate.'],
      ['#last-list', 'This is what you did last time, with the hours you spent on each piece of work.'],
      ['#present', 'When you are done, present your day. That locks your notes for today.']] },
  { key: 'tasks', say: 'Backlog lists every pending item of any type: features, bugs, enhancements, tasks, spikes, tech debt and announcements. It shows who has each one, its dates, the estimate, and the time spent so far.',
    words: 'backlog pending task tasks assign assigned who due overdue todo work dates deadline aside open unfinished left',
    tour: [['.tabs', 'Switch between pending items, yours, the ones you assigned, overdue ones, those kept aside and those done.'],
      ['#sheet-filter', 'Filter by type, project, person or dates to narrow the list. New work is added from the Work menu.']] },
  { key: 'projects', say: 'Projects has one page for each project, with tabs for its features, bugs, tasks and backlog, board, Gantt chart, team, stages and costs.',
    words: 'project projects gantt chart timeline schedule feature additional team members document milestone committee cost payment supplier forecast backlog' },
  { key: 'work', say: 'The Work page has every feature, bug, enhancement, announcement, spike and tech debt item. Filter it by client, project, person, stage or dates, and assign work straight from the row. New work is added from the buttons at the top.',
    words: 'bug bugs error errors issue defect feature features enhancement enhancements announcement announcements epic epics story spike spikes tech debt refactor cleanup additional import excel csv attach attachment screenshot file upload raise report news sheet filter client pending unassigned assign range',
    tour: [['.tabs', 'Choose features, bugs, enhancements, announcements, spikes or tech debt, or see them all together.'],
      ['#sheet-filter', 'Filter by client, project, person, stage or dates. The address keeps your filters, so you can share the link.'],
      ['.work-table', 'Press Assign on a row, or tick several rows and assign them together.'],
      ['[data-act="new"]', 'Add one here. Each type has its own form. The Description is always required.']] },
  { key: 'sprints', say: 'Sprints is for planning work in short cycles, with the backlog, a burndown and a retrospective.',
    words: 'sprint sprints backlog burndown retrospective retro cycle iteration points velocity' },
  { key: 'search', say: 'Search finds any piece of work by the words in it.', words: 'search find look lookup where item' },
  { key: 'attention', always: 'team.view', label: 'Needs attention', say: 'This lists work that is overdue, over its estimate, sent back, kept aside or not started, and reminders that are due.',
    words: 'attention reminder reminders notification notifications alert alerts overdue late beyond deadline bell aside pending missed' },
  { key: 'team', say: 'Team day shows who was in, what each person logged, and who has presented.', words: 'team attendance present absent late login presented who' },
  { key: 'morning', say: 'The morning report covers the last working day for each person, ready for the stand-up.', words: 'morning report standup meeting brief blockers daily' },
  { key: 'time', say: 'Time and efficiency compares the time people took with the estimates, and shows who is working on what right now.',
    words: 'time efficiency productivity productive hours estimate estimates over performance spent tracking negative management visibility' },
  { key: 'insights', say: 'Insights shows finished work, on-time rate, rework and hours over any period.', words: 'insight insights analytics trend statistics performance staff rework' },
  { key: 'clients', say: 'Clients holds each client organisation, its contacts, the escalation matrix and linked projects.', words: 'client clients customer contact contacts phone email escalation responsibility organisation company' },
  { key: 'reports', say: 'Reports has the management summary, stages, client metrics, staff, bugs, velocity and exports.', words: 'report reports management summary export csv download velocity' },
  { key: 'products', say: 'Products is the list of products your projects deliver.', words: 'product products catalogue' },
  { key: 'customers', say: 'Client logins (under Settings) shows portal logins, contact logs and escalations.', words: 'portal access client login logins client access escalations customer' },
  { key: 'checklists', say: 'Checklists holds the questions people answer at each stage, and the daily checks.', words: 'checklist checklists questions procedure security checks' },
  { key: 'ai', say: 'AI models is where an administrator chooses the model used for drafts and polishing text.', words: 'ai model models ollama gpt claude gemini polish key' },
  { key: 'users', say: 'Users is where you add people, set who they report to, and reset passwords.', words: 'user users add people person account staff employee supervisor reset deactivate' },
  { key: 'roles', say: 'Roles decides what each kind of user can see and do.', words: 'role roles permission permissions access rights allow' },
  { key: 'audit', say: 'The audit trail records who did what, and when.', words: 'audit trail log security record' },
  { key: 'portal', say: 'My projects shows your projects, the stages to accept, and the issues you have raised.', words: 'project projects stage accept acceptance issue problem raise bug feedback status' },
  { key: 'account', say: 'My account is where you change your password and see what your role allows.', words: 'account password change profile permissions' },
  { key: 'manual', say: 'The User manual explains the whole tracker: getting started, the project lifecycle, how a work item moves, creating users, clients, projects, work and reports, and the data flow.',
    words: 'manual user guide help handbook instructions documentation tutorial how-to walkthrough lifecycle flow diagram explain' },
];

// Questions about how to do something, rather than where something is.
const GUIDE_HOW = [
  { words: 'history changed change dates who revoked sent back previous', need: 'team.view', page: 'work', say: 'Every piece of work has a small clock icon. Press it to see each stage, date change and send-back, with who did it and why. On Features & bugs, the Kanban view shows each piece of work in its stage.' },
  { words: 'gantt chart schedule timeline bars', need: 'team.view', page: 'projects', say: 'Open the project, then its Gantt chart tab. Bars are coloured by stage, and red means it ran past the plan.' },
  { words: 'additional feature add extra extend builds', need: 'team.view', page: 'projects', say: 'Open the project, go to the Features tab, and press “Additional feature”. You can pick the earlier feature it builds on. The Work page has the same button.' },
  { words: 'spike spikes research poc proof investigate time-box timebox evaluate compare option decision', need: 'work.edit', page: 'work', say: 'A spike is time-boxed research that answers a question. Press “Spike” on the Work page or the project’s backlog. Write the question and the time-box in the description, and the form fills in the acceptance criteria for you to edit.' },
  { words: 'tech debt tech-debt refactor refactoring cleanup clean legacy technical debt performance n+1', need: 'work.edit', page: 'work', say: 'Tech debt is refactoring or cleanup with a clear payoff. Press “Tech debt” on the Work page or the project’s backlog. Say why it matters in the description, and the form fills in the acceptance criteria for you to edit.' },
  { words: 'backlog not in sprint unplanned plan sprint move backlog add to backlog', need: 'team.view', page: 'projects', say: 'Each project has a Backlog on its Bugs, tasks & news tab. It lists the work that is not in a sprint yet. Add items there, then plan them into a sprint from the Sprints page.' },
  { words: 'required mandatory must fill description acceptance criteria steps expected actual environment bug belongs feature', need: 'work.edit', page: 'work', say: 'Every item needs a description. A feature needs acceptance criteria. A bug belongs to a feature and needs its steps to reproduce, the expected and actual results, the environment and how bad it is. Announcements need only a title and a description.' },
  { words: 'subtask subtasks sub task part of parent', need: 'work.edit', page: 'work', say: 'A subtask belongs to a feature, bug, task, spike or tech debt item. Choose the parent when you create it.' },
  { words: 'attach attachment screenshot file upload document image', need: 'team.view', page: 'work', say: 'You can add files when you create something, or open it later and use the Files section. Images, PDF, Word, Excel and PowerPoint up to 10 files for each item and 3 MB each.' },
  { words: 'forgot forgotten stop timer overnight left running wrong', need: 'log.work', page: 'day', say: 'A timer left running is closed at 23:59. My day then asks when you really stopped, so the night is not counted.' },
  { words: 'negative minus red over estimate beyond', need: 'team.view', page: 'day', say: 'A red, negative time means the work has passed its estimate. It shows exactly how much longer it has taken.' },
  { words: 'aside hold pause waiting blocked stuck', need: 'team.view', page: 'attention', say: 'Press the pause-in-a-circle icon to keep work aside and say why. It stays on the attention list until someone starts it again.' },
  { words: 'theme dark light mode colour color night display', page: 'home', say: 'Use the Dark mode or Light mode button at the top right. The choice is kept on this computer.' },
  { words: 'password change forgot reset lock', page: 'account', say: 'Change your own password from My account. Open your name in the top right corner. An administrator resets someone else’s password from Admin, then Users.' },
  { words: 'logout log out sign out exit leave', page: 'home', say: 'Press Log out at the top right. Logging out stops a running work timer, so start it again when you log in next.' },
  { words: 'attendance login hours logged today top header top bar topbar header bar', page: 'day', say: 'The top bar shows when you logged in today. Click it to open My day, where your work timer runs.' },
  { words: 'timer two hour check prompt beep mute continue stop break', need: 'log.work', page: 'day', say: 'A running timer asks every two hours whether to continue. An unanswered check does not stop it: it keeps running until you stop it, you sign out, or the day ends. A beep sounds every 5 minutes, and the Mute button silences it.' },
  { words: 'import excel csv spreadsheet many bulk upload file', need: 'work.edit', page: 'work', say: 'Import a file is at the bottom of Features & bugs. It takes a CSV or Excel file with many items at once.' },
  { words: 'stage stages lifecycle phase phases planning design gathering requirements uat deployment production hypercare', need: 'team.view', page: 'manual', say: 'The User manual explains the project lifecycle: each phase, its checklist, and how a work item moves from To do to Accepted by the client.' },
  { words: 'tech stack technology framework language database hosting', need: 'team.view', page: 'projects', say: 'The tech stack is recorded on each project page. It must be filled in before development starts.' },
  { words: 'start landing first page open after sign in signed login default home where do i go', page: 'home', say: 'After you sign in, you land on the page for your role. Super admins land on the Dashboard, people who manage projects land on Projects, and everyone else who logs work lands on My day.' },
  { words: 'planned hours planned hours health healthy bleeding budget over hours project hours plan', need: 'team.view', page: 'projects', say: 'Each project has planned hours, entered by its project manager when the project is set up. Each feature or enhancement adds its build hours. Spent hours are the timers of everyone on the team. A project is healthy while spent hours are within the plan, and bleeding once they go over. A project with no planned hours says so until a manager enters them.' },
  { words: 'money cost costs rupees rate hourly per hour salary total spend expense', need: 'cost.view', page: 'users', say: 'Only super admins see money. The Dashboard has a Project Cost panel, and Users shows the cost of each project and the hourly cost of each person. Everyone else sees only the healthy or bleeding bar.' },
  { words: 'role template templates supervisor developer tester project manager start from new role', need: 'roles.manage', page: 'roles', say: 'When you create a role, “Start from a template” ticks the usual boxes for a supervisor, developer, tester or project manager. You can change any box before you save. Each role keeps its permissions folded until you open them.' },
];

const guide = { open: false, log: [], tour: null, voice: false, typing: false };
const guideBox = () => document.getElementById('guide');
const guideLabel = t => t.label || PAGES.find(p => p.key === t.key)?.label || t.key;
const guidePages = () => GUIDE.filter(t => t.always ? can(t.always) && !isCustomer() : PAGES.find(p => p.key === t.key)?.show());

const BOT = `<svg viewBox="0 0 64 64" class="bot" aria-hidden="true">
  <g class="bot-body"><line x1="32" y1="6" x2="32" y2="14"/><circle class="bot-light" cx="32" cy="6" r="3.5"/>
    <rect class="bot-head" x="10" y="14" width="44" height="34" rx="12"/><rect class="bot-face" x="16" y="21" width="32" height="20" rx="9"/>
    <g class="bot-eyes"><circle cx="25" cy="30" r="3"/><circle cx="39" cy="30" r="3"/></g><path class="bot-mouth" d="M27 36q5 4 10 0"/>
    <path class="bot-arm" d="M54 32q7-2 6-11"/><path d="M10 32q-6 2-5 9"/><path d="M24 48v7M40 48v7"/></g></svg>`;

// ---------- Where am I ----------
function guideCrumbs() {
  const { page, id, params } = parseRoute();
  const key = page || (isCustomer() ? 'portal' : 'home');
  const home = isCustomer() ? ['My projects', '#/portal'] : ['Dashboard', '#/home'];
  const crumbs = [home];
  const project = p => { crumbs.push(['Projects', '#/projects']); if (p) crumbs.push([projectName(p), `#/project/${p}`]); };
  if (key === 'item') {
    const i = itemById(id);
    if (i?.projectId) project(i.projectId); else crumbs.push(['Tasks', '#/tasks']);
    if (i) crumbs.push([i.title, `#/item/${id}`]);
  } else if (key === 'project' && isCustomer()) {
    crumbs.push([projectName(id), `#/project/${id}`]);
  } else if (key === 'project') {
    project(id);
    const tab = document.querySelector('[data-tab].on');
    if (tab) crumbs.push([tab.textContent, `#/project/${id}?tab=${tab.dataset.tab}`]);
  } else if (key === 'client') {
    crumbs.push(['Clients', '#/clients'], ['Client', location.hash]);
  } else if (`#/${key}` !== home[1]) {
    const menu = MAIN_NAV.find(m => m.items?.includes(key));
    if (menu) crumbs.push([menu.menu, null]);
    crumbs.push([GUIDE.find(t => t.key === key) ? guideLabel(GUIDE.find(t => t.key === key)) : key, `#/${key}`]);
    const show = params.get('show');
    if (show) crumbs.push([show[0].toUpperCase() + show.slice(1), location.hash]);
  }
  return crumbs;
}

// ---------- Understanding a question ----------
const GUIDE_SKIP = new Set('a an the to of for in on at is are it its i me my we our you your do does can could how what where when which want need go take show see get open page please and or with this that there have has from about would like help'.split(' '));
const guideStem = w => w.length > 4 ? w.replace(/(ing|ed|es|s)$/, '') : w.replace(/s$/, '');
const guideWords = text => text.toLowerCase().replace(/[^\p{L}\p{N}\s-]/gu, ' ').split(/\s+/).filter(w => w && !GUIDE_SKIP.has(w)).map(guideStem);

function guideScore(words, source) {
  const known = new Set(source.toLowerCase().split(/\s+/).map(guideStem));
  return words.reduce((n, w) => n + (known.has(w) ? 2 : w.length > 3 && [...known].some(k => k.startsWith(w) || (k.length > 3 && w.startsWith(k))) ? 1 : 0), 0);
}

function guideAnswer(text) {
  const raw = text.toLowerCase().trim();
  const words = guideWords(text);
  const pages = guidePages();
  const chip = t => ({ label: guideLabel(t), go: `#/${t.key}` });

  if (/^(hi|hello|hey|good (morning|afternoon|evening))\b/.test(raw)) return { say: `Hello ${me.name.split(' ')[0]}. Where would you like to go?`, chips: guideStart() };
  if (/\b(thanks|thank you)\b/.test(raw)) return { say: 'You are welcome. I am here whenever you need me.' };
  if (/where am i|what is this|this page|explain/.test(raw)) return guideHere();
  if (/(all|every|list).*(page|menu|feature)|site ?map|what can (i|you) do/.test(raw)) return { say: 'These are all the pages you can open:', chips: pages.map(chip) };
  if (/\b(tour|guide me|walk me|show me how|teach)\b/.test(raw) && words.length < 2) return guideHere(true);

  // A project or a piece of work by its name.
  const named = (list, href, name) => list.filter(x => raw.includes(x[name].toLowerCase()) && x[name].length > 2).map(x => ({ label: x[name], go: href(x) }));
  const byName = [...named(projects, p => `#/project/${p.id}`, 'name'), ...(isCustomer() ? [] : named(items, i => `#/item/${i.id}`, 'title'))];
  if (byName.length) return { say: byName.length === 1 ? `Found it: ${byName[0].label}.` : 'I found these:', chips: byName.slice(0, 6), go: byName.length === 1 ? byName[0].go : null };

  const how = GUIDE_HOW.filter(h => !h.need || can(h.need)).map(h => ({ h, score: guideScore(words, h.words) })).sort((a, b) => b.score - a.score)[0];
  const ranked = pages.map(t => ({ t, score: guideScore(words, `${t.words} ${guideLabel(t)}`) + (raw.includes(guideLabel(t).toLowerCase()) ? 4 : 0) }))
    .filter(r => r.score > 0).sort((a, b) => b.score - a.score);
  if (how && how.score >= 2 && how.score >= (ranked[0]?.score || 0)) {
    const page = pages.find(t => t.key === how.h.page);
    return { say: how.h.say, chips: page ? [{ label: `Go to ${guideLabel(page)}`, go: `#/${page.key}` }] : [] };
  }
  if (!ranked.length) {
    // Not a page: perhaps the words are in some piece of work.
    const hits = isCustomer() ? [] : items.filter(i => words.length && words.every(w => i.title.toLowerCase().includes(w))).slice(0, 5);
    if (hits.length) return { say: 'That is not a page, but I found this work:', chips: hits.map(i => ({ label: i.title, go: `#/item/${i.id}` })) };
    return { say: 'I am not sure where that is. Try a word such as “bug”, “timer” or “report”, or pick a page:', chips: pages.slice(0, 8).map(chip) };
  }
  const [best, second] = ranked;
  const clear = !second || best.score > second.score;
  const say = clear ? best.t.say : `It could be one of these. ${best.t.say}`;
  const near = ranked.slice(clear ? 1 : 0, 4).filter(r => r.score >= best.score / 2).map(r => chip(r.t));
  const actions = clear ? [{ label: `Take me to ${guideLabel(best.t)}`, go: `#/${best.t.key}`, main: true }] : [];
  if (clear && best.t.tour) actions.push({ label: 'Show me how', tour: best.t.key });
  return { say, chips: [...actions, ...near] };
}

const guideStart = () => (isCustomer() ? ['portal', 'account'] : ['day', 'projects', 'work', 'attention', 'time'])
  .map(k => guidePages().find(t => t.key === k)).filter(Boolean).map(t => ({ label: guideLabel(t), go: `#/${t.key}` }));

function guideHere(startTour = false) {
  const { page } = parseRoute();
  if (page === 'item') return { say: 'This is one piece of work. At the top are its timer and the buttons to move it on. Below are the stages it has been through, its files and the people on it. Each clock icon opens the history.' };
  if (page === 'project' && !isCustomer()) return { say: 'This is one project. The tabs hold its features, bugs and tasks, board, Gantt chart, team, stages, testing and costs.',
    chips: [['features', 'Features'], ['changes', 'Bugs, tasks & news'], ['board', 'Board'], ['gantt', 'Gantt chart']].map(([k, l]) => ({ label: l, tab: k })) };
  const t = guidePages().find(x => x.key === (page || (isCustomer() ? 'portal' : 'home')) || (page === 'project' && x.key === 'portal'));
  if (!t) return { say: 'Tell me what you want to do and I will take you there.', chips: guideStart() };
  if (startTour && t.tour) { setTimeout(() => guideTour(t.key), 300); return { say: `Here is how ${guideLabel(t)} works.` }; }
  return { say: `You are on ${guideLabel(t)}. ${t.say}`, chips: t.tour ? [{ label: 'Show me how', tour: t.key, main: true }] : [] };
}

// ---------- Talking ----------
function guideSay(answer) {
  guide.typing = true;
  paintGuide();
  setTimeout(() => {
    guide.typing = false;
    guide.log.push({ bot: true, ...answer });
    paintGuide();
    if (guide.voice && window.speechSynthesis) {
      speechSynthesis.cancel();
      speechSynthesis.speak(new SpeechSynthesisUtterance(answer.say));
    }
    if (answer.go) location.hash = answer.go;
  }, 450);
}

function paintGuide() {
  const box = guideBox();
  box.hidden = !token || !me;
  if (box.hidden) return;
  // Keep what is half typed, and keep the cursor in the box, when the panel is drawn again.
  const typed = box.querySelector('input')?.value || '';
  const hadFocus = box.contains(document.activeElement);
  box.classList.toggle('open', guide.open);
  box.classList.toggle('talking', guide.typing);
  if (!guide.open) {
    box.innerHTML = `<button type="button" class="guide-face" data-guide="open" aria-label="Open the guide" title="Need help finding something?">${BOT}</button>`;
    return;
  }
  const crumbs = guideCrumbs();
  box.innerHTML = `<div class="guide-panel" role="dialog" aria-label="Guide">
    <header><span class="guide-face small">${BOT}</span><b class="grow">Guide</b>
      ${window.speechSynthesis ? `<button type="button" class="icon-btn" data-guide="voice" aria-pressed="${guide.voice}" title="${guide.voice ? 'Stop reading aloud' : 'Read answers aloud'}" aria-label="Read answers aloud">${guide.voice ? '🔊' : '🔈'}</button>` : ''}
      <button type="button" class="icon-btn" data-guide="close" aria-label="Close the guide">✕</button></header>
    <nav class="crumbs" aria-label="You are here"><ol>${crumbs.map(([l, href], n) => `<li>${href && n < crumbs.length - 1 ? `<a href="${esc(href)}">${esc(l)}</a>` : `<span ${n === crumbs.length - 1 ? 'aria-current="page"' : ''}>${esc(l)}</span>`}</li>`).join('')}</ol></nav>
    <div class="guide-log" aria-live="polite">${guide.log.map((m, n) => `<div class="msg ${m.bot ? 'bot-msg' : 'my-msg'}"><p>${esc(m.say)}</p>
        ${m.chips?.length ? `<div class="chips">${m.chips.map((c, k) => `<button type="button" class="chip ${c.main ? 'main' : ''}" data-guide="chip" data-m="${n}" data-c="${k}">${esc(c.label)}</button>`).join('')}</div>` : ''}</div>`).join('')}
      ${guide.typing ? '<div class="msg bot-msg typing" aria-label="Thinking"><i></i><i></i><i></i></div>' : ''}</div>
    <form class="guide-ask"><input name="q" maxlength="200" autocomplete="off" placeholder="What do you want to do?" aria-label="Ask the guide"><button class="small">Ask</button></form></div>`;
  const input = box.querySelector('input');
  input.value = typed;
  if (hadFocus) input.focus();
  const log = box.querySelector('.guide-log');
  log.scrollTop = log.scrollHeight;
}

// The bot's eyes follow the pointer. The offset is set on the page root, so every bot on screen inherits it.
document.addEventListener('pointermove', e => {
  const root = document.documentElement;
  const faces = document.querySelectorAll('.bot');
  if (!faces.length) return;
  const r = faces[0].getBoundingClientRect();
  const dx = e.clientX - (r.left + r.width / 2), dy = e.clientY - (r.top + r.height / 2);
  const d = Math.hypot(dx, dy) || 1;
  const k = Math.min(1, d / 320) * 2.5; // at most 2.5 units, so the pupils stay inside the eyes
  root.style.setProperty('--ex', `${(dx / d * k).toFixed(2)}px`);
  root.style.setProperty('--ey', `${(dy / d * k).toFixed(2)}px`);
}, { passive: true });

function startGuide() {
  if (guideBox().dataset.ready) { paintGuide(); return; }
  guideBox().dataset.ready = '1';
  // Pressing the bot makes it hop. The class is removed and added again so the hop plays every time.
  guideBox().addEventListener('click', e => {
    const face = e.target.closest('.bot');
    if (!face) return;
    face.classList.remove('hop');
    void face.getBoundingClientRect();
    face.classList.add('hop');
  });
  try { guide.voice = localStorage.getItem('dt-guide-voice') === '1'; } catch { /* storage blocked */ }
  guideBox().addEventListener('click', e => {
    const b = e.target.closest('[data-guide]');
    if (!b) return;
    if (b.dataset.guide === 'open') {
      guide.open = true;
      if (!guide.log.length) guide.log.push({ bot: true, say: `Hello ${me.name.split(' ')[0]}. Tell me what you want to do and I will take you to the right page, or show you how it works.`, chips: guideStart() });
      paintGuide();
      guideBox().querySelector('input').focus();
    } else if (b.dataset.guide === 'close') {
      guide.open = false;
      window.speechSynthesis?.cancel();
      paintGuide();
      guideBox().querySelector('button').focus();
    } else if (b.dataset.guide === 'voice') {
      guide.voice = !guide.voice;
      if (!guide.voice) window.speechSynthesis?.cancel();
      try { localStorage.setItem('dt-guide-voice', guide.voice ? '1' : '0'); } catch { /* storage blocked */ }
      paintGuide();
    } else if (b.dataset.guide === 'chip') {
      const c = guide.log[b.dataset.m].chips[b.dataset.c];
      guide.log.push({ say: c.label });
      if (c.tour) { paintGuide(); guideTour(c.tour); return; }
      if (c.tab) { openTab(c.tab); guideSay({ say: `This is the ${c.label} tab.` }); return; }
      if (location.hash !== c.go) location.hash = c.go;
      // The route change is drawn first, so the answer describes the page the person has arrived at.
      setTimeout(() => guideSay(guideHere()), 350);
    }
  });
  guideBox().addEventListener('submit', e => {
    e.preventDefault();
    const input = e.target.elements.q;
    const q = input.value.trim();
    if (!q) return;
    input.value = '';
    guide.log.push({ say: q });
    guideSay(guideAnswer(q));
  });
  document.addEventListener('routechange', () => { if (guide.open) paintGuide(); });
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape' || document.querySelector('dialog[open]')) return;
    if (guide.tour) endTour();
    else if (guide.open) { guide.open = false; paintGuide(); }
  });
  paintGuide();
}

// ---------- Walking through a page ----------
// Each step points at part of the page, with the explanation beside it.
async function guideTour(key) {
  const t = GUIDE.find(x => x.key === key);
  if (parseRoute().page !== key) location.hash = `#/${key}`;
  for (let n = 0; n < 30 && !t.tour.some(([sel]) => app.querySelector(sel)); n++) await new Promise(r => setTimeout(r, 100));
  const steps = t.tour.filter(([sel]) => app.querySelector(sel));
  if (!steps.length) { guideSay({ say: 'There is nothing to point at on this page yet.' }); return; }
  guide.open = false;
  paintGuide();
  guide.tour = { steps, at: 0 };
  paintTour();
}

function endTour() {
  document.querySelectorAll('.guide-spot').forEach(x => x.classList.remove('guide-spot'));
  document.getElementById('tour')?.remove();
  guide.tour = null;
}

function paintTour() {
  const { steps, at } = guide.tour;
  document.querySelectorAll('.guide-spot').forEach(x => x.classList.remove('guide-spot'));
  const el = app.querySelector(steps[at][0]);
  if (!el) { endTour(); return; } // the page changed under the tour
  el.classList.add('guide-spot');
  el.scrollIntoView({ block: 'center', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  let box = document.getElementById('tour');
  if (!box) {
    box = document.createElement('div');
    box.id = 'tour';
    box.setAttribute('role', 'dialog');
    box.setAttribute('aria-label', 'Walk-through');
    document.body.appendChild(box);
    box.addEventListener('click', e => {
      const go = e.target.closest('[data-tour]')?.dataset.tour;
      if (go === 'end' || (go === 'next' && guide.tour.at === guide.tour.steps.length - 1)) endTour();
      else if (go) { guide.tour.at += go === 'next' ? 1 : -1; paintTour(); }
    });
  }
  box.innerHTML = `<span class="guide-face small">${BOT}</span><div class="grow"><small class="muted">Step ${at + 1} of ${steps.length}</small><p>${esc(steps[at][1])}</p>
    <div class="actions">${at ? '<button type="button" class="ghost small" data-tour="back">Back</button>' : ''}<button type="button" class="small" data-tour="next">${at === steps.length - 1 ? 'Done' : 'Next'}</button>
      ${at < steps.length - 1 ? '<button type="button" class="link" data-tour="end">Stop</button>' : ''}</div></div>`;
  box.querySelector('[data-tour="next"]').focus({ preventScroll: true });
  if (guide.voice && window.speechSynthesis) { speechSynthesis.cancel(); speechSynthesis.speak(new SpeechSynthesisUtterance(steps[at][1])); }
}
window.addEventListener('hashchange', () => { if (guide.tour) endTour(); });
