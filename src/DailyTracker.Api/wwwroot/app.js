// Daily Tracker front end. Plain scripts, no external code: flow.js (timers, board, history), guide.js (the helper) and this file. Everything a person sees is filtered by their permissions.

const KIND = { work: 'Work', fix: 'Bug fix', feature: 'Feature progress', note: 'Note', blocker: 'Blocker' };
const STEPS = {
  started: 'Started', finished: 'Finished', 'given-for-testing': 'Given for testing', reworked: 'Reworked',
  certified: 'Certified for production', accepted: 'Accepted by the client',
  'pre-production': 'Pre-production testing', 'user-acceptance': 'User acceptance',
  'moved-to-production': 'Moved to production', 'client-confirmed': 'Client confirmed', 'client-feedback': 'Client feedback',
};
const STATUS = Object.fromEntries(STAGES); // the stages work goes through, from flow.js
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
const dayAfter = (iso, n) => { const d = new Date(iso + 'T00:00:00Z'); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); }; // in UTC, so no time zone can shift the day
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
// Inline message under one field. The message stays until the field is fixed or the form is sent again.
function setFieldError(control, msg) {
  const f = control?.closest('.field');
  if (!f) return;
  let note = f.querySelector(':scope > .field-error');
  if (!msg) { note?.remove(); control.removeAttribute('aria-invalid'); return; }
  if (!note) { note = document.createElement('span'); note.className = 'field-error'; note.setAttribute('role', 'alert'); f.appendChild(note); }
  note.textContent = msg;
  control.setAttribute('aria-invalid', 'true');
}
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
// Each render gets a number. A page load that finishes after the person has moved on is dropped,
// so a slow reply for an old page cannot paint over the page that is now open.
let routeSeq = 0;

