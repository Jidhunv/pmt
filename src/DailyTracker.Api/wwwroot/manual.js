// The user manual: a menu page that explains the whole flow, from planning to post-implementation.
// Written for everyone who uses the tracker: team members, testers, managers and administrators.
// Static content only. Nothing here comes from the server, so it always loads, and nothing here is typed by users.

const MANUAL_PHASES = [
  { n: 1, name: 'Planning', stages: 'Requirements gathering starts the project', who: 'Manager, client', does: 'Name the project, choose the API integration and the client, set the deadline, and write the tech stack.' },
  { n: 2, name: 'Gathering', stages: 'Requirements gathering', who: 'Manager, client, analyst', does: 'Agree what to build with the client. Send the requirements by email and record the client\'s approval.' },
  { n: 3, name: 'Planning (design)', stages: 'Design and planning', who: 'Manager, lead', does: 'Agree the plan, milestones and dates. Email the plan and record the client\'s approval.' },
  { n: 4, name: 'Execution', stages: 'Development, Internal testing, User acceptance testing', who: 'Developers, testers, client', does: 'Build the features, fix the bugs, test every case, then let the client test it (UAT).' },
  { n: 5, name: 'Closing and deployment', stages: 'Pre-production, Production release', who: 'Developers, lead, client', does: 'Rehearse the deployment, get go-live approval, deploy to production and record the release.' },
  { n: 6, name: 'Post-implementation', stages: 'Post-implementation support', who: 'Support team, client', does: 'Watch the system after go-live, write lessons learned, and confirm closure with the client.' },
];

const MANUAL_WORK = [
  ['To do', 'Open', 'Recorded, not started.'],
  ['In development', 'In progress', 'Someone is building it. Timers run here.'],
  ['Sandbox', 'Ready for test', 'Developer has handed it to testers. Test cases must exist.'],
  ['Testing', 'In test', 'Testers run every test case and record pass or fail.'],
  ['Delivered', 'Fixed', 'Every test case has passed. It is certified for production.'],
  ['Accepted by the client', 'Done', 'The client has accepted it in writing. The item is closed.'],
];

const MANUAL_SECTIONS = [
  ['start', 'Getting started'],
  ['lifecycle', 'The project lifecycle'],
  ['user', 'Create a user'],
  ['roles', 'Roles and what each person sees'],
  ['product', 'API integrations'],
  ['project', 'Create a project'],
  ['hours', 'Planned hours and project health'],
  ['client', 'Link a project to a client'],
  ['inclusions', 'Project inclusions and documents'],
  ['report', 'Report a feature, bug, enhancement, spike or tech debt'],
  ['types', 'Work types and the backlog'],
  ['stages', 'How work moves through its stages'],
  ['checklist', 'Developer checklist for each stage'],
  ['timers', 'Timers, My day and the two-hour check'],
  ['deploy', 'Deployment and post-implementation checks'],
  ['faq', 'Questions people ask'],
];

// A simple data flow: who sends what to which part of the tracker, and where it is kept.
const MANUAL_FLOW = [
  ['Manager and client', 'Projects, API integrations, clients, requirements'],
  ['Developer', 'Work, timers, daily log, test cases'],
  ['Tester', 'Test results, bugs, certification'],
  ['Tracker', 'Stores everything and checks each stage before it moves on'],
  ['Reports and dashboard', 'Read from the same records, so every number agrees'],
];

function manualStep(text) { return `<li>${text}</li>`; }