async function api(method, path, body) {
  const seq = routeSeq;
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const data = await res.json().catch(() => ({}));
  if (method === 'GET' && seq !== routeSeq) { const stale = new Error('stale'); stale.stale = true; throw stale; }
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
  fixd: 'fixed', tsting: 'testing', thsi: 'this', hte: 'the', adn: 'and', taht: 'that', waht: 'what', hwo: 'how',
  jsut: 'just', becasue: 'because', whcih: 'which', wnat: 'want', knwo: 'know', peopel: 'people', recieved: 'received',
  mesage: 'message', reponse: 'response', lenght: 'length', prject: 'project', deadine: 'deadline', meetng: 'meeting',
  updtae: 'update', chnage: 'change', resovled: 'resolved', tesst: 'test', testng: 'testing', bugg: 'bug',

  abscence: 'absence',
  absense: 'absence',
  acheive: 'achieve',
  achive: 'achieve',
  agian: 'again',
  alredy: 'already',
  allready: 'already',
  alwasy: 'always',
  annualy: 'annually',
  aparently: 'apparently',
  apparant: 'apparent',
  arguement: 'argument',
  atention: 'attention',
  beautifull: 'beautiful',
  buisness: 'business',
  bussiness: 'business',
  carrer: 'career',
  chcek: 'check',
  collegue: 'colleague',
  commited: 'committed',
  comitted: 'committed',
  completly: 'completely',
  decison: 'decision',
  definate: 'definite',
  dependant: 'dependent',
  diffrent: 'different',
  dissapear: 'disappear',
  dissappear: 'disappear',
  dissapoint: 'disappoint',
  equiptment: 'equipment',
  excercise: 'exercise',
  familar: 'familiar',
  finaly: 'finally',
  foward: 'forward',
  freind: 'friend',
  fullfil: 'fulfil',
  happend: 'happened',
  hapen: 'happen',
  immediatly: 'immediately',
  imediately: 'immediately',
  incidently: 'incidentally',
  infomation: 'information',
  intresting: 'interesting',
  knowlege: 'knowledge',
  occurance: 'occurrence',
  ocurred: 'occurred',
  orignal: 'original',
  persistant: 'persistent',
  posession: 'possession',
  prefered: 'preferred',
  probly: 'probably',
  proffesional: 'professional',
  realy: 'really',
  reccomend: 'recommend',
  refrence: 'reference',
  relevent: 'relevant',
  remeber: 'remember',
  schedual: 'schedule',
  scedule: 'schedule',
  similer: 'similar',
  sincerly: 'sincerely',
  speach: 'speech',
  suprise: 'surprise',
  threshhold: 'threshold',
  tomorow: 'tomorrow',
  transfered: 'transferred',
  unforseen: 'unforeseen',
  usualy: 'usually',
  vehical: 'vehicle',
  whereever: 'wherever',
  acceptible: 'acceptable',
  accesible: 'accessible',
  adquate: 'adequate',
  apropriate: 'appropriate',
  arrangment: 'arrangement',
  assesment: 'assessment',
  assigment: 'assignment',
  buget: 'budget',
  comparision: 'comparison',
  compatable: 'compatible',
  convienient: 'convenient',
  docuemnt: 'document',
  documnet: 'document',
  emmediately: 'immediately',
  experiance: 'experience',
  grammer: 'grammar',
  gaurantee: 'guarantee',
  inital: 'initial',
  maintenence: 'maintenance',
  nto: 'not',
  wehn: 'when',
  yuo: 'you',
  ahve: 'have',
  shoudl: 'should',
  coudl: 'could',
  woudl: 'would',
  bwteen: 'between',
  thnik: 'think',
  somtimes: 'sometimes',
  frist: 'first',
  upadte: 'update',
  sucessful: 'successful',
  wiht: 'with',
  succes: 'success',
  usefull: 'useful',
  wrting: 'writing',
  lookin: 'looking',
  pleae: 'please',
  plese: 'please',
  thnaks: 'thanks',
  thx: 'thanks',
  tesitng: 'testing',
  tetsing: 'testing',
  tessting: 'testing',
  proj: 'project',
  beacuse: 'because',
  dosent: "doesn't",
  dealy: 'delay',
  chagne: 'change',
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
        toast('The writing assistant is not available. Only spacing, capitals and common typos were fixed; full spelling was not checked.');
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
        rec.onerror = e => {
          const why = {
            'not-allowed': 'The microphone is blocked. Allow it for this site in the browser settings, or type instead.',
            'service-not-allowed': 'Speech recognition is blocked in this browser. Type instead.',
            'audio-capture': 'No microphone was found. Connect one, or type instead.',
            'no-speech': 'No speech was heard. Try again, or type instead.',
            'network': 'Speech recognition needs a connection. Type instead.',
          }[e.error] || `Voice input stopped (${e.error}). Type instead.`;
          toast(why);
        };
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
  const button = f.querySelector('button:not([type="button"])');
  f.onsubmit = async e => {
    e.preventDefault();
    // The button shows the save is running and cannot be pressed twice.
    const label = button?.textContent;
    if (button) { button.disabled = true; button.textContent = 'Saving…'; }
    try {
      await handler(Object.fromEntries(new FormData(f)), f);
      if (done) toast(done);
      await refresh();
    } catch (err) {
      toast(err.message);
      if (err.missing?.length) showMissing(err.missing);
    } finally {
      if (button) { button.disabled = false; button.textContent = label; }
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
function showLogin(message = '', username = '') {
  nav.hidden = true;
  logoutBtn.hidden = true;
  who.textContent = '';
  app.innerHTML = `<div class="login-wrap">
    <section class="card login-card" aria-labelledby="login-title">
      <div class="login-brand"><span class="login-mark" aria-hidden="true">PM</span>
        <div><b>Project Management Tracker</b><small class="muted">Sign in to continue</small></div></div>
      <h1 id="login-title">Log in</h1>
      <form class="stack" id="login">
        ${field('Username', `<input name="username" autocomplete="username" required maxlength="64" value="${esc(username)}">`)}
        ${field('Password', '<input name="password" type="password" autocomplete="current-password" required maxlength="128">')}
        <div class="actions"><button class="login-submit">Log in</button></div>
        <p class="error" role="alert">${esc(message)}</p>
      </form>
    </section></div>`;
  $('#login').onsubmit = async e => {
    e.preventDefault();
    try {
      const r = await api('POST', '/api/auth/login', Object.fromEntries(new FormData(e.target)));
      writeToken(r.token);
      // Every login opens on the start page for the role (see startPage), not the page the last session ended on.
      history.replaceState(null, '', location.pathname);
      await start();
    } catch (err) { showLogin(err.message, String(new FormData(e.target).get('username') || '')); }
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
  itemsAt = Date.now();
}

async function start() {
  if (!token) return showLogin();
  try {
    await loadAll();
  } catch {
    writeToken(null);
    return showLogin('Your session ended. Please log in again.');
  }
  // A fresh login has no page in the address: start on the page for this role (see startPage).
  if (!parseRoute().page) history.replaceState(null, '', `${location.pathname}#/${isCustomer() ? 'portal' : startPage()}`);
  nav.hidden = false;
  logoutBtn.hidden = false;
  // The name once; the role is added only when it says something different from the name.
  const roleLabel = roleName(me.role);
  const who1 = me.name === roleLabel ? me.name : `${me.name} · ${roleLabel}`;
  who.innerHTML = `<a href="#/account" class="who-link">${esc(who1)}</a>`;
  buildNav();
  paintRunning();
  paintKeyAlert();
  paintBell();
  await render();
  startGuide();
}

function roleName(key) { return key === 'admin' ? 'Super admin' : key === 'manager' ? 'Manager' : key === 'member' ? 'Team member' : key === 'customer' ? 'Client' : key; }

async function refresh() {
  await loadAll();
  paintRunning();
  paintKeyAlert();
  paintBell();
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
  { key: 'tasks', label: 'Backlog', group: 'My work', show: () => can('team.view') },
  { key: 'projects', label: 'Projects', group: 'Projects', show: () => can('team.view') },
  { key: 'work', label: 'Features & bugs', group: 'Work', show: () => can('team.view') },
  { key: 'sprints', label: 'Sprints', group: 'Work', show: () => can('team.view') },
  { key: 'search', label: 'Search items', group: 'Work', show: () => can('team.view') },
  { key: 'team', label: 'Team day', group: 'My work', show: () => can('team.view') },
  { key: 'morning', label: 'Morning report', group: 'Reports', show: () => can('reports.team') },
  { key: 'time', label: 'Time and efficiency', group: 'Reports', show: () => can('reports.own') || can('reports.team') || can('reports.compare') },
  { key: 'insights', label: 'Insights', group: 'Reports', show: () => can('reports.team') },
  { key: 'clients', label: 'Clients', group: 'Clients', show: () => can('team.view') },
  { key: 'reports', label: 'Reports', group: 'Reports', show: () => can('reports.team') || can('reports.management') || can('reports.export') },
  { key: 'products', label: 'API integrations', group: 'Settings', show: () => can('team.view') },
  { key: 'customers', label: 'Client logins', group: 'Settings', show: () => can('team.view') },
  { key: 'checklists', label: 'Checklists', group: 'Settings', show: () => can('team.view') },
  { key: 'ai', label: 'AI models', group: 'Settings', show: () => can('ai.manage') },
  { key: 'users', label: 'Users', group: 'Settings', show: () => can('users.manage') },
  { key: 'roles', label: 'Roles', group: 'Settings', show: () => can('roles.manage') },
  { key: 'audit', label: 'Audit trail', group: 'Settings', show: () => can('audit.view') },
  // Client portal page. Staff who also have the portal permission (such as the super admin) do not need it in the header.
  { key: 'portal', label: 'My projects', group: 'Client', show: () => can('portal.use') && !can('team.view') },
  { key: 'account', label: 'My account', group: 'Account', show: () => true },
  { key: 'manual', label: 'User manual', group: 'Help', show: () => true },
];

// The header shows the everyday areas (including Team day) and three submenus: Work (features, bugs, sprints, search), Reports (morning report, time, insights, reports) and Settings (users, roles, client logins, checklists, AI models, API integrations, audit).
const MAIN_NAV = ['home', 'day', 'team', 'tasks', 'projects', 'clients',
  { menu: 'Work', items: ['work', 'sprints', 'search'] },
  { menu: 'Reports', items: ['morning', 'time', 'insights', 'reports'] },
  { menu: 'Settings', items: ['users', 'roles', 'customers', 'products', 'checklists', 'ai', 'audit'] },
  'portal', 'manual'];

function buildNav() {
  const shown = new Set(PAGES.filter(p => p.show()).map(p => p.key));
  const link = key => {
    const p = PAGES.find(x => x.key === key);
    return `<a href="#/${p.key}" data-page="${p.key}">${esc(p.label)}</a>`;
  };
  nav.innerHTML = MAIN_NAV.map(entry => {
    if (typeof entry === 'string') return shown.has(entry) ? link(entry) : '';
    const kids = entry.items.filter(k => shown.has(k));
    return kids.length ? `<details class="nav-menu"><summary>${esc(entry.menu)}</summary><div class="nav-drop">${kids.map(link).join('')}</div></details>` : '';
  }).join('');
}

// A submenu that would run past the right edge of the window opens aligned to its right side.
nav.addEventListener('toggle', e => {
  const d = e.target;
  if (!d.open || !d.classList.contains('nav-menu')) return;
  const drop = d.querySelector('.nav-drop');
  drop.classList.remove('flip');
  if (drop.getBoundingClientRect().right > document.documentElement.clientWidth - 8) drop.classList.add('flip');
}, true);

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
  customers: viewCustomers, reports: viewReports, board: viewBoard, attention: viewAttention, time: viewTime,
  users: viewUsers, roles: viewRoles, audit: viewAudit, portal: viewPortal, portalProject: viewPortalProject,
  account: viewAccount, manual: viewManual,
};

async function render() {
  if (!token) return;
  let { page, id, params } = parseRoute();
  // Clients may open only their own pages. The manual is shared with everyone, so the menu's link to it works for them too.
  if (isCustomer() && page !== 'portal' && page !== 'portalProject' && page !== 'account' && page !== 'manual') {
    location.hash = '#/portal';
    return;
  }
  if (isCustomer() && page === 'project') page = 'portalProject';
  if (page === '' && isCustomer()) page = 'portal';
  if (page === '') page = startPage();
  nav.querySelectorAll('a').forEach(a => a.classList.toggle('on', a.dataset.page === page || (page === 'item' && a.dataset.page === 'tasks') || (page === 'project' && a.dataset.page === 'projects') || (page === 'client' && a.dataset.page === 'clients') || (page === 'portalProject' && a.dataset.page === 'portal')));
  // A submenu's title is highlighted while one of its pages is open.
  nav.querySelectorAll('details.nav-menu').forEach(d => d.querySelector('summary').classList.toggle('on', !!d.querySelector('a.on')));
  const view = VIEWS[page] || viewToday;
  const seq = ++routeSeq;
  // The loading line shows at once; the new page replaces it when its data arrives.
  app.setAttribute('aria-busy', 'true');
  // The old page is cleared at once, so the person sees that the page is changing rather than stale content.
  app.innerHTML = '<p class="loading muted" role="status">Loading…</p>';
  try {
    await view(id, params);
    if (seq !== routeSeq) return; // the person has moved on; a newer render owns the page
    // Bar widths are set from script, because the Content-Security-Policy blocks inline style attributes.
    $$('[data-w]').forEach(el => { el.style.width = `${el.dataset.w}%`; });
    $$('[data-left]').forEach(el => { el.style.left = `${el.dataset.left}%`; });
  } catch (err) {
    if (err.stale || seq !== routeSeq) return;
    app.innerHTML = `<p class="error">${esc(err.message)}</p>`;
  } finally {
    if (seq === routeSeq) app.removeAttribute('aria-busy');
  }
}
window.addEventListener('hashchange', async () => { await render(); window.scrollTo(0, 0); document.dispatchEvent(new CustomEvent('routechange')); });

// ---------- Shared pieces ----------
// locked: the day has been presented, so the fields are disabled and nothing can be saved.
function logForm(preItem = '', locked = false) {
  const open = items.filter(i => ['open', 'in-progress'].includes(i.status));
  const off = locked ? 'disabled' : '';
  return `<form class="stack" data-log novalidate ${locked ? 'aria-disabled="true"' : ''}>
    ${locked ? `<p class="notice-line"><b>Your day is presented and locked.</b> You cannot add or delete logs for it. Ask your manager if something needs to change.</p>` : ''}
    <fieldset class="plain-fieldset" ${off}>
    <div class="grid3">
      ${field('What kind of work', `<select name="kind">${opts(Object.entries(KIND))}</select>`)}
      ${field('Linked to', `<select name="itemId" data-link-item>${opts(open.map(i => [i.id, `${i.type}: ${i.title}`]), preItem, '— not linked —')}</select>`, 'Required for Work. Pick the item this work is for.')}
      ${field('Hours', '<input name="hours" type="number" min="0" max="24" step="0.25" placeholder="0" inputmode="decimal">', 'Between 0 and 24, such as 0.5, 1, 2 or 8.')}
    </div>
    ${field('What did you do today?', '<textarea name="text" rows="3" maxlength="5000" data-voice required aria-required="true" placeholder="Describe the work, or press Speak"></textarea>')}
    <div class="actions"><button ${off}>${locked ? 'Day locked' : 'Save my log'}</button></div>
    </fieldset>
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
      <small class="muted">${esc(personName(l.userId))} · ${fmtTime(l.createdAt)}${own && l.userId === me.id ? ` · <button class="link" data-del-log="${l.id}" data-log-text="${esc(l.text.slice(0, 60))}">delete</button>` : ''}</small>
    </li>`;
  }).join('')}</ul>`;
}

function sprintOptions(projectId, selected = '') {
  return opts(sprintsCache.filter(s => !projectId || s.projectId === projectId).map(s => [s.id, s.name]), selected, '— backlog —');
}
let sprintsCache = [];

// ---------- Dashboard: the landing page after login ----------
// Shows only what is assigned to you, or to someone below you in the reporting line.
async function viewHome() {
  const d = await api('GET', '/api/dashboard');
  const attention = can('team.view') ? (await api('GET', '/api/attention?scope=team')).rows : [];
  const kindTile = (label, row) => `<div class="kpi">
    <b data-count="${row.pending}">${row.pending}</b><span>${esc(label)} pending</span>
    <span class="bar small"><i data-w="${row.percentAchieved}"></i></span>
    <span class="muted">${row.achieved} achieved · ${row.percentAchieved}%</span></div>`;

  // Items only: project stages are counted separately, so the header and the type tiles add up.
  const items = d.achievement.filter(r => r.kind !== 'project');
  const totalPending = items.reduce((s, r) => s + r.pending, 0);
  const totalAchieved = items.reduce((s, r) => s + r.achieved, 0);
  const overallPct = totalPending + totalAchieved === 0 ? 0 : Math.round(100 * totalAchieved / (totalPending + totalAchieved));

  // Overdue items, most overdue first (the server sorts by due date, undated last).
  const overdueRows = attention.filter(r => r.kind === 'overdue' && r.itemId);
  const stageRows = d.projectStages.map(s => `<tr><td>${esc(s.stage)}</td><td class="num">${s.notStarted}</td><td class="num">${s.inProgress}</td><td class="num">${s.completed}</td></tr>`).join('');
  const taskRows2 = d.taskStages.map(s => `<tr><td>${esc(s.label)}</td><td class="num">${s.count}</td></tr>`).join('');
  const peopleRows = d.people.map(p => `<tr><td>${esc(p.name)}</td><td class="num">${p.pendingTasks}</td><td class="num">${p.pendingBugs}</td><td class="num">${p.pendingFeatures}</td><td class="num ${p.overdue ? 'late' : ''}">${p.overdue}</td></tr>`).join('');
  const e = d.everyone;
  const everyoneRow = e ? `<tr class="total"><td><b>${esc(e.name)}</b></td><td class="num">${e.pendingTasks}</td><td class="num">${e.pendingBugs}</td><td class="num">${e.pendingFeatures}</td><td class="num ${e.overdue ? 'late' : ''}"><b>${e.overdue}</b></td></tr>` : '';

  // With nothing to attend to, the card is one quiet line with no red border; otherwise it lists the items.
  const attentionCard = attention.length
    ? `<section class="card attention-card bento-full"><div class="row between"><h2>Needs attention (${attention.length})</h2><a href="#/day">Go to my day →</a></div>${attentionList(attention, true, 6)}</section>`
    : `<section class="card bento-full"><div class="row between"><h2>Needs attention (0)</h2><span class="muted">Nothing needs attention. Well done.</span><a href="#/day">Go to my day →</a></div></section>`;
  app.innerHTML = pageHead(`Welcome, ${me.name}`, `Today is ${fmtDate(d.today)}. ${can('reports.team') || can('reports.compare') || can('reports.management') ? 'Everything below is limited to your own work and the work of people reporting to you.' : 'Everything below is about your own work.'}`) + `
    <div class="bento">
    ${attentionCard}
    <section class="card bento-full go-to"><h2>Go to</h2>
      <div class="row"><a href="#/tasks?show=mine">My open tasks</a> · <a href="#/projects">Projects</a> · <a href="#/work?show=bugs">Bugs</a> · <a href="#/day">Log today</a></div>
    </section>
    <div class="bento-full role-panels" data-role-panels></div>
    <section class="card">
      <h2>Overall:&nbsp;<span data-count="${overallPct}">${overallPct}</span>% achieved</h2>
      <span class="bar"><i data-w="${overallPct}"></i></span>
      <p class="muted">${totalAchieved} achieved · ${totalPending} pending · ${d.overdue} overdue</p>
      <details class="how-counted"><summary class="muted small">How is this counted?</summary>
        <p class="muted small">Pending counts your open tasks, bugs and features. Needs attention also lists items due today, items that should have started, and reminders, so its count is different. Overdue items are listed under Needs attention.</p></details>
    </section>
    <section class="card bento-3"><h2>Pending and achieved, by type</h2>
      <div class="kpis">${items.map(r => kindTile(r.label, r)).join('')}</div>
      <p class="muted small">Tasks, bugs and features add up to the Overall total above. Project stages are in the Project stages table.</p>
    </section>
    <div class="bento-wide">${collapsible('Project stages',`<div class="scroll"><table><thead><tr><th>Stage</th><th>Not started</th><th>In progress</th><th>Completed</th></tr></thead><tbody>${stageRows || '<tr><td colspan="4" class="muted">No projects assigned to you.</td></tr>'}</tbody></table></div>`, false, `${d.projectStages.length} stages`)}</div>
    <div>${collapsible('Task status',`<div class="scroll"><table><thead><tr><th>Status</th><th>Tasks</th></tr></thead><tbody>${taskRows2}</tbody></table></div>`, false)}</div>
    ${d.people.length ? `<div class="bento-full">${collapsible(`People reporting to you (${d.people.length})`, `<div class="scroll"><table class="table-wide"><thead><tr><th>Name</th><th class="num">Pending tasks</th><th class="num">Pending bugs</th><th class="num">Pending features</th><th class="num">Overdue</th></tr></thead><tbody>${peopleRows}${everyoneRow}</tbody></table></div><p class="muted">The total counts your own items too, so it can be higher than the rows added together when one item has several people.</p>`, true)}</div>` : ''}
    </div>`;
  countUp(app);

  $$('[data-w]').forEach(el => { el.style.width = `${el.dataset.w}%`; });
  paintRolePanels();
}

// Where a person lands when they open the app at its address. Chosen from what the role can do:
// super admins (who see money) land on the dashboard; project managers and supervisors on Projects;
// everyone else who logs work on My day.
function startPage() {
  if (can('cost.view')) return 'home';
  if (can('projects.manage')) return 'projects';
  if (can('log.work')) return 'day';
  return 'home';
}

// Dashboard panels for the role. Each one loads on its own, so one failed call never blanks the page.
// Order: money first for super admins; for people with no project management, their own work before project health.
async function paintRolePanels() {
  const box = document.querySelector('[data-role-panels]');
  if (!box) return;
  const parts = [];
  if (can('cost.view')) parts.push(moneyPanel);
  if (!can('projects.manage')) parts.push(workPanel);
  if (projects.length) parts.push(healthPanel);
  if (can('projects.manage')) parts.push(workPanel);
  const html = await Promise.all(parts.map(async part => {
    try { return await part(); }
    catch (err) { return `<section class="card"><p class="muted">${esc(err.message)}</p></section>`; }
  }));
  if (!box.isConnected) return; // the person has left the dashboard
  box.innerHTML = html.join('');
  $$('[data-w]', box).forEach(el => { el.style.width = `${el.dataset.w}%`; });
}

// Super admin only: the money. Everyone else never sees a figure in money.
async function moneyPanel() {
  const c = await api('GET', '/api/admin/project-cost');
  const bleeding = c.projects.filter(p => p.status === 'bleeding');
  return `<section class="card">
    <div class="row between"><h2>Project Cost</h2><span class="muted">Total ${costMoney(c.totalCost)}</span></div>
    <p>${bleeding.length ? tag(`${bleeding.length} of ${c.projects.length} projects bleeding`, 'bad') : tag('No project is bleeding', 'ok')}</p>
    ${bleeding.length ? `<ul class="plain">${bleeding.slice(0, 5).map(p => `<li>${esc(p.name)} <span class="muted">${p.actualHours} h spent of ${p.plannedHours} h planned</span></li>`).join('')}</ul>` : ''}
    <p class="muted small">Only you see money. The full table is under <a href="#/users">Users</a>.</p>
  </section>`;
}

// Everyone who can see a project sees its health bar: hours spent against hours planned. No money.
// Bleeding projects are listed first.
async function healthPanel() {
  const rows = await Promise.all(projects.slice(0, 12).map(async p => ({ p, h: await api('GET', `/api/projects/${p.id}/hours`) })));
  rows.sort((a, b) => (b.h.status === 'bleeding') - (a.h.status === 'bleeding'));
  const bleedingCount = rows.filter(r => r.h.status === 'bleeding').length;
  return `<section class="card">
    <div class="row between"><h2>Project health</h2><span class="muted">${bleedingCount ? `${bleedingCount} bleeding` : 'All healthy'}</span></div>
    <ul class="plain health-list">${rows.map(({ p, h }) => {
      // With no planned hours there is no bar to measure against: say so, rather than showing an empty bar.
      if (!h.plannedHours) return `<li>
        <div class="row between"><a href="#/project/${p.id}">${esc(p.name)}</a>${h.status === 'bleeding' ? tag('Bleeding', 'bad') : tag('No hours planned', '')}</div>
        <small class="muted">${h.actualHours} h spent${h.status === 'bleeding' ? ' with nothing planned against it' : ' so far'}.</small></li>`;
      return `<li>
        <div class="row between"><a href="#/project/${p.id}">${esc(p.name)}</a>
          ${h.status === 'bleeding' ? tag('Bleeding', 'bad') : tag('Healthy', 'ok')}</div>
        <span class="bar small"><i data-w="${Math.min(100, h.percent)}"></i></span>
        <small class="muted">${h.actualHours} h spent of ${h.plannedHours} h planned</small></li>`;
    }).join('')}</ul>
    ${projects.length > 12 ? `<p class="muted small">Showing 12 of ${projects.length} projects. <a href="#/projects">See all projects</a></p>` : ''}
  </section>`;
}

// The open work assigned to the person, most recent first, with a link to each item.
async function workPanel() {
  const mineOpen = items.filter(i => i.assignees.some(a => a.userId === me.id) && !isResolved(i));
  return `<section class="card">
    <div class="row between"><h2>My open work (${mineOpen.length})</h2><a href="#/tasks?show=mine">See all my tasks →</a></div>
    ${mineOpen.length ? `<ul class="plain">${mineOpen.slice(0, 6).map(i => `<li><a href="#/item/${i.id}">${esc(i.type)}: ${esc(i.title)}</a>
      <span class="muted small">${esc(STATUS[i.status] || i.status)}</span></li>`).join('')}</ul>` : empty('Nothing assigned to you is open right now.')}
  </section>`;
}

// Numbers count up to their value when the page opens. Skipped for people who ask for reduced motion.
function countUp(root) {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  root.querySelectorAll('[data-count]').forEach(el => {
    const end = Number(el.dataset.count) || 0, start = performance.now();
    el.textContent = '0';
    const step = now => {
      const k = Math.min(1, (now - start) / 600);
      el.textContent = String(Math.round(end * (1 - Math.pow(1 - k, 3))));
      if (k < 1) requestAnimationFrame(step);
    };
    requestAnimationFrame(step);
  });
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
      const text = logF.elements.text, hours = logF.elements.hours, link = logF.elements.itemId;
      [text, hours, link].forEach(c => setFieldError(c, ''));
      const body = Object.fromEntries([...new FormData(logF)].filter(([, v]) => String(v).trim() !== ''));
      body.text = String(body.text ?? '').trim();
      if (!body.text) { setFieldError(text, 'Describe what you did. This field cannot be empty.'); text.focus(); return; }
      if (body.hours !== undefined && (!Number.isFinite(Number(body.hours)) || Number(body.hours) < 0 || Number(body.hours) > 24)) {
        setFieldError(hours, 'Enter hours from 0 to 24, such as 0.5, 1 or 8.'); hours.focus(); return;
      }
      if (body.kind === 'work' && !body.itemId) {
        setFieldError(link, 'Choose the item this work is for.'); link.focus(); return;
      }
      try {
        await api('POST', '/api/logs', body);
        toast('Logged');
        await refresh();
      } catch (err) { toast(err.message); }
    };
    // The kind selector and the Linked to field: the choice of Work makes the link required, as the hint says.
    logF.elements.itemId?.addEventListener('change', () => setFieldError(logF.elements.itemId, ''));
    logF.elements.hours?.addEventListener('input', () => setFieldError(logF.elements.hours, ''));
    logF.elements.text?.addEventListener('input', () => setFieldError(logF.elements.text, ''));
  }
  $$('[data-del-log]', root).forEach(b => {
    b.onclick = async () => {
      if (!(await askConfirm(`Delete this log entry${b.dataset.logText ? `: "${b.dataset.logText}"` : ''}? It cannot be undone.`, 'Delete'))) return;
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

// ---------- Backlog: every pending item, of any type, with who has it ----------
// The Backlog page lists all work that is not finished yet: the same filters as the sheet, with the tabs on top.
// New work is added from the Work menu. The filters live in the address, so a filtered list can be bookmarked or sent on.
async function viewTasks(_, params) {
  const labels = { open: 'Pending', mine: 'Assigned to me', assigned: 'I assigned', overdue: 'Overdue', aside: 'Kept aside', done: 'Done' };
  const show = Object.hasOwn(labels, params.get('show')) ? params.get('show') : 'open';
  const f = { client: '', project: '', person: '', type: '', stage: '', when: '', by: 'planned', from: '', to: '', q: '', ...Object.fromEntries(params) };
  const matching = items.filter(i => sheetMatch(i, f));
  const view = {
    open: matching.filter(i => !isResolved(i)),
    mine: matching.filter(i => i.assignees.some(a => a.userId === me.id) && !isResolved(i)),
    assigned: matching.filter(i => i.assignees.some(a => a.assignedBy === me.id)),
    aside: matching.filter(i => i.onHoldSince),
    overdue: matching.filter(i => isLate(i)),
    done: matching.filter(i => isResolved(i)),
  };
  const inTab = list => list.filter(i => stageMatch(i, f, false));
  const rows = inTab(view[show]).sort((a, b) => isLate(b) - isLate(a) || (a.dueDate || '9999').localeCompare(b.dueDate || '9999') || a.title.localeCompare(b.title));
  sprintsCache = (await api('GET', '/api/sprints')).sprints;

  const address = change => filterAddress('tasks', { ...f, show, ...change });
  app.innerHTML = pageHead('Backlog', 'Every pending item: features, bugs, enhancements, tasks, spikes, tech debt and announcements. Everyone can see who has each one. New work is added from the Work menu.') + `
    ${sheetFilterForm(f, [['feature', 'Features'], ['bug', 'Bugs'], ['enhancement', 'Enhancements'], ['task', 'Tasks'], ['subtask', 'Subtasks'], ['spike', 'Spikes'], ['tech_debt', 'Tech debt'], ['announcement', 'Announcements'], ['epic', 'Epics']], address({ client: '', project: '', person: '', type: '', stage: '', when: '', from: '', to: '', q: '' }), { types: 'Any type', stage: 'Any stage' })}
    <div class="tabs">${Object.entries(labels).map(([k, l]) => `<a href="${esc(address({ show: k }))}" class="${k === show ? 'on' : ''}">${l} (${inTab(view[k]).length})</a>`).join('')}</div>
    ${card(`${labels[show]} (${rows.length})`, rows.length ? workTable(rows) : empty('No items match these filters.'))}`;

  bindCommon();
  bindSheet(address);
}

// ---------- One item: feature, bug or task, with its timeline ----------
async function viewItem(id) {
  const r = await api('GET', `/api/items/${id}`);
  const item = r.item;
  const parent = item.parentId ? itemById(item.parentId) : null;
  const backLink = ['task', 'subtask'].includes(item.type) ? '#/tasks' : item.type === 'bug' ? '#/work?show=bugs' : '#/work?show=features';
  const logs = (await api('GET', `/api/logs?itemId=${id}`)).logs;
  const releases = (await api('GET', `/api/items/${id}/releases`)).rows;
  const [timer, files, past, tests] = await Promise.all([api('GET', `/api/items/${id}/timer`),
    api('GET', `/api/items/${id}/attachments`), api('GET', `/api/items/${id}/history`), api('GET', `/api/items/${id}/test-cases`)]);
  const base = item.buildsOnId ? itemById(item.buildsOnId) : null;
  const running = timer.people.filter(p => p.running).length;

  app.innerHTML = `
    <p><a href="${backLink}">← Back</a></p>
    <header class="page-head">
      <h1>${esc(item.title)}</h1>
      <div class="meta">${itemTags(item)} ${item.isAdditional ? tag('Additional feature', 'warn') : ''}
        ${item.severity ? tag(item.severity, `sev-${item.severity}`) : ''}${item.priority ? tag(`${item.priority} priority`) : ''}
        <small class="muted">${item.projectId ? `<a href="#/project/${item.projectId}">${esc(projectName(item.projectId))}</a>` : 'No project'} · ${dateRange(item)}${item.storyPoints ? ` · ${item.storyPoints} points` : ''}</small>
        ${historyButton(item.id, item.title)}</div>
    </header>
    ${item.onHoldSince ? `<div class="notice"><span class="grow"><b>Kept aside since ${fmtDT(item.onHoldSince)}</b><br>${esc(item.holdReason)}</span>
      ${can('work.edit') ? `<button type="button" data-act="resume" data-id="${item.id}">Take it up again</button>` : ''}</div>` : ''}
    <section class="card item-now">
      <dl class="times">
        <div><dt>Estimate</dt><dd>${fmtEstimate(timer.estimateMinutes)}</dd></div>
        <div><dt>Time spent</dt><dd>${clock(timer.totalSeconds, running)}</dd></div>
        <div class="big"><dt>Time left</dt><dd>${timer.estimateMinutes ? clock(timer.remainingSeconds, running, true) : '<span class="muted">No estimate</span>'}</dd></div>
      </dl>
      <div class="work-actions">${nextButtons(item)}${can('work.edit') && !isResolved(item) && !item.onHoldSince ? iconButton('aside', 'Keep this aside', `data-act="hold" data-id="${item.id}"`) : ''}</div>
      ${timer.people.length ? `<ul class="who-time">${timer.people.map(p => `<li><span class="person">${esc(p.name)}</span> ${clock(p.seconds, p.running ? 1 : 0)} ${p.running ? tag('working now', 'ok') : ''}</li>`).join('')}</ul>` : ''}
    </section>
    <section class="card"><h2>Where it is</h2>${stageStepper(past, item)}</section>
    ${testCasesCard(item, tests)}
    ${item.status === 'fixed' && can('work.edit') ? acceptanceCard(item) : ''}
    <section class="card"><h2>Details</h2><div class="prose">${esc(item.description) || (BRIEF.some(([key]) => item[key]) ? '' : '<span class="muted">No details yet.</span>')}</div>
      ${briefView(item)}
      ${parent ? `<p>Belongs to: <a href="#/item/${parent.id}">${esc(parent.title)}</a></p>` : ''}
      ${base ? `<p>Builds on: <a href="#/item/${base.id}">${esc(base.title)}</a></p>` : ''}
      <p class="muted">Created ${fmtDT(item.createdAt)}${item.fixedAt ? ` · Finished ${fmtDT(item.fixedAt)}` : ''}</p>
      ${can('work.edit') ? editItemForm(item) : ''}</section>
    ${card(`Files (${files.files.length})`, filesPanel(files.files))}
    ${card('Who is on this', assigneePanel(item))}
    ${item.type === 'feature' && r.bugs.length ? card(`Bugs and work under this feature (${r.bugs.length})`, workTable(r.bugs, { project: false })) : ''}
    ${item.type === 'task' ? card('Follow-ups', followUpList(r.followUps) + followUpForm(), '') : ''}
    ${collapsible('Every step and how long it took', timelineTable(r.timeline) + stepForm(item), false)}
    ${collapsible('Production release', releasePanel(item, releases), ['fixed', 'done'].includes(item.status))}
    ${can('work.edit') && item.projectId ? collapsible('AI drafts: business case and test cases', aiPanel(), false) : ''}
    ${collapsible(`Daily notes on this (${logs.length})`, logList(logs, false), false)}`;

  bindCommon();
  bindItemForms(item);
  bindReleases(item, releases);
  bindFiles(item.id);
  if (can('work.edit') && item.projectId) bindAi(item);
  bindTestCases(item, tests);
}

// ---------- AI drafts: a business case and test cases, written by the local model and kept only when accepted ----------
function aiPanel() {
  return `<p class="muted">The local AI model drafts a business case from this item and the items around it. Nothing is saved until you accept it, so check the draft first.</p>
    <div class="actions"><button type="button" class="ghost" data-ai-bc>Draft business case</button>
</div>
    <div data-ai-out></div>`;
}

function bindAi(item) {
  const out = $('[data-ai-out]');
  const bc = $('[data-ai-bc]');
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

}

// ---------- Test cases on one item, and the client's acceptance ----------
const TEST_LABEL = { 'not-run': 'Not run', pass: 'Passed', fail: 'Failed', blocked: 'Blocked' };
const TEST_TAG = { 'not-run': '', pass: 'ok', fail: 'bad', blocked: 'warn' };

function testCasesCard(item, data) {
  const s = data.summary;
  const edit = can('work.edit');
  const rows = data.tests.map(t => `<li class="test-case">
      <div class="grow"><b>${esc(t.title)}</b> ${tag(TEST_LABEL[t.status], TEST_TAG[t.status])}
        ${t.steps ? `<div class="prose">${esc(t.steps)}</div>` : ''}
        ${t.expected ? `<div class="muted">Expected: ${esc(t.expected)}</div>` : ''}
        <small class="muted">Added by ${esc(t.addedBy)}${t.tester ? ` · last run by ${esc(t.tester)}${t.testedAt ? `, ${fmtDT(t.testedAt)}` : ''}` : ''}</small></div>
      <div class="work-actions">
        <button type="button" class="small ok" data-result="${t.id}" data-status="pass">Pass</button>
        <button type="button" class="small bad" data-result="${t.id}" data-status="fail">Fail</button>
        <button type="button" class="small ghost" data-result="${t.id}" data-status="blocked">Blocked</button>
        ${edit ? `<button type="button" class="small ghost" data-test-edit="${t.id}">Edit</button><button type="button" class="small ghost" data-test-del="${t.id}">Remove</button>` : ''}
      </div></li>`).join('');
  return `<section class="card" id="test-cases"><div class="row between"><h2>Test cases (${s.total})</h2>
      <small class="muted">${s.passed} passed · ${s.failed} failed · ${s.blocked} blocked · ${s.notRun} not run</small></div>
    <p class="muted">The developer adds these, or drafts them with AI and edits them before saving. Testers add the ones they think of and run each one.
      Every test case must pass before this is certified for production.</p>
    ${edit && item.projectId ? `<div class="actions page-actions"><button type="button" class="ghost small" data-tc-ai>Draft with AI</button>
      <button type="button" class="small" data-tc-add>Add test case</button></div>` : ''}
    ${data.tests.length ? `<ul class="plain test-list">${rows}</ul>` : empty('No test cases yet.')}
  </section>`;
}

// The fields of one test case, filled in when there is a value to edit.
const testFields = (t = {}) => `${field('Title', `<input name="title" required maxlength="200" value="${esc(t.title || '')}">`)}
  ${field('Steps, one per line', `<textarea name="steps" rows="4" maxlength="5000">${esc(t.steps || '')}</textarea>`)}
  ${field('Expected result', `<input name="expected" maxlength="5000" value="${esc(t.expected || '')}">`)}`;

function acceptanceCard(item) {
  return `<section class="card" id="acceptance"><h2>Client acceptance</h2>
    <p class="muted">Record who at the client accepted this, and how. Then move it to “Accepted by the client”.</p>
    <form class="sheet-filter" id="accept-form">
      ${field('Accepted by', `<input name="by" required maxlength="200" placeholder="Name at the client">`)}
      ${field('How', `<input name="how" required maxlength="200" placeholder="for example: in writing, by email, in the meeting of 3 Dec">`)}
      ${field('Note', `<input name="note" maxlength="5000" placeholder="optional">`)}
      <div class="actions"><button>Record acceptance</button></div></form>
  </section>`;
}

function bindTestCases(item, data) {
  const ask = (title, fields, onSave) => openModal(title, fields, 'Save', async (_, form) => onSave(Object.fromEntries(new FormData(form))));
  const addTest = (body) => api('POST', `/api/projects/${item.projectId}/tests`, { ...body, itemId: item.id });

  $$('[data-result]').forEach(b => {
    b.onclick = () => {
      const status = b.dataset.status;
      const save = note => api('POST', `/api/tests/${b.dataset.result}/result`, { status, note }).then(() => { toast(`Recorded: ${TEST_LABEL[status]}`); return refresh(); });
      if (status === 'pass') return save('').catch(err => toast(err.message));
      openModal(`Mark ${TEST_LABEL[status].toLowerCase()}`, `${field('What went wrong?', '<textarea name="note" rows="3" maxlength="5000" required></textarea>', 'The developer reads this when the item comes back.')}`,
        'Save', async (_, form) => save(new FormData(form).get('note')));
    };
  });
  const addBtn = $('[data-tc-add]');
  if (addBtn) addBtn.onclick = () => ask('Add a test case', testFields(), d => addTest({ title: d.title, steps: d.steps, expected: d.expected }).then(() => { toast('Test case added'); return refresh(); }));
  $$('[data-test-edit]').forEach(b => {
    b.onclick = () => {
      const t = data.tests.find(x => x.id === b.dataset.testEdit);
      ask('Edit test case', testFields(t), d => api('PATCH', `/api/tests/${t.id}`, d).then(() => { toast('Saved. It has to be run again.'); return refresh(); }));
    };
  });
  $$('[data-test-del]').forEach(b => {
    b.onclick = async () => {
      if (!(await askConfirm('Remove this test case?'))) return;
      try { await api('DELETE', `/api/tests/${b.dataset.testDel}`); toast('Test case removed'); await refresh(); } catch (err) { toast(err.message); }
    };
  });

  const ai = $('[data-tc-ai]');
  if (ai) ai.onclick = async () => {
    ai.disabled = true;
    toast('Drafting test cases. The first run can take a minute while the model loads.');
    try {
      const { cases } = await api('POST', `/api/ai/items/${item.id}/test-cases`);
      // Each draft can be changed before it is saved. Only the ticked drafts are kept.
      openModal('Drafts from AI: change what you need, then save the ones to keep', `
        <div class="ai-drafts">${cases.map((c, n) => `<fieldset class="draft">
          <label class="check"><input type="checkbox" name="keep${n}" checked> Keep this one</label>
          ${field('Title', `<input name="t${n}" maxlength="200" value="${esc(c.title)}">`)}
          ${field('Steps, one per line', `<textarea name="s${n}" rows="3" maxlength="5000">${esc((c.steps || []).join('\n'))}</textarea>`)}
          ${field('Expected result', `<input name="e${n}" maxlength="5000" value="${esc(c.expected || '')}">`)}
        </fieldset>`).join('')}</div>`, 'Save the ones kept', async (_, form) => {
        const f = new FormData(form);
        const kept = cases.map((c, n) => n).filter(n => f.get(`keep${n}`) === 'on');
        if (!kept.length) throw new Error('Keep at least one draft.');
        for (const n of kept) {
          await addTest({ title: f.get(`t${n}`), steps: f.get(`s${n}`), expected: f.get(`e${n}`) });
        }
        toast(`Saved ${kept.length} test case${kept.length === 1 ? '' : 's'}`);
        await refresh();
      });
    } catch (err) { toast(err.message); }
    ai.disabled = false;
  };

  const accept = $('#accept-form');
  if (accept) accept.onsubmit = async e => {
    e.preventDefault();
    try {
      await api('POST', `/api/items/${item.id}/accept`, Object.fromEntries(new FormData(accept)));
      toast('Acceptance recorded. Move it to “Accepted by the client” when you are ready.');
      await refresh();
    } catch (err) { toast(err.message); }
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

// The fields each type must fill in. A feature needs acceptance criteria; a bug needs its steps, the expected and actual
// results and where it was seen. The server checks the same rules.
const REQUIRED_BRIEF = {
  feature: ['acceptanceCriteria'],
  bug: ['stepsToReproduce', 'expectedResult', 'actualResult', 'environment'],
};
// Announcements are news: the description says it all, so they get none of the build fields.
const NO_BRIEF = ['task', 'announcement'];

function briefFields(type, item = {}) {
  if (NO_BRIEF.includes(type)) return '';
  const required = REQUIRED_BRIEF[type] ?? [];
  return BRIEF.filter(([, , , only]) => !only || only === type).map(([key, label, help]) =>
    field(label, `<textarea name="${key}" rows="2" maxlength="5000" data-voice ${required.includes(key) ? 'required' : ''}>${esc(item[key] || '')}</textarea>`, help)).join('');
}

const briefValues = (d, type) => Object.fromEntries(
  BRIEF.filter(([, , , only]) => !only || only === type).map(([key]) => [key, d[key] ?? '']));

// Activity on hover: moving the pointer over an item's title in any list shows what has happened to that item.
const activityCard = document.createElement('div');
activityCard.className = 'activity-card';
activityCard.hidden = true;
document.body.appendChild(activityCard);

// Closes whenever the pointer leaves an item link, and also when the link disappears under it (a re-render or a
// navigation removes the element, so no mouseout fires), on scroll, on any click and on Escape.
const hideActivity = () => { activityCard.hidden = true; };
window.addEventListener('hashchange', hideActivity);
window.addEventListener('scroll', hideActivity, { passive: true });
document.addEventListener('click', hideActivity, true);
document.addEventListener('keydown', e => { if (e.key === 'Escape') hideActivity(); });

document.addEventListener('mouseover', async e => {
  const link = e.target.closest?.('a[href^="#/item/"]');
  if (!link) { hideActivity(); return; }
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
    <div class="multi-menu">${people.map(p => `<label class="check"><input type="checkbox" name="assignees" value="${p.id}" aria-label="${esc(p.name)}" ${selectedIds.includes(p.id) ? 'checked' : ''}> ${esc(p.name)}</label>`).join('')}</div>
  </details>`;
}

// Keeps the dropdown summary in step with the boxes ticked inside it.
// A stage tile opens its stage: the Stages section is opened, and the stage is brought into view.
document.addEventListener('click', e => {
  const tile = e.target.closest?.('[data-open-stage]');
  if (!tile) return;
  const id = tile.dataset.openStage;
  const target = document.querySelector(`[data-stage="${id}"], [data-stage-bugs="${id}"]`);
  if (!target) return;
  // The stage sits in the "Stages & documents" tab; switch to that tab if the target is in a hidden panel.
  const panel = target.closest('[data-panel]');
  if (panel?.hidden) openTab(panel.dataset.panel);
  for (let d = target.closest('details'); d; d = d.parentElement?.closest('details')) d.open = true;
  $$('.lc-step.selected').forEach(b => b.classList.remove('selected'));
  tile.classList.add('selected');
  target.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'center' });
});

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
        ${field('Stage', `<span>${tag(lifecycleLabel(item.status))}</span>`, 'Use the buttons at the top of the page to move it, so its checklist is answered.')}
        ${field('From date', `<input type="date" name="startDate" value="${esc(item.startDate || '')}" ${['task', 'subtask'].includes(item.type) ? 'required' : ''}>`)}
        ${field('To date', `<input type="date" name="dueDate" value="${esc(item.dueDate || '')}" ${['task', 'subtask'].includes(item.type) ? 'required' : ''}>`)}
      </div>
      <div class="grid2">${estimateField(item.estimateMinutes, false, item.type)}
        ${field('Why are the dates or the time changing?', '<input name="changeReason" maxlength="2000">', 'Kept in the history with the old and new values.')}</div>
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
        startDate: d.startDate, dueDate: d.dueDate, changeReason: d.changeReason || null,
        ...(canSetEstimate(item.type) ? { estimateMinutes: readEstimate(d) } : {}),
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
  app.innerHTML = pageHead('API integrations', 'The API integrations and suppliers the company works with. Each project uses one of them for one client.') + `
    ${can('projects.manage') ? collapsible('Add an API integration', `<form class="stack" data-new-product>
      <div class="grid2">
        ${field('Product name', '<input name="name" required maxlength="160" placeholder="e.g. Billing Suite">')}
        ${field('What it does', '<input name="description" maxlength="5000" data-voice>')}
      </div>
      <div class="actions"><button>Add product</button></div></form>`, true) : ''}
    ${card(`API integrations (${list.length})`, list.length ? `<div class="scroll"><table><thead><tr><th>API integration</th><th>Clients using it</th><th class="num">Projects</th><th></th></tr></thead><tbody>
      ${list.map(p => `<tr><td><b>${esc(p.name)}</b><div class="muted">${esc(p.description || '')}</div></td>
        <td>${p.clients.length ? p.clients.map(c => `<a class="person" href="#/client/${c.id}">${esc(c.name)}</a>`).join(' ') : '<span class="muted">No client yet</span>'}</td>
        <td class="num">${p.projects}</td>
        <td>${can('projects.manage') ? `<button class="ghost" data-edit-product="${p.id}">Edit</button>` : ''}</td></tr>`).join('')}</tbody></table></div>` : empty('No API integrations yet. Add the first one.'))}
    ${list.map(p => p.projectList.length ? collapsible(`${p.name}: ${p.projectList.length} project${p.projectList.length === 1 ? '' : 's'}`,
      `<ul class="plain">${p.projectList.map(x => `<li><a href="#/project/${x.id}"><b>${esc(x.name)}</b></a>
        ${x.deadline ? `<span class="muted">· deadline ${fmtDate(x.deadline)}</span>` : ''}
        <span class="muted">· client${x.clients.length === 1 ? '' : 's'}: ${x.clients.length ? x.clients.map(c => esc(c.name)).join(', ') : 'none yet'}</span></li>`).join('')}</ul>`, false) : '').join('')}`;
  bindVoice(app);
  onSubmit('[data-new-product]', async d => { await api('POST', '/api/products', { name: d.name, description: d.description || '' }); }, 'API integration added');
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
    ${collapsible('Question master', masterRows, false)}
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
  // "Key saved, ends 1234, set 12 Dec 2026 (40 days ago)", with a warning once it is older than the rotation period.
  const keyStatus = p => !p.keySaved ? tag('No key saved', '') :
    `${tag('Key saved', 'ok')} ends ${esc(p.keyLast4 || '????')} · ${p.keySetAt ? `set ${fmtDate(p.keySetAt.slice(0, 10))} (${p.keyAgeDays} days ago)` : 'set before dates were recorded'}
     ${p.keyStale ? tag('Rotate: older than 90 days', 'late') : ''}`;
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
      <div class="key-box">
        <p class="key-status">${keyStatus(p)}</p>
        <div class="grid2">
          ${field(p.needsKey ? 'API key' : 'API key (optional)', `<input type="password" name="key_${esc(p.key)}" maxlength="300" autocomplete="new-password" placeholder="${p.keySaved ? 'Saved. Leave blank to keep it.' : 'Paste the key'}">`,
            p.key === 'ollama' ? 'Only if your Ollama server asks for a password. Stored encrypted; never shown again.' : 'Stored encrypted. It is never shown again.')}
          <div class="field"><span class="lbl">Remove</span>
            <label class="inline"><input type="checkbox" name="clear_${esc(p.key)}"> Remove the saved key when you save</label></div>
        </div>
        ${p.keySaved ? `<div class="grid2">
          ${field('Rotate: new key', `<input type="password" name="rotate_${esc(p.key)}" maxlength="300" autocomplete="new-password" placeholder="Paste the replacement key">`,
            'Replacing a key stops the old one working straight away.')}
          <div class="field"><span class="lbl">Now</span>
            <div class="actions"><button type="button" class="ghost" data-rotate="${esc(p.key)}">Replace key</button>
              <button type="button" class="ghost bad" data-revoke="${esc(p.key)}">Remove key now</button></div></div>
        </div>` : ''}
      </div>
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

  $$('[data-rotate]').forEach(b => b.onclick = async () => {
    const input = document.querySelector(`[name="rotate_${b.dataset.rotate}"]`);
    if (!input.value.trim()) { toast('Paste the replacement key first.'); return; }
    if (!(await askConfirm('Replace this key? The old key stops working straight away.'))) return;
    try {
      await api('POST', `/api/admin/ai/keys/${b.dataset.rotate}`, { apiKey: input.value });
      toast('Key replaced. The old key no longer works.');
      await refresh();
    } catch (err) { toast(err.message); }
  });
  $$('[data-revoke]').forEach(b => b.onclick = async () => {
    if (!(await askConfirm('Remove this key now? Calls to that model will fail until a new key is added.'))) return;
    try { await api('DELETE', `/api/admin/ai/keys/${b.dataset.revoke}`); toast('Key removed'); await refresh(); }
    catch (err) { toast(err.message); }
  });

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
    'Save API integration',
    async d => api('PATCH', `/api/products/${p.id}`, { name: d.name, description: d.description || '' }));
}