async function viewManual() {
  const phases = MANUAL_PHASES.map(p => `<li class="manual-phase">
      <span class="manual-num">${p.n}</span>
      <div><b>${esc(p.name)}</b><br><small class="muted">App stages: ${esc(p.stages)}</small><br>
      <small><b>Who:</b> ${esc(p.who)}</small><br>${esc(p.does)}</div></li>`).join('');

  const work = MANUAL_WORK.map(([label, status, means]) => `<li class="manual-box">
      <b>${esc(label)}</b><small class="muted">status: ${esc(status)}</small><span>${esc(means)}</span></li>`).join('');

  const flow = MANUAL_FLOW.map(([who, data]) => `<li class="manual-box"><b>${esc(who)}</b><span>${esc(data)}</span></li>`).join('');

  app.innerHTML = pageHead('User manual', 'How the tracker works, from the first plan to the work after go-live. Use the contents to jump to a section.') + `
    <nav class="card manual-contents" aria-label="Contents">
      <h2>Contents</h2>
      <ol>${MANUAL_SECTIONS.map(([id, title]) => `<li><a href="#manual-${id}">${esc(title)}</a></li>`).join('')}</ol>
    </nav>

    <section class="card" id="manual-start"><h2>Getting started</h2>
      <ol class="plain">
        ${manualStep('Open the tracker in your browser at the address your administrator gave you. If the address changes, your administrator will send the new one.')}
        ${manualStep('Log in with the username and password you were given. Change the password from your name in the top right corner.')}
        ${manualStep('After you log in, you land on the page for your role: super admins on the Dashboard, people who manage projects on Projects, and everyone else on My day. The Dashboard is always one click away at the top.')}
        ${manualStep('The menu at the top holds <b>My day</b>, <b>Backlog</b>, <b>Projects</b> and <b>Clients</b>, and three submenus: <b>Work</b> (features, bugs, enhancements, announcements, spikes, tech debt, sprints, search), <b>Reports</b> (team day, morning report, time, insights, reports) and <b>Settings</b> (users, roles, client logins, checklists, AI models, API integrations, audit trail). <b>User manual</b> is the last item. Open the submenu, then the page.')}
        ${manualStep('Top right: the attendance timer shows how long you have been logged in today. A running work timer appears next to it. Click either one to open My day, where you start, pause and stop work.')}
        ${manualStep('Use the Dark mode or Light mode button at the top right to switch the colour theme. The first visit follows the setting of this computer.')}
      </ol>
    </section>

    <section class="card" id="manual-lifecycle"><h2>The project lifecycle</h2>
      <p>Every project goes through six phases. The tracker records each stage, and a stage cannot start until the one before it is complete.</p>
      <ol class="manual-flow">${phases}</ol>
      <h3>Data flow</h3>
      <p class="muted">Who sends what to the tracker, and what the tracker does with it.</p>
      <ul class="manual-flowline">${flow}</ul>
      <h3>How a work item moves</h3>
      <ol class="manual-flowline">${work}</ol>
    </section>

    <section class="card" id="manual-user"><h2>Create a user</h2>
      <ol class="plain">
        ${manualStep('Go to <b>Settings → Users</b>. Choose <b>Add a person</b>.')}
        ${manualStep('Enter the name, a username and a starting password of at least 12 characters.')}
        ${manualStep('Choose the role. A role decides what the person can see and do. See <b>Settings → Roles</b>.')}
        ${manualStep('Set <b>Reports to</b> if the person has a manager. A manager sees the work of the people who report to them.')}
        ${manualStep('Tell the person the starting password. They should change it on the first login from their name in the top right corner.')}
      </ol>
    </section>

    <section class="card" id="manual-roles"><h2>Roles and what each person sees</h2>
      <ol class="plain">
        ${manualStep('<b>Settings → Roles</b> lists the roles. Each role card shows how many boxes are ticked, for example “18 of 24 on”. Press <b>Permissions</b> to see and change them.')}
        ${manualStep('To make a new role, open <b>Create a role</b>. Pick a template to start from (supervisor, developer, tester or project manager), or start from scratch. Change any box, then press <b>Create role</b>.')}
        ${manualStep('The super admin role keeps everything and cannot be reduced. Keep it to one or two people.')}
      </ol>
    </section>

    <section class="card" id="manual-product"><h2>API integrations</h2>
      <p>The <b>API integrations</b> list (Settings → API integrations) holds the suppliers and external services the company works with. Each project uses one of them for one client. Add the API integration before you create the project.</p>
    </section>

    <section class="card" id="manual-project"><h2>Create a project</h2>
      <ol class="plain">
        ${manualStep('Go to <b>Projects</b> and open <b>New project</b>.')}
        ${manualStep('Enter the <b>project name</b>, the <b>deadline</b>, the <b>API integration</b> (required) and, if you have it now, the <b>client</b>.')}
        ${manualStep('Click <b>Create project</b>. The project is created with its eight stages, and each stage has its questions and checks.')}
        ${manualStep('Open the project and write the <b>tech stack</b> in its brief (the languages, frameworks, database and hosting). <b>Development cannot start until the tech stack is written.</b>')}
        ${manualStep('Answer the stage questions in order, starting with Requirements gathering.')}
      </ol>
    </section>

    <section class="card" id="manual-hours"><h2>Planned hours and project health</h2>
      <p>Each project has planned hours. The project manager enters them when the project is set up, and the project page shows them under Hours. Each feature or enhancement adds its build hours, so the planned total grows as work is added.</p>
      <ol class="plain">
        ${manualStep('Spent hours are the timers of everyone on the team who works on the project.')}
        ${manualStep('A project is <b>healthy</b> while spent hours are within the plan, and <b>bleeding</b> once they go over. The bar on the project page and the Project health panel on the Dashboard show which.')}
        ${manualStep('A project with no planned hours says “No hours planned” until a manager enters them. Its spent hours are still counted.')}
        ${manualStep('Cost is never shown on a project page. Only super admins see it, in the <b>Project Cost</b> panel on the Dashboard, and under Settings → Users.')}
      </ol>
    </section>

    <section class="card" id="manual-client"><h2>Link a project to a client</h2>
      <ol class="plain">
        ${manualStep('Open the <b>client</b> under <b>Clients</b>, or the project page, and choose <b>Link a project</b>.')}
        ${manualStep('Pick the project. Set the period (start and end). The end date must be after the start date; the dialog says so if it is not.')}
        ${manualStep('Add a short description if useful. Save the link. The client\'s contacts are copied into the project\'s committee, which you can change for this project.')}
      </ol>
      <p class="muted">A client who needs to see their projects can be given a portal login from the client page. They see only their own projects and issues.</p>
    </section>

    <section class="card" id="manual-inclusions"><h2>Project inclusions and documents</h2>
      <p>The project page holds what the project includes:</p>
      <ul class="plain">
        <li><b>Description</b>: what the project is for, its scope and anything the team must know.</li>
        <li><b>Brief</b>: the tech stack, business case and architecture.</li>
        <li><b>Milestones and stages</b>: what is included in each stage, with its questions and checks.</li>
        <li><b>Committee</b>: the people on the project and their responsibilities.</li>
      </ul>
    </section>

    <section class="card" id="manual-report"><h2>Report a feature, bug, enhancement, spike or tech debt</h2>
      <ol class="plain">
        ${manualStep('Go to <b>Work</b> and press the button for the type: <b>Feature</b>, <b>Bug</b>, <b>Enhancement</b>, <b>Announcement</b>, <b>Epic</b>, <b>Spike</b>, <b>Tech debt</b>, or <b>Additional feature</b>.')}
        ${manualStep('Choose the <b>project</b> first. A bug or enhancement can only belong to a feature of that project.')}
        ${manualStep('Give a clear title and a <b>description</b>. Every item needs a description.')}
        ${manualStep('A <b>feature</b> needs its <b>acceptance criteria</b>: how everyone will know it is finished.')}
        ${manualStep('A <b>bug</b> belongs to a feature, and needs its steps to reproduce, the expected and actual results, the environment and how bad it is.')}
        ${manualStep('An <b>announcement</b> needs only a title and a description.')}
        ${manualStep('Set the dates and estimate. Assign the work, or leave it for someone to pick up from <b>My day</b>.')}
        ${manualStep('Use <b>Draft with AI</b> only if your administrator has turned it on. A draft is never saved until you accept it.')}
      </ol>
    </section>

    <section class="card" id="manual-types"><h2>Work types and the backlog</h2>
      <p>Every item has one type. The types fit into a hierarchy: a project holds epics, an epic holds features (stories), and a feature holds bugs, enhancements and subtasks. Tasks, spikes and tech debt stand at story level and hold subtasks.</p>
      <ul class="plain">
        <li><b>Spike</b>: time-boxed research that answers a question and makes a decision. The form starts with the question, the time-box and the acceptance criteria, and you edit them.</li>
        <li><b>Tech debt</b>: refactoring or cleanup with a clear payoff. The form starts with why it matters and the acceptance criteria, and you edit them.</li>
        <li><b>Subtask</b>: a piece of a feature, bug, task, spike or tech debt item.</li>
      </ul>
      <ol class="plain">
        ${manualStep('<b>Backlog</b> (menu, top) lists every pending item of any type, with who has it. Use its tabs and filters to narrow the list. New work is added from the <b>Work</b> menu.')}
        ${manualStep('Each project has its own <b>Backlog</b> on the <b>Bugs, tasks &amp; news</b> tab. It lists the work not yet in a sprint. Plan it into a sprint from <b>Sprints</b>.')}
      </ol>
    </section>

    <section class="card" id="manual-stages"><h2>How work moves through its stages</h2>
      <p>Each stage has a checklist. Moving a work item forward needs its checklist answered. Moving it back needs a reason, which is kept in the history.</p>
      <ol class="plain">
        ${manualStep('<b>In development</b>: start the timer when you begin. Log what you did in your daily log.')}
        ${manualStep('<b>Sandbox</b>: hand the work to testers. Test cases must exist first; the checklist asks whether the database is updated.')}
        ${manualStep('<b>Testing</b>: testers add or review test cases, run each one and record pass, fail or blocked. A failed case sends the work back to development with the reason.')}
        ${manualStep('<b>Delivered</b>: every test case has passed. The work is certified for production by the person who completes the stage.')}
        ${manualStep('<b>Accepted by the client</b>: record who accepted it, how, and when. Then move it to Accepted.')}
      </ol>
    </section>

    <section class="card" id="manual-checklist"><h2>Developer checklist for each stage</h2>
      <p>These are checked before a stage can be completed. Each one needs a name and a date.</p>
      <ul class="plain">
        <li><b>Tech stack recorded</b> (before development): the project brief names what it is built on.</li>
        <li><b>No hardcoding</b>: passwords, keys, addresses, IDs and environment settings come from configuration, not from the source code.</li>
        <li><b>Mistakes reviewed</b>: error handling, input checks and a review of the code by someone else, with what was fixed.</li>
        <li><b>Self-verification</b>: the work was checked against the requirements.</li>
        <li><b>Test cases run</b> (internal testing): every case was run by the testers.</li>
        <li><b>Deployment checklist</b> (production): verified before go-live.</li>
        <li><b>Lessons learned</b> (post-implementation): what went well, what went wrong, and what changes next time.</li>
      </ul>
    </section>

    <section class="card" id="manual-timers"><h2>Timers, My day and the two-hour check</h2>
      <ul class="plain">
        <li><b>My day</b> lists the work you have ticked for today. Press <b>Start</b> when you begin. Only one timer runs at a time: starting another one pauses the first.</li>
        <li>A running timer keeps going when you close the browser, restart the computer, or your sign-in expires. It stops when you press <b>Pause</b> or <b>Stop</b>, when the work moves on, when you log out, or at the end of the day it started.</li>
        <li><b>The two-hour check</b>: after two hours on one timer the header asks "Still working on this?". Press <b>Continue</b> to keep going for two more hours, or <b>Stop</b>.</li>
        <li>An unanswered check does not stop the timer. It is recorded as a warning every two hours. A reminder sounds every five minutes; <b>Sound off</b> mutes it.</li>
        <li>A timer that runs past midnight is closed at 23:59 on the day it started. Start again the next day to count from zero.</li>
        <li>Log what you did in <b>Notes on my day</b>. A day that has been presented is locked: you cannot add or delete logs for it. A manager can unlock it.</li>
      </ul>
    </section>

    <section class="card" id="manual-deploy"><h2>Deployment and post-implementation checks</h2>
      <ol class="plain">
        ${manualStep('Before go-live: the pre-production rehearsal is verified, the client gives go-live approval, and the deployment checklist is complete.')}
        ${manualStep('At go-live: record the release from the production release panel. Only work that is certified for production can be released.')}
        ${manualStep('After go-live: the post-implementation stage watches the system and records any issues, as a bug or feature, with the project.')}
        ${manualStep('Close the project: record the lessons learned, email the closure notice, and record the client\'s confirmation of closure.')}
      </ol>
    </section>

    <section class="card" id="manual-faq"><h2>Questions people ask</h2>
      <dl class="manual-faq">
        <dt>My timer stopped by itself. Why?</dt><dd>It was stopped by you, by signing out, or it ran to the end of the day it started. Start it again from My day.</dd>
        <dt>I cannot move a work item forward.</dt><dd>Its checklist is not complete. The page lists what is missing.</dd>
        <dt>I cannot log work for yesterday.</dt><dd>You can log only for today, unless your role allows back-dating. A presented day is locked.</dd>
        <dt>A project cannot be saved.</dt><dd>It needs a name, a deadline and an API integration. Check the messages under the fields.</dd>
        <dt>I cannot start development on a project.</dt><dd>Its tech stack is not written in the project brief yet.</dd>
        <dt>Who can see my work?</dt><dd>You, the people who report to you, and administrators. Clients see only their own projects.</dd>
      </dl>
    </section>`;
  foldManualSections();
}

// Each section folds away under its title, so the page is a short list of topics. The contents links open the
// chosen section and scroll to it.
function foldManualSections() {
  app.querySelectorAll('section.card[id^="manual-"]').forEach(sec => {
    const title = sec.querySelector(':scope > h2');
    if (!title) return;
    const part = document.createElement('details');
    part.className = 'card manual-part';
    part.id = sec.id;
    const summary = document.createElement('summary');
    summary.className = 'manual-part-title';
    summary.innerHTML = title.innerHTML;
    title.remove();
    part.append(summary, ...sec.childNodes);
    sec.replaceWith(part);
  });
  app.querySelectorAll('.manual-contents a[href^="#manual-"]').forEach(a => a.addEventListener('click', e => {
    e.preventDefault();
    const part = document.getElementById(a.getAttribute('href').slice(1));
    if (!part) return;
    part.open = true;
    part.scrollIntoView({ block: 'start' });
  }));
}