// ---------- Projects: list ----------
// The Projects list as a table: the same facts as the cards, one project per row.
function projectTable(list) {
  if (!list.length) return '';
  return `<div class="scroll"><table class="work-table project-table"><thead><tr><th>Project</th><th>Client</th><th>Deadline</th><th>Tech stack</th><th>Stages</th><th>Tasks</th><th>Progress</th></tr></thead><tbody>
    ${list.map(p => `<tr data-search="${esc(`${p.name} ${p.techStack || ''} ${(p.clients || []).map(c => c.name).join(' ')}`.toLowerCase())}">
      <td><a href="#/project/${p.id}"><b>${esc(p.name)}</b></a></td>
      <td>${(p.clients || []).map(c => esc(c.name)).join(', ') || '<span class="muted">No client</span>'}</td>
      <td>${p.deadline ? `${fmtDate(p.deadline)}<br><small class="${p.daysLeft < 0 ? 'late' : 'muted'}">${p.daysLeft < 0 ? `${-p.daysLeft} days late` : `${p.daysLeft} days left`}</small>` : '<span class="muted">No deadline</span>'}</td>
      <td>${p.techStack ? esc(p.techStack) : '<span class="late">not recorded yet</span>'}</td>
      <td>${p.stagesDone}/${p.stagesTotal} done</td>
      <td>${p.tasksOpen} open${p.tasksOverdue ? ` · <span class="late">${p.tasksOverdue} overdue</span>` : ''}</td>
      <td><span class="bar small"><i data-w="${p.stagesTotal ? Math.round(100 * p.stagesDone / p.stagesTotal) : 0}"></i></span></td></tr>`).join('')}</tbody></table></div>`;
}

async function viewProjects(_, params) {
  const list = projects;
  const listView = params?.get('view') !== 'cards'; // the list is the default; ?view=cards shows the cards
  const productList = (await api('GET', '/api/products')).products;
  const clientList = can('projects.manage') ? (await api('GET', '/api/clients')).clients : [];
  app.innerHTML = pageHead('Projects', 'Start a project by naming it, choosing the API integration it uses and the client it is for. The client is known from day one.') + `
    ${can('projects.manage') ? collapsible('New project', `<form class="stack" data-new-project>
      <div class="grid3">
        ${field('Project name', '<input name="name" required maxlength="160">')}
        ${field('Deadline', '<input type="date" name="deadline" required>')}
        ${field('Planned hours (required)', '<input type="number" name="plannedHours" required min="0.5" step="0.5" max="10000" placeholder="e.g. 400">', 'The project manager enters the hours the whole project is planned for. Each feature added later adds its build hours.')}
        ${field('API integration (required)', `<select name="productId" required>${opts(productList.map(p => [p.id, p.name]), '', 'Choose an API integration')}</select>`,
          productList.length ? 'Every project uses one API integration.' : 'No API integrations yet. Add one on the API integrations page first.')}
      </div>
      <div class="grid2">
        ${field('Client', `<select name="clientId">${opts(clientList.map(c => [c.id, c.name]), '', 'Choose a client')}</select>`, 'You can also link the client later on the project page.')}
      </div>
      ${field('Description', '<textarea name="description" rows="6" maxlength="2000" data-voice placeholder="What the project is for, the scope, the client, and anything the team must know"></textarea>')}
      <div class="actions"><button>Create project</button></div>
    </form>`, false) : ''}
    <div class="tabs view-switch" role="group" aria-label="Choose a view">
      <a href="#/projects?view=cards" class="${listView ? '' : 'on'}" ${listView ? '' : 'aria-current="true"'}>Cards</a><a href="#/projects" class="${listView ? 'on' : ''}" ${listView ? 'aria-current="true"' : ''}>List</a></div>
    <div class="project-search"><label class="sr-only" for="project-search">Search projects</label>
      <input id="project-search" type="search" maxlength="100" placeholder="Search projects by name, client or tech stack" autocomplete="off"></div>
    ${listView ? projectTable(list) : ''}
    <div class="cards project-landing"${listView ? ' hidden' : ''}>${list.map((p, i) => `<a class="project-card tone-${i % 4}" href="#/project/${p.id}" data-search="${esc(`${p.name} ${p.techStack || ''} ${(p.clients || []).map(c => c.name).join(' ')}`.toLowerCase())}">
      <b>${esc(p.name)}</b>
      <span class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)} · ${p.daysLeft < 0 ? `<span class="late">${-p.daysLeft} days late</span>` : `${p.daysLeft} days left`}` : 'No deadline set'}</span>
      <span class="muted">Tech stack: ${p.techStack ? esc(p.techStack) : '<span class="late">not recorded yet</span>'}</span>
      <span>Stages ${p.stagesDone}/${p.stagesTotal} done · ${p.tasksOpen} tasks open${p.tasksOverdue ? ` · <span class="late">${p.tasksOverdue} overdue</span>` : ''}</span>
      <span class="bar"><i data-w="${p.stagesTotal ? Math.round(100 * p.stagesDone / p.stagesTotal) : 0}"></i></span>
    </a>`).join('') || empty('No projects yet.')}</div>
    <p class="muted project-none" id="project-none" hidden>No project matches. Clear the search to see them all.</p>`;

  bindCommon();
  // Filters the cards as you type. Nothing is sent to the server.
  const search = $('#project-search');
  search.oninput = () => {
    const words = search.value.trim().toLowerCase().split(/\s+/).filter(Boolean);
    let shown = 0;
    $$('[data-search]').forEach(card => {
      const hit = words.every(w => card.dataset.search.includes(w));
      card.hidden = !hit;
      if (hit) shown++;
    });
    $('#project-none').hidden = shown > 0;
  };
  // A deadline already in the past is allowed, but the person is warned at once that the project starts late.
  const deadline = $('[data-new-project] [name="deadline"]');
  if (deadline) {
    const hint = () => {
      const field = deadline.closest('.field');
      let note = field?.querySelector('[data-deadline-hint]');
      if (!note && field) { note = document.createElement('small'); note.dataset.deadlineHint = ''; note.className = 'late'; field.appendChild(note); }
      if (note) note.textContent = deadline.value && deadline.value < today() ? 'This deadline is already in the past, so the project starts late.' : '';
    };
    deadline.oninput = hint;
    deadline.onchange = hint;
  }
  onSubmit('[data-new-project]', async d => {
    await api('POST', '/api/projects', {
      name: d.name, description: d.description, deadline: d.deadline,
      productId: d.productId || null, clientId: d.clientId || null,
      plannedHours: Number(d.plannedHours) || null,
    });
  }, 'Project created with its eight stages');
}

// ---------- Project life cycle: where this project is across its stages ----------
// Each stage is done, in progress, or not started. The first stage that is not complete is the current one.
function projectLifecycleBar(stages) {
  const current = stages.find(s => s.status !== 'completed');
  const steps = stages.map(s => {
    const cls = s.status === 'completed' ? 'done' : s === current ? 'current' : 'todo';
    // Each tile opens its stage below (the Stages section), so the stage content is one click away.
    const next = s.status === 'completed' ? 'Open stage' : s === current && s.status !== 'in-progress' ? 'Start stage' : 'Open stage';
    return `<li><button type="button" class="lc-step ${cls}" data-open-stage="${s.id}" aria-label="${esc(s.name)}: ${next}">
      <span class="lc-dot">${s.status === 'completed' ? '✓' : s.order}</span>
      <span class="lc-name">${esc(s.name)}</span>
      <span class="lc-state">${s.status === 'completed' ? 'Completed' : s === current ? (s.status === 'in-progress' ? 'In progress' : 'Current') : 'Not started'}</span>
      <span class="lc-action">${next} →</span>
    </button></li>`;
  }).join('');
  const done = stages.filter(s => s.status === 'completed').length;
  return `<section class="card lifecycle">
    <div class="row between"><h2>Project life cycle</h2><span class="muted">${done} of ${stages.length} stages complete${current ? ` · now: ${esc(current.name)}` : ' · all stages complete'}</span></div>
    <ol class="lc-track">${steps}</ol>
  </section>`;
}

// ---------- One project: everything about it in collapsible sections ----------
async function viewProject(id, params) {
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
  // The sprints of every project, so the project's backlog can move work into one.
  sprintsCache = (await api('GET', '/api/sprints')).sprints;
  const projectItems = items.filter(i => i.projectId === id);
  // Costs are only fetched for people allowed to see them.
  const costs = can('costs.manage') ? await api('GET', `/api/projects/${id}/costs`) : null;
  const suppliers = can('costs.manage') ? (await api('GET', '/api/suppliers')).suppliers : [];
  const canManage = can('projects.manage');

  app.innerHTML = `<p><a href="#/projects">← All projects</a></p>
    <header class="page-head"><h1>${esc(p.name)}</h1>
      <p class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)} · ${daysLabel(p.deadline)}` : 'No deadline set'}</p>
      <p class="muted">Tech stack: ${detail.techStack ? esc(detail.techStack) : '<span class="late">not recorded yet. Write it in the project brief below.</span>'}</p></header>
    ${tabbed([
      ['overview', 'Overview', `${projectLifecycleBar(detail.stages)}
        <section class="card hours-health" data-hours-health="${id}"><p class="muted">Loading the hours…</p></section>
        ${collapsible('Forecast from real effort', forecastBlock(forecast), true, 'updates as work is finished, added or delayed')}
        ${collapsible('About and deadline', overviewBlock(p, canManage), true)}
        ${collapsible('API integration', productBlock(id, p.productId, delivery.products, canManage), true, 'what this project delivers')}
        ${collapsible('Sprints', `<p><a href="#/sprints?project=${id}">Open sprints and the backlog for this project →</a></p>`, false)}`],
      ['features', 'Features', featuresTab(id, p.productId, delivery.features, can('work.edit'))],
      ['changes', 'Bugs, tasks & news', changesTab(id)],
      ['board', 'Board', `${boardHtml(projectItems.filter(i => WORK_TYPES.includes(i.type)), id)}
        ${can('work.edit') ? collapsible('Move many items at once', lifecycleBoard(projectItems, lifecycle), false, 'tick several, then answer the checklist once') : ''}`],
      ['gantt', 'Gantt chart', `<section class="card">${ganttChart(projectItems, timeline)}</section>`],
      ['people', 'Team & clients', `${collapsible('Team and responsibilities', teamBlock(detail, canManage), true)}
        ${collapsible('Clients', clientRecordsBlock(id, detail.clients || [], clientRecords, canManage), true, 'linked client organisations')}
        ${collapsible('Project committee: who is responsible on the client side', committeeBlock(delivery.committee, can('work.edit')), true, 'project manager, end-user manager, beneficiary, sponsor')}
        ${collapsible('Portal logins: who sees this project in the portal', customerBlock(id, detail, customerList, projectCustomers, canManage), false)}`],
      ['stages', 'Stages & documents', `${collapsible('Workflow check: is the project ready to move on?', workflowBlock(delivery.workflow), true)}
        ${collapsible('Stages and procedures', stagesBlock(detail), true, 'eight steps, each with a questionnaire')}
        ${collapsible('Project document: requirements, approach and milestones', documentBlock(doc, id), false, 'what must be built, how, and the dates')}`],
      ['testing', 'Testing & reminders', `${collapsible('Test cases: testers check each case and discuss it', `${await testBlock(delivery)}${can('work.edit') ? collapsible('Add a test case', testFormHtml(projectItems), false) : ''}`, true, `${delivery.tests.summary.total} cases`)}
        ${collapsible('Reminders and client meetings', reminderBlock(delivery.reminders, can('work.edit')), true, 'deadlines, follow-ups and meetings')}
        ${collapsible('How each task and bug went, step by step', reportBlock(report), false, 'open one to see its timeline')}`],
      ...(costs || delivery.payments ? [['money', 'Costs & payments', `${costs ? collapsible('Costs and suppliers', costsBlock(costs, suppliers), true, 'what this project has cost') : ''}
        ${delivery.payments ? collapsible('Payment schedule for finance', paymentBlock(delivery.payments, can('costs.manage')), true, 'what the client owes, and when') : ''}`]] : []),
    ], params?.get('tab'))}`;

  bindCommon();
  bindDelivery(id, delivery);
  bindLifecycle();
  bindSprintMoves(app);
  bindBoard();
  bindDocument(id);
  bindProjectForms(id, detail);
  paintHoursHealth(id, canManage);
}

// The project's hours: the hours planned against the hours spent by the whole team. Everyone who can see the project sees
// the bar and whether it is healthy or bleeding. Only the project managers can change the planned hours. Money is never shown here.
async function paintHoursHealth(id, canManage) {
  const box = document.querySelector(`[data-hours-health="${id}"]`);
  if (!box) return;
  try {
    const h = await api('GET', `/api/projects/${id}/hours`);
    const bleeding = h.status === 'bleeding';
    const left = Math.abs(h.remainingHours).toFixed(1);
    // With no planned hours there is no bar to measure against: say so, and point the manager at the form below.
    const unplanned = !h.plannedHours;
    const headTag = bleeding ? tag(unplanned ? 'Bleeding: hours spent with nothing planned' : 'Bleeding: over the planned hours', 'bad')
      : unplanned ? tag('No hours planned', '') : tag('Healthy', 'ok');
    const summary = unplanned ? `${h.actualHours} h spent so far.` : `${h.actualHours} h spent of ${h.plannedHours} h planned`;
    const note = unplanned
      ? `Nothing is planned against this project yet. ${canManage ? 'Enter the planned hours below.' : 'A project manager sets them.'}`
      : `${bleeding ? `${left} h over the planned hours.` : `${left} h left to spend.`} Planned hours are the hours entered at onboarding plus the build hours of each feature and enhancement. Spent hours are the timers of every team member.`;
    box.innerHTML = `<div class="row between"><h2>Hours ${headTag}</h2>
        <span class="muted">${summary}</span></div>
      ${unplanned ? '' : `<span class="bar"><i data-w="${Math.min(100, h.percent)}"></i></span>`}
      <p class="muted small">${note}</p>
      ${canManage ? `<form class="row" data-planned-hours><label>Planned hours <input type="number" name="plannedHours" min="0.5" step="0.5" max="10000" value="${h.plannedHours}" required></label><button class="small">Save planned hours</button></form>` : ''}`;
    $$('[data-w]', box).forEach(el => { el.style.width = `${el.dataset.w}%`; });
    if (canManage) onSubmit(`[data-hours-health="${id}"] [data-planned-hours]`, async f => {
      await api('PATCH', `/api/projects/${id}/hours`, { plannedHours: Number(f.plannedHours) });
      await paintHoursHealth(id, canManage);
    }, 'Planned hours saved');
  } catch (err) {
    box.innerHTML = `<p class="muted">${esc(err.message)}</p>`;
  }
}

// The project's finish date, worked out from how long finished work of each type has really taken.
function forecastBlock(f) {
  if (f.status === 'nothing-to-forecast') {
    return `<p>${tag('Nothing to forecast', '')} There is no open work, so no finish date is given.</p>
      <p class="muted">Add tasks, features or bugs to the project and the forecast will appear here.</p>`;
  }
  const status = { 'on-track': tag('On track', 'ok'), 'at-risk': tag('At risk', 'late'), 'no-deadline': tag('No deadline set') }[f.status] || '';
  const margin = f.status === 'at-risk' ? ` · ${-f.slackDays} working days late`
    : f.status === 'on-track' && f.project.deadline ? ` · ${f.slackDays} working days to spare` : '';
  return `<p>${status} Forecast finish <b>${fmtDate(f.finish)}</b>${f.project.deadline ? ` against the deadline ${fmtDate(f.project.deadline)}` : ''}${margin}.</p>
    <p class="muted">${f.remainingDays} working days of work left, shared by ${f.team} developer${f.team === 1 ? '' : 's'} and lead${f.team === 1 ? '' : 's'}.
      Based on ${f.historyItems} finished item${f.historyItems === 1 ? '' : 's'} from the last year.</p>
    <p class="muted">How it is worked out: each open item gets the typical working days for its type, from finished items of that type in the last year. The total is shared across the team, and the finish date counts working days from today.</p>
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
        <td>${c.mainContact ? esc(c.mainContact) : '<span class="muted">Not set</span>'}</td>
        <td class="nowrap">${c.startDate || c.endDate ? `${c.startDate ? fmtDate(c.startDate) : '—'} to ${c.endDate ? fmtDate(c.endDate) : '—'}` : '<span class="muted">Not set</span>'}</td>
        <td>${esc(c.shortDescription || '—')}</td>
        <td>${canManage ? `<button class="ghost small" data-unlink-client="${c.clientId}">Unlink</button>` : ''}</td></tr>`).join('')}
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
      if (!(await askConfirm('Unlink this client from the project?'))) return;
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
      if (!(await askConfirm('Remove this cost?'))) return;
      try { await api('DELETE', `/api/costs/${b.dataset.delCost}`); toast('Cost removed'); await refresh(); } catch (err) { toast(err.message); }
    };
  });
  // A date that is only partly typed is not a cleared date: the person is asked to finish it, and nothing is saved.
  const dl = $('[data-deadline] [name="deadline"]');
  $('[data-deadline]')?.setAttribute('novalidate', '');
  dl?.addEventListener('input', () => setFieldError(dl, ''));
  // Picking a date saves it at once, so no separate Save click is needed (the first click after the picker closed was lost).
  dl?.addEventListener('change', () => { if (!dl.validity.badInput) $('[data-deadline]')?.requestSubmit(); });
  onSubmit('[data-deadline]', async (d, f) => {
    if (dl?.validity.badInput) { setFieldError(dl, 'Enter the full date, such as 1 Jan 2027, or clear the field to remove the deadline.'); dl.focus(); throw new Error('Finish the deadline date first.'); }
    setFieldError(dl, '');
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
      bugsBox.innerHTML = `<h3>Bugs raised in this stage (${bugs.length})</h3>${workTable(bugs, { project: false })}`;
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
  bindSprintMoves(app);
}

// A "Sprint" choice on a row of work: picking a sprint moves the item into it; "Keep in backlog" takes it out.
function bindSprintMoves(root = app) {
  $$('[data-to-sprint]', root).forEach(sel => {
    sel.onchange = async () => {
      try { await api('PATCH', `/api/items/${sel.dataset.toSprint}`, { sprintId: sel.value || null, clearSprint: !sel.value }); toast(sel.value ? 'Added to the sprint' : 'Kept in the backlog'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
}

function taskRowsForSprint(sprintId) {
  const list = items.filter(i => i.sprintId === sprintId);
  return list.length ? workTable(list, { project: false }) : empty('Nothing in this sprint yet. Move items here from the backlog.');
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
// Labels for the work types. A feature is the unit that is built, under an epic.
const TYPE_LABEL = { epic: 'Epic', feature: 'Feature', bug: 'Bug', enhancement: 'Enhancement', task: 'Task', subtask: 'Subtask', announcement: 'Announcement', spike: 'Spike', tech_debt: 'Tech debt' };

// Epics as a table, with the number of features under each.
function epicRows(epics, features) {
  if (!epics.length) return empty('No epics yet. An epic groups the features of one module.');
  return `<div class="scroll"><table><thead><tr><th>Epic</th><th>Project</th><th>Status</th><th>Features</th></tr></thead><tbody>
    ${epics.map(e => `<tr><td><a href="#/item/${e.id}">${esc(e.title)}</a>
      <small class="muted">${esc(e.assignees.map(a => a.name).join(', ') || 'Nobody yet')}${e.startDate ? ` · from ${fmtDate(e.startDate)}` : ''}</small></td><td>${esc(projectName(e.projectId))}</td>
      <td>${tag(STATUS[e.status] || e.status)}</td><td>${features.filter(f => f.parentId === e.id).length}</td></tr>`).join('')}</tbody></table></div>`;
}

// The epic > story > subtask tree for one project, shown on the project page.
function hierarchyBlock(projectItems) {
  const epics = projectItems.filter(i => i.type === 'epic');
  const stories = projectItems.filter(i => i.type === 'feature');
  const subtasks = projectItems.filter(i => i.type === 'subtask');
  if (!epics.length && !stories.length) return empty('No epics or features yet. Add an epic for each module, then the features under it.');
  const line = i => `<a href="#/item/${i.id}">${esc(i.title)}</a> ${tag(STATUS[i.status] || i.status, ['fixed', 'done'].includes(i.status) ? 'ok' : '')}`;
  const storyTree = (story) => {
    const subs = subtasks.filter(s => s.parentId === story.id);
    return `<li>${line(story)}${subs.length ? `<ul class="plain">${subs.map(s => `<li>${line(s)}</li>`).join('')}</ul>` : ''}</li>`;
  };
  const orphans = stories.filter(s => !s.parentId || !epics.some(e => e.id === s.parentId));
  return `<ul class="plain">${epics.map(e => {
    const mine = stories.filter(s => s.parentId === e.id);
    return `<li><b>Epic:</b> ${line(e)}${mine.length ? `<ul class="plain">${mine.map(storyTree).join('')}</ul>` : '<p class="muted">No features under this epic yet.</p>'}</li>`;
  }).join('')}${orphans.length ? `<li><b>Features without an epic</b><ul class="plain">${orphans.map(storyTree).join('')}</ul></li>` : ''}</ul>`;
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
        toast(`Imported ${data.created}: ${data.features} features, ${data.bugs} bugs, ${data.enhancements} enhancements, ${data.announcements} announcements`);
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
        ${multiField('user', 'Person', people.map(p => [p.id, p.name]), user, 'Everyone in this view')}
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
    const d = readFilterForm(form, ['user']);
    location.hash = filterAddress('morning', { from: d.from, to: d.to, scope: d.scope, user: d.user });
  };
}

// Search any feature, bug, enhancement or task by its text, with optional type and status filters.
async function viewSearch(_, params) {
  const q = params.get('q') || '';
  const type = params.get('type') || '';
  const status = params.get('status') || '';
  const query = new URLSearchParams({ ...(q ? { q } : {}), ...(type ? { type } : {}), ...(status ? { status } : {}) });
  const r = await api('GET', `/api/items/search?${query}`);
  const typeOptions = [['epic', 'Epic'], ['feature', 'Feature'], ['subtask', 'Subtask'], ['bug', 'Bug'], ['enhancement', 'Enhancement'], ['announcement', 'Announcement'], ['task', 'Task'], ['spike', 'Spike'], ['tech_debt', 'Tech debt']];
  const statusOptions = STAGES;
  app.innerHTML = pageHead('Search items', 'Find any feature, bug, enhancement or task by its title, details, acceptance criteria or steps.') + `
    <section class="card">
      <form class="sheet-filter" id="item-search">
        ${field('Search for', `<input type="search" name="q" value="${esc(q)}" placeholder="e.g. invoice, SSO, timeout">`)}
        ${multiField('type', 'Type', typeOptions, type, 'Any type')}
        ${multiField('status', 'Status', statusOptions, status, 'Any status')}
        <div class="actions"><button>Show</button></div>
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
    const d = readFilterForm(form, ['type', 'status']);
    location.hash = filterAddress('search', { q: d.q, type: d.type, status: d.status });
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
        ${multiField('user', 'Person', r.choices.map(c => [c.id, c.name]), user, 'Everyone I can see')}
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
    const d = readFilterForm(form, ['user']);
    location.hash = filterAddress('insights', { from: d.from, to: d.to, user: d.user });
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
      ${d[key] > 0 ? `<rect class="chart-bar" fill="url(#chartGrad)" x="${x + (slot - barWidth) / 2}" y="${top}" width="${barWidth}" height="${base - top}" rx="3"></rect>` : ''}</g>`;
  }).join('');
  return `<svg class="chart" viewBox="0 0 ${width} ${height}" role="img" aria-label="Column chart, highest value ${peak}">
    <defs><linearGradient id="chartGrad" x1="0" y1="0" x2="0" y2="1"><stop offset="0" class="chart-stop-top"></stop><stop offset="1" class="chart-stop-bottom"></stop></linearGradient></defs>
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
  // With no date in the address, the server picks today in its own time zone, so a browser in another zone
  // sees the same day that the sign-in was recorded on.
  const requested = params.get('date');
  const day = await api('GET', requested ? `/api/day?date=${requested}` : '/api/day');
  const date = day.date;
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

// ---------- Moving many items through the life cycle at once ----------
const lifecycleLabel = s => STATUS[s] || s;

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
  return `<form class="stack" data-move>${rows}
    ${projectItems.length ? `
      <div class="grid2">${field('Move the ticked items to', `<select name="to" required>${opts(lc.stages.filter(s => s.key !== 'open').map(s => [s.key, s.label]), '', 'Choose a stage')}</select>`,
        'You can move one item, or tick several. Each move goes one stage forward, or back to In development.')}</div>
      ${groups}
      <label class="check"><input type="checkbox" name="confirm"> ${esc(lc.procedureConfirmation)}</label>
      ${field('Reason, when sending work back', '<input name="note" maxlength="2000">', 'Needed only when work goes back to In development.')}
      <div class="actions"><button>Move ticked items</button></div>` : ''}</form>`;
}

function bindLifecycle() {
  const move = $('[data-move]');
  // A project with no work has no move form to bind (the form only has its "to" stage when there is work).
  const to = move && $('select[name="to"]', move);
  if (move && to) {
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
          itemIds: ids, to: to.value, answers, confirm: $('input[name="confirm"]', move).checked, note: move.elements.note.value,
        });
        toast(`${r.moved} item(s) moved to ${r.to}`);
        await refresh();
      } catch (err) {
        toast(err.message);
        if (err.missing?.length) toast(`Still to answer: ${err.missing.join(' ')}`);
      }
    };
  }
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
  return `<p>${current ? `API integration: <b>${esc(current.name)}</b>` : '<span class="muted">No API integration chosen yet.</span>'}</p>
    ${canManage ? `<form class="row" data-product-pick>
      ${field('API integration from the list', `<select name="productId">${opts(products.map(p => [p.id, p.name]), productId || '', 'Choose a product')}</select>`)}
      <button>Save API integration</button></form>` : ''}`;
}

function workflowBlock(w) {
  return `<p>${w.ready ? tag('Ready to move on', 'ok') : tag('Not ready yet', 'bad')}</p>
    <ul class="checklist">${w.checks.map(c => c.notApplicable
      ? `<li class="na"><span aria-hidden="true">–</span> ${esc(c.label)} ${tag('Not applicable', '')} <span class="muted">· ${esc(c.detail)}</span></li>`
      : `<li class="${c.ok ? 'done' : 'todo'}"><span>${c.ok ? '✓' : '○'}</span> ${esc(c.label)}${c.detail && !c.ok ? ` <span class="muted">· ${esc(c.detail)}</span>` : ''}</li>`).join('')}</ul>`;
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
    if (!(await askConfirm('Remove this person from the committee?'))) return;
    try { await api('DELETE', `/api/committee/${b.dataset.delCommittee}`); await refresh(); } catch (err) { toast(err.message); }
  });
  onSubmit('[data-add-committee]', async f => api('POST', `/api/projects/${id}/committee`, {
    role: f.role, name: f.name, phone: f.phone || '', email: f.email || '',
  }), 'Added to the committee');
  onSubmit('[data-product-pick]', async f => api('PATCH', `/api/projects/${id}`, f.productId ? { productId: f.productId } : { clearProduct: true }), 'API integration saved');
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
    if (!(await askConfirm('Remove this reminder?'))) return;
    try { await api('DELETE', `/api/reminders/${b.dataset.delReminder}`); await refresh(); } catch (err) { toast(err.message); }
  });
  onSubmit('[data-new-payment]', async f => api('POST', `/api/projects/${id}/payments`, {
    title: f.title, amount: Number(f.amount), currency: f.currency || 'INR', dueDate: f.dueDate, notes: f.notes || '',
  }), 'Payment scheduled');
  $$('[data-paid]').forEach(b => b.onclick = async () => {
    try { await api('POST', `/api/payments/${b.dataset.paid}/paid`, {}); toast('Marked paid'); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-del-payment]').forEach(b => b.onclick = async () => {
    if (!(await askConfirm('Remove this payment from the schedule?'))) return;
    try { await api('DELETE', `/api/payments/${b.dataset.delPayment}`); await refresh(); } catch (err) { toast(err.message); }
  });
}

// ---------- Dialogs ----------
// A dialog for adding or editing. It closes on Cancel or Escape, and refreshes the page after a successful save.
// Styled confirmation in the page, in place of the browser's confirm box. Resolves true only when the person confirms.
function askConfirm(message, label = 'Remove') {
  return new Promise(resolve => {
    const d = document.createElement('dialog');
    d.className = 'modal';
    d.innerHTML = `<form method="dialog" class="modal-body">
      <div class="modal-head"><h2>Please confirm</h2></div>
      <p class="confirm-text">${esc(message)}</p>
      <div class="actions modal-actions">
        <button type="button" class="ghost" data-no>Cancel</button>
        <button type="button" class="bad" data-yes>${esc(label)}</button>
      </div></form>`;
    document.body.appendChild(d);
    let answer = false;
    $('[data-no]', d).onclick = () => d.close();
    $('[data-yes]', d).onclick = () => { answer = true; d.close(); };
    d.addEventListener('close', () => { d.remove(); resolve(answer); });
    d.showModal();
    $('[data-no]', d).focus();
  });
}

// options.novalidate: the dialog's own checks give the messages, not the browser's tooltips.
function openModal(title, body, submitLabel, onSubmit, options = {}) {
  const d = document.createElement('dialog');
  d.className = 'modal';
  d.innerHTML = `<form method="dialog" class="modal-body" ${options.novalidate ? 'novalidate' : ''}>
    <div class="modal-head"><h2>${esc(title)}</h2></div>
    <div class="modal-fields stack">${body}</div>
    <p class="error modal-error" data-modal-error role="alert"></p>
    <div class="actions modal-actions">
      <button type="button" class="ghost" data-cancel>Cancel</button>
      <button>${esc(submitLabel)}</button>
    </div></form>`;
  document.body.appendChild(d);
  bindVoice(d);
  $('[data-cancel]', d).onclick = () => d.close();
  d.addEventListener('close', () => d.remove());
  const submit = $('.modal-actions button[type="submit"], .modal-actions button:not([type]):not([data-cancel])', d);
  $('form', d).onsubmit = async e => {
    e.preventDefault();
    // Errors stay inside the dialog, so the person can see what to fix while the dialog is open.
    const shown = $('[data-modal-error]', d);
    shown.textContent = '';
    // The button is off while the save runs, so a second click cannot save the same thing twice.
    if (submit) submit.disabled = true;
    try {
      await onSubmit(Object.fromEntries(new FormData(e.target)), e.target);
      d.close();
      toast('Saved');
      await refresh();
    } catch (err) { shown.textContent = err.message; }
    finally { if (submit) submit.disabled = false; }
  };
  d.showModal();
  return d;
}

const dateField = (name, value = '', label = '') => field(label, `<input type="date" name="${name}" value="${esc(value || '')}">`);

// ---------- Clients: the organisation record ----------
// The Clients list as a table: the same facts as the cards, one client per row.
function clientTable(list) {
  return `<div class="scroll"><table class="work-table client-table"><thead><tr><th>Client</th><th>Main contact</th><th>Linked projects</th></tr></thead><tbody>
    ${list.map(c => `<tr><td><a href="#/client/${c.id}"><b>${esc(c.name)}</b></a></td><td>${c.mainContact ? esc(c.mainContact) : '<span class="muted">Not set</span>'}</td><td>${c.projects} linked project${c.projects === 1 ? '' : 's'}</td></tr>`).join('')}</tbody></table></div>`;
}

async function viewClientList(_, params) {
  const list = (await api('GET', '/api/clients')).clients;
  const listView = params?.get('view') !== 'cards'; // the list is the default; ?view=cards shows the cards
  app.innerHTML = pageHead('Clients', 'Each client organisation, with its main contact, its contact and escalation list, and the projects it is linked to.') + `
    ${can('projects.manage') ? `<div class="actions page-actions"><button data-add-client>Add a client</button></div>` : ''}
    <div class="tabs view-switch" role="group" aria-label="Choose a view">
      <a href="#/clients?view=cards" class="${listView ? '' : 'on'}" ${listView ? '' : 'aria-current="true"'}>Cards</a><a href="#/clients" class="${listView ? 'on' : ''}" ${listView ? 'aria-current="true"' : ''}>List</a></div>
    ${listView ? (list.length ? clientTable(list) : empty('No clients yet. Add the first one.')) : `<div class="cards">${list.map(c => `<a class="project-card" href="#/client/${c.id}">
      <b>${esc(c.name)}</b>
      <span class="muted">Main contact: ${c.mainContact ? esc(c.mainContact) : 'Not set'}</span>
      <span>${c.projects} linked project${c.projects === 1 ? '' : 's'}</span>
    </a>`).join('') || empty('No clients yet. Add the first one.')}</div>`}`;
  const add = $('[data-add-client]');
  if (add) add.onclick = () => clientModal(null);
}

function clientModal(existing) {
  const c = existing || {};
  const body = `
    ${field('Client name', `<input name="name" required maxlength="160" value="${esc(c.name || '')}">`)}
    <div class="grid2">
      ${field('Main contact (leader)', `<input name="mainContact" maxlength="160" value="${esc(c.mainContact || '')}">`)}
      ${field('Phone', `<input name="phone" type="tel" maxlength="40" value="${esc(c.phone || '')}" placeholder="e.g. +91 98765 43210">`, 'Digits, with an optional + and spaces.')}
      ${field('Email', `<input name="email" type="email" maxlength="200" value="${esc(c.email || '')}">`)}
      ${field('Website', `<input name="website" type="url" maxlength="200" value="${esc(c.website || '')}" placeholder="e.g. https://www.example.com">`, 'Starts with http:// or https://')}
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
  if (existing) return openModal('Edit client', body, 'Save client', save, { novalidate: true });
  return openModal('Add a client', body, 'Add client', async d => {
    const created = await save(d);
    location.hash = `#/client/${created.id}`;
  }, { novalidate: true });
}

async function viewClient(id) {
  const d = await api('GET', `/api/clients/${id}`);
  const c = d.client;
  const canManage = can('projects.manage');
  const contactRows = d.contacts.length
    ? `<div class="scroll"><table><thead><tr><th>Escalation</th><th>Name</th><th>Role</th><th>Phone</th><th>Email</th><th></th></tr></thead><tbody>
      ${d.contacts.map(k => `<tr>
        <td>${k.escalationLevel ? tag(`Level ${k.escalationLevel}`, k.escalationLevel >= 3 ? 'bad' : k.escalationLevel === 2 ? 'sev-medium' : 'ok') : '<span class="muted">Not part of the escalation list</span>'}</td>
        <td>${esc(k.name)}</td><td>${esc(k.role || '—')}</td><td>${esc(k.phone || '—')}</td><td>${esc(k.email || '—')}</td>
        <td>${canManage ? `<button class="ghost small" data-del-contact="${k.id}">Remove</button>` : ''}</td></tr>`).join('')}
      </tbody></table></div>
      <p class="muted">Level 1 is called first. Escalate to level 2, then level 3, only when the level below cannot resolve it.</p>`
    : empty('No contacts yet. Add the people the team should call, and their escalation level.');

  const projectCards = d.projects.length
    ? d.projects.map(p => `<details class="section" open>
        <summary><span>${esc(p.name)}</span>
          <small class="muted">${p.startDate || p.endDate ? `${p.startDate ? fmtDate(p.startDate) : '—'} to ${p.endDate ? fmtDate(p.endDate) : '—'}` : 'Period not set'}${p.deadline ? ` · deadline ${fmtDate(p.deadline)}` : ''}</small></summary>
        <div class="section-body">
          <p>${esc(p.shortDescription || 'No short description yet.')}</p>
          ${canManage ? `<div class="actions">
            ${!p.startDate && !p.endDate ? `<button class="ghost" data-edit-link="${p.projectId}">Set period</button>` : ''}
            <button class="ghost" data-edit-link="${p.projectId}">Edit period and description</button>
            <button class="ghost" data-add-resp="${p.projectId}">Add responsibility</button>
            <button class="ghost small" data-unlink="${p.projectId}">Unlink project</button></div>` : ''}
          <h3>Responsibility matrix</h3>
          ${p.responsibilities.length
            ? `<div class="scroll"><table><thead><tr><th>Responsible for</th><th>Team owner</th><th>Client owner</th><th>Notes</th><th></th></tr></thead><tbody>
              ${p.responsibilities.map(r => `<tr><td>${esc(r.area)}</td><td>${esc(r.teamOwner || '—')}</td><td>${esc(r.clientOwner || '—')}</td><td>${esc(r.notes || '—')}</td>
                <td>${canManage ? `<button class="ghost small" data-del-resp="${r.id}">Remove</button>` : ''}</td></tr>`).join('')}
              </tbody></table></div>`
            : empty('No responsibilities recorded for this project yet.')}
        </div></details>`).join('')
    : empty('This client is not linked to any project yet.');

  app.innerHTML = `<p><a href="#/clients">← All clients</a></p>
    <header class="page-head"><div class="row between"><h1>${esc(c.name)}</h1>
      ${canManage ? '<div class="actions"><button class="ghost" data-edit-client>Edit client</button></div>' : ''}</div>
      <p class="muted">Main contact: ${c.mainContact ? esc(c.mainContact) : 'Not set'}</p></header>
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
    if (!(await askConfirm('Remove this contact?'))) return;
    try { await api('DELETE', `/api/clients/${id}/contacts/${b.dataset.delContact}`); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-edit-link]').forEach(b => b.onclick = () => {
    const p = d.projects.find(x => x.projectId === b.dataset.editLink);
    linkModal(id, p);
  });
  $$('[data-unlink]').forEach(b => b.onclick = async () => {
    if (!(await askConfirm('Unlink this project from the client? Its responsibilities stay on the project.'))) return;
    try { await api('DELETE', `/api/clients/${id}/projects/${b.dataset.unlink}`); await refresh(); } catch (err) { toast(err.message); }
  });
  $$('[data-add-resp]').forEach(b => b.onclick = () => responsibilityModal(b.dataset.addResp));
  $$('[data-del-resp]').forEach(b => b.onclick = async () => {
    if (!(await askConfirm('Remove this responsibility?'))) return;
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
    async d => {
      if (d.startDate && d.endDate && d.endDate < d.startDate) throw new Error('The end date must be after the start date.');
      return api('POST', `/api/clients/${clientId}/projects`, {
        projectId: existing ? existing.projectId : d.projectId,
        startDate: d.startDate || null, endDate: d.endDate || null, shortDescription: d.shortDescription || '',
      });
    });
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
      ${field('Architecture: the .NET Core solution and its databases (saved as text on this project)', `<textarea name="architecture" rows="4" maxlength="5000" data-voice placeholder="Solution layout, database design, integrations and hosting">${esc(doc.architecture || '')}</textarea>`,
        doc.workflow?.trim()
          ? 'Data-flow diagram (DFD): recorded. It is in the workflow section below.'
          : 'Data-flow diagram (DFD): not recorded yet. Describe it in the workflow section below.')}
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
    if (!(await askConfirm('Remove this milestone?'))) return;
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

  app.innerHTML = pageHead('Client logins', 'Who is responsible for what on the client side, how often we are in touch, and how escalations are going.') + `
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
      <h3>Open critical and high bugs</h3>${workTable(b.openCritical)}`;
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
    body = `<p class="muted">The projects are the same as the Dashboard's stage table for your scope.</p>
      <div class="scroll"><table><thead><tr><th>Project</th><th>Stage</th><th>Status</th><th>Planned</th><th>Consulted client</th><th>Timing agreed</th><th>Acceptance</th><th>Answered</th></tr></thead><tbody>
      ${s.rows.map(r => `<tr><td>${esc(r.project)}</td><td>${esc(r.stage)}</td><td>${tag(STAGE_STATUS[r.status])}</td>
        <td>${fmtDate(r.plannedStart)} – ${fmtDate(r.plannedEnd)}</td><td>${esc(r.consultedCustomer || '—')}</td><td>${esc(r.timingAgreed || '—')}</td>
        <td>${esc(r.acceptance)}</td><td>${bar(r.answeredPct)} ${r.answeredPct}%</td></tr>`).join('')}</tbody></table></div>`;
  } else if (tab === 'customers') {
    const c = await api('GET', '/api/reports/customers');
    body = `<p class="muted">A client with no contact for more than ${c.cadenceDays} days is marked overdue.
      This report covers clients who have a client login. Clients without a login are listed on the Clients page only.</p>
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
    const dayForm = $('[data-day-form]'); // the Operations tab has no day picker
    if (dayForm) dayForm.onsubmit = e => {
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

// The lead's briefing: the development questions for yesterday (the calendar day before today), and today's plan. Filter by person.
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
  if (!list.length) return empty('Nothing to report.');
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

const CONTROL_LABELS = { pass: 'In place', fail: 'Gap', 'no-data': 'No data yet', 'not-tracked': 'Not tracked', 'by-design': 'Enforced in code' };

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
  const all = (await api('GET', '/api/admin/users')).users;
  // Client logins are kept apart from staff, so they do not show in staff lists or the "Reports to" choices.
  const users = all.filter(u => u.role !== 'customer');
  const clientLogins = all.filter(u => u.role === 'customer');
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
    ${can('cost.view') ? '<section class="card project-cost" data-project-cost><p class="muted">Loading the cost…</p></section>' : ''}
    ${collapsible(`Client logins (${clientLogins.length})`, clientLogins.length
      ? `<p class="muted">These people sign in to the client portal. They see only the projects shared with them. Manage client logins on the Clients page.</p>
         <ul class="plain">${clientLogins.map(u => `<li>${esc(u.name)} <span class="muted">· ${esc(u.username)} · Client</span></li>`).join('')}</ul>`
      : '<p class="muted">No client logins yet.</p>', false)}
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
  paintProjectCost();
}

// The super admin's view of cost: each project's planned and spent hours, and the money they came to. Hourly costs are
// set per person here. Only the cost permission reaches this; nobody else is shown money.
const costMoney = v => Number(v || 0).toLocaleString('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 });
async function paintProjectCost() {
  const box = document.querySelector('[data-project-cost]');
  if (!box || !can('cost.view')) return;
  try {
    const c = await api('GET', '/api/admin/project-cost');
    box.innerHTML = `<div class="row between"><h2>Project cost in money</h2><span class="muted">Total ${costMoney(c.totalCost)}</span></div>
      <p class="muted">Cost is the hours on each project times each person's hourly cost. Nobody else sees these figures.</p>
      <div class="scroll"><table><thead><tr><th>Project</th><th class="num">Planned h</th><th class="num">Spent h</th><th>Health</th><th class="num">Cost</th></tr></thead><tbody>
      ${c.projects.map(p => `<tr><td>${esc(p.name)}</td><td class="num">${p.plannedHours}</td><td class="num">${p.actualHours}</td>
        <td>${p.status === 'bleeding' ? tag('Bleeding', 'bad') : tag('Healthy', 'ok')}</td><td class="num">${costMoney(p.cost)}</td></tr>`).join('')
        || '<tr><td colspan="5" class="muted">No projects with hours yet.</td></tr>'}</tbody></table></div>
      ${can('cost.manage') ? collapsible('Hourly cost of each person', `<div class="scroll"><table><thead><tr><th>Person</th><th class="num">Cost per hour</th></tr></thead><tbody>
        ${c.rates.map(r => `<tr><td>${esc(r.name)}</td><td class="num"><input type="number" min="0" step="0.01" data-hourly="${r.id}" value="${r.rate}" aria-label="Cost per hour for ${esc(r.name)}"></td></tr>`).join('')}
        </tbody></table></div>`, false) : ''}`;
    $$('[data-hourly]', box).forEach(input => input.addEventListener('change', async () => {
      try {
        await api('PATCH', `/api/admin/users/${input.dataset.hourly}`, { hourlyCost: Number(input.value) || 0 });
        toast('Hourly cost saved');
        await paintProjectCost();
      } catch (err) { toast(err.message); }
    }));
  } catch (err) {
    box.innerHTML = `<p class="muted">${esc(err.message)}</p>`;
  }
}

// The permissions grouped by module. Each module has an "i" that shows a short brief, and each permission explains itself on hover.
let permSeq = 0;
function permissionChecks(catalog, modules, isChecked, disabled) {
  return `<div class="perm-grid">${modules.map(m => {
    const perms = catalog.filter(p => p.module === m.name);
    if (!perms.length) return '';
    const id = `perm-brief-${++permSeq}`;
    return `<fieldset class="perm-module"><legend><span>${esc(m.name)}</span>
        <button type="button" class="icon-btn info" data-info aria-expanded="false" aria-controls="${id}" aria-label="What ${esc(m.name)} covers">
          <svg class="icon" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h.01"/></svg></button></legend>
      <p class="perm-brief" id="${id}" hidden>${esc(m.brief)}</p>
      <div class="perm-list">${perms.map(p => `<label class="check" title="${esc(p.explanation)}"><input type="checkbox" name="permissions" value="${p.key}" ${isChecked(p.key) ? 'checked' : ''} ${disabled ? 'disabled' : ''}> ${esc(p.label)}</label>`).join('')}</div>
    </fieldset>`;
  }).join('')}</div>`;
}
document.addEventListener('click', e => {
  const b = e.target.closest?.('[data-info]');
  if (!b) return;
  const brief = document.getElementById(b.getAttribute('aria-controls'));
  const open = b.getAttribute('aria-expanded') !== 'true';
  b.setAttribute('aria-expanded', String(open));
  if (brief) brief.hidden = !open;
});

// Starting points for a new role. Each template only ticks boxes; the person can change any of them.
const ROLE_TEMPLATES = {
  supervisor: { label: 'Supervisor', keys: ['log.work', 'team.view', 'attendance.manage', 'work.edit', 'tasks.assign', 'hours.update', 'projects.manage', 'stages.answer', 'stages.complete', 'sprints.manage', 'reports.own', 'reports.team', 'reports.management', 'reports.export'] },
  developer: { label: 'Developer', keys: ['log.work', 'work.edit', 'stages.answer', 'reports.own', 'ops.answer'] },
  tester: { label: 'Tester', keys: ['log.work', 'work.edit', 'stages.answer', 'reports.own', 'ops.answer'] },
  'project-manager': { label: 'Project manager', keys: ['log.work', 'team.view', 'work.edit', 'tasks.assign', 'projects.manage', 'stages.answer', 'stages.complete', 'sprints.manage', 'reports.own', 'reports.team', 'reports.management', 'reports.export'] },
};

// The role grid: one row per area, one column per action, and a Self or All scope per area.
// A cell with no permission behind it yet is greyed out and cannot be ticked.
const ACCESS_ACTIONS = [['view', 'View'], ['read', 'Read (add and read)'], ['update', 'Update'], ['delete', 'Delete'], ['export', 'Export']];
// Only the areas a role uses are shown by default. Hidden rows stay in the page, so saving keeps them.
function accessGrid(areas, granted, locked, startAll = false, scopes = new Map()) {
  const head = ACCESS_ACTIONS.map(([, label]) => `<th class="num">${esc(label)}</th>`).join('') + '<th>Records</th>';
  const rows = areas.map(a => {
    const have = granted.get(a.key) || [];
    const inUse = have.length > 0;
    const cells = ACCESS_ACTIONS.map(([act, label]) => {
      const spec = a.actions.find(x => x.action === act);
      if (!spec || !spec.keys.length) return '<td class="num"><span class="muted" title="Not available yet">—</span></td>';
      return `<td class="num"><input type="checkbox" name="grant" value="${a.key}|${act}" aria-label="${esc(label)}: ${esc(a.label)}" ${have.includes(act) ? 'checked' : ''} ${locked ? 'disabled' : ''}></td>`;
    }).join('');
    // Self (own records only) is offered only where the server enforces it. Every other area is always all records.
    const own = scopes.get(a.key) === 'self';
    const scopeCell = a.scopes.includes('self')
      ? `<td><select data-scope-area="${a.key}" aria-label="Records: ${esc(a.label)}" ${locked ? 'disabled' : ''}><option value="all" ${own ? '' : 'selected'}>All records</option><option value="self" ${own ? 'selected' : ''}>Own records only</option></select></td>`
      : '<td><span class="muted" title="Always all records">All</span></td>';
    return `<tr data-area-row="${a.key}" data-in-use="${inUse}" ${!startAll && !inUse ? 'hidden' : ''}><td>${esc(a.label)}</td>${cells}${scopeCell}</tr>`;
  }).join('');
  const used = areas.filter(a => (granted.get(a.key) || []).length).length;
  const showing = startAll ? 1 : 0;
  return `<div class="access-block">
    <p class="muted small"><span>${used} of ${areas.length} areas in use.</span>
      <button type="button" class="link" data-toggle-areas data-total="${areas.length}" data-showing="${showing}">${startAll ? 'Show only the areas in use' : `Show all ${areas.length} areas`}</button></p>
    <div class="scroll"><table class="access-grid"><thead><tr><th>Area</th>${head}</tr></thead><tbody>${rows}</tbody></table></div>
  </div>`;
}

function bindAccessGrids(root) {
  $$('[data-toggle-areas]', root).forEach(b => {
    b.onclick = () => {
      const showing = b.dataset.showing === '1';
      b.closest('.access-block').querySelectorAll('tr[data-area-row][data-in-use="false"]').forEach(r => { r.hidden = showing; });
      b.dataset.showing = showing ? '0' : '1';
      b.textContent = showing ? `Show all ${b.dataset.total} areas` : 'Show only the areas in use';
    };
  });
}

// The role's grid from the server: area -> actions granted, and area -> scope.
const grantMapOf = access => new Map((access || []).map(g => [g.area, g.granted]));
const scopeMapOf = access => new Map((access || []).map(g => [g.area, g.scope]));

// Reads the grid back: the actions ticked for each area, and the scope chosen for each area.
function readAccess(form) {
  const grants = {}, scopes = {};
  form.querySelectorAll('input[name="grant"]:checked').forEach(c => {
    const [area, act] = c.value.split('|');
    (grants[area] ||= []).push(act);
  });
  form.querySelectorAll('select[data-scope-area]').forEach(s => { scopes[s.dataset.scopeArea] = s.value; });
  return { grants, scopes };
}

// A template gives permission keys. The grid shows an action as granted when every key it needs is in the template.
function grantsFromKeys(areas, keys) {
  const have = new Set(keys);
  const grants = {};
  areas.forEach(a => a.actions.forEach(s => { if (s.keys.length && s.keys.every(k => have.has(k))) (grants[a.key] ||= []).push(s.action); }));
  return grants;
}

async function viewRoles() {
  const roles = (await api('GET', '/api/admin/roles')).roles;
  const { areas } = await api('GET', '/api/admin/permissions');
  app.innerHTML = pageHead('Roles', 'A role is a set of actions on each area: View, Read (add and read), Update, Delete and Export, with Self (own records) or All for each area. Everyone with a role gets exactly what its grid shows. The Administrator role always keeps everything.') + `
    ${roles.map(r => {
      const granted = grantMapOf(r.access);
      const count = [...granted.values()].reduce((n, list) => n + list.length, 0);
      return `<section class="card">
      <h2>${esc(r.name)} ${r.isBuiltIn ? tag('built in', '') : tag('custom', 'ok')} <small class="muted">${r.users} ${r.users === 1 ? 'person' : 'people'}</small></h2>
      <p class="muted">${esc(r.description)}</p>
      <form class="stack" data-role-form="${r.key}">
        ${collapsible('What this role can do', accessGrid(areas, granted, r.key === 'admin', false, scopeMapOf(r.access)), false, `${count} actions on`)}
        <div class="row">${r.key === 'admin' ? '<span class="muted">The Administrator role cannot be reduced.</span>' : '<button>Save role</button>'}
          ${!r.isBuiltIn && r.users === 0 ? `<button class="bad" type="button" data-delete-role="${r.key}">Delete role</button>` : ''}</div>
      </form>
    </section>`;
    }).join('')}
    ${collapsible('Create a role', `<form class="stack" data-new-role>
      <div class="grid3">
        ${field('Role name', '<input name="name" required maxlength="120" placeholder="e.g. QA lead">')}
        ${field('Short key (letters, digits, dashes)', '<input name="key" required pattern="[a-z0-9-]{3,64}" placeholder="qa-lead">')}
        ${field('What it is for', '<input name="description" maxlength="500">')}
      </div>
      ${field('Start from a template', `<select data-template>${opts([['', 'Start from scratch'], ...Object.entries(ROLE_TEMPLATES).map(([k, t]) => [k, t.label])], '')}</select>`, 'A template fills the grid for that job. You can still change any cell.')}
      ${collapsible('What this role can do', accessGrid(areas, new Map(), false), false)}
      <div class="actions"><button>Create role</button></div>
    </form>`, false)}`;

  bindVoice(app);
  bindAccessGrids(app);
  const newRole = $('[data-new-role]');
  newRole.querySelector('[data-template]').onchange = e => {
    const t = ROLE_TEMPLATES[e.target.value];
    if (!t) return;
    const grants = grantsFromKeys(areas, t.keys);
    newRole.querySelectorAll('input[name="grant"]').forEach(c => {
      const [area, act] = c.value.split('|');
      c.checked = (grants[area] || []).includes(act);
    });
    newRole.querySelectorAll('tr[data-area-row]').forEach(r => { if (r.querySelector('input:checked')) r.hidden = false; });
    const name = newRole.querySelector('input[name="name"]');
    const key = newRole.querySelector('input[name="key"]');
    if (!name.value) name.value = t.label;
    if (!key.value) key.value = e.target.value;
  };
  $$('[data-role-form]').forEach(f => {
    f.onsubmit = async e => {
      e.preventDefault();
      try { await api('PATCH', `/api/admin/roles/${f.dataset.roleForm}`, { access: readAccess(f) }); toast('Role saved'); await refresh(); }
      catch (err) { toast(err.message); }
    };
  });
  $$('[data-delete-role]').forEach(b => {
    b.onclick = async () => {
      if (!(await askConfirm('Delete this role?'))) return;
      try { await api('DELETE', `/api/admin/roles/${b.dataset.deleteRole}`); toast('Role deleted'); await refresh(); } catch (err) { toast(err.message); }
    };
  });
  onSubmit('[data-new-role]', async (d, f) => {
    await api('POST', '/api/admin/roles', { key: d.key, name: d.name, description: d.description, access: readAccess(f) });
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
      ${multiField('type', 'Type', [['item', 'Tasks and bugs'], ['user', 'Users'], ['project', 'Projects'], ['stage', 'Stages'], ['role', 'Roles'], ['escalation', 'Escalations'], ['export', 'Exports']], type, 'All')}
      <button>Show</button></form></section>
    ${card(`${events.length} events`, `<div class="scroll"><table><thead><tr><th>When</th><th>Who</th><th>What</th><th>Type</th><th>Detail</th></tr></thead><tbody>
      ${events.map(e => `<tr><td>${fmtDT(e.at)}</td><td>${esc(personName(e.actorId) || 'System')}</td><td>${esc(e.action)}</td><td>${esc(e.entityType)}</td><td>${esc(e.detail)}</td></tr>`).join('') || '<tr><td colspan="5" class="muted">No events in this range.</td></tr>'}
      </tbody></table></div>`)}`;

  const f = $('#audit-filter');
  f.onsubmit = e => { e.preventDefault(); const d = readFilterForm(f, ['type']); location.hash = filterAddress('audit', { from: d.from, to: d.to, type: d.type }); };
}

// ---------- Client portal ----------
// My projects as a table: the same facts as the cards, one project per row.
// A red tag for a project past its deadline, an amber one for a deadline within the next 7 days.
function deadlineTag(deadline) {
  if (!deadline) return '';
  const n = daysBetween(today(), deadline);
  if (n < 0) return tag(`${-n} day${n === -1 ? '' : 's'} overdue`, 'bad');
  if (n <= 7) return tag(n === 0 ? 'Due today' : `Due in ${n} day${n === 1 ? '' : 's'}`, 'warn');
  return '';
}

function portalTable(list) {
  return `<div class="scroll"><table class="work-table portal-table"><thead><tr><th>Project</th><th>Deadline</th><th>Stages complete</th><th>Progress</th><th>Open issues</th></tr></thead><tbody>
    ${list.map(p => `<tr><td><a href="#/project/${p.id}"><b>${esc(p.name)}</b></a></td>
      <td>${p.deadline ? `${fmtDate(p.deadline)} ${deadlineTag(p.deadline)}` : '<span class="muted">No deadline set</span>'}</td>
      <td>${p.stagesDone} of ${p.stagesTotal}</td>
      <td><span class="bar small"><i data-w="${p.stagesTotal ? Math.round(100 * p.stagesDone / p.stagesTotal) : 0}"></i></span></td>
      <td>${p.issuesOpen}</td></tr>`).join('')}</tbody></table></div>`;
}

async function viewPortal(_, params) {
  const list = (await api('GET', '/api/portal/projects')).projects;
  const listView = params?.get('view') !== 'cards'; // the list is the default; ?view=cards shows the cards
  app.innerHTML = pageHead('My projects', 'Follow your projects, accept each stage, and tell us about problems by typing or speaking.') + `
    <div class="tabs view-switch" role="group" aria-label="Choose a view">
      <a href="#/portal?view=cards" class="${listView ? '' : 'on'}" ${listView ? '' : 'aria-current="true"'}>Cards</a><a href="#/portal" class="${listView ? 'on' : ''}" ${listView ? 'aria-current="true"' : ''}>List</a></div>
    ${listView ? (list.length ? portalTable(list) : empty('No projects have been shared with you yet.')) : `<div class="cards">${list.map(p => `<a class="project-card" href="#/project/${p.id}">
      <b>${esc(p.name)}</b>
      <span class="muted">${p.deadline ? `Deadline ${fmtDate(p.deadline)}` : 'No deadline set'} ${deadlineTag(p.deadline)}</span>
      <span>Stages ${p.stagesDone} of ${p.stagesTotal} complete · ${p.issuesOpen} open issue(s)</span>
    </a>`).join('') || empty('No projects have been shared with you yet.')}</div>`}`;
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
  // Changing the password ends every session, this one included, so the next step is a fresh login with the new password.
  $('[data-pass]').onsubmit = async e => {
    e.preventDefault();
    try {
      await api('POST', '/api/auth/change-password', Object.fromEntries(new FormData(e.target)));
      writeToken(null);
      showLogin('Your password was changed. Log in with the new password.');
    } catch (err) { toast(err.message); }
  };
}

start();
