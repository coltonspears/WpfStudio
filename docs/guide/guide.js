'use strict';

const byId = id => document.getElementById(id);
const search = byId('search');
const version = byId('version');
const contents = byId('contents');
const browse = byId('browse');
const topics = [...document.querySelectorAll('article[data-section]')];
const practice = byId('exercises');
const compact = matchMedia('(max-width: 820px)');
const player = document.createElement('video');
player.controls = true;
player.playsInline = true;
player.preload = 'metadata';
// A video can fail to load: a release package's guide plays the online guide's videos, so it needs a connection, and a
// clone made without Git LFS has only pointers to them.
const failure = document.createElement('p');
const online = document.createElement('a');
failure.className = 'failure';
failure.setAttribute('role', 'status');
online.textContent = 'Watch it in the online guide';
failure.append('This video could not be loaded. ', online, '.');
const groups = new Map();
let current;
let steps = [];
let times = [];
let matches = [];

const clock = seconds => Math.floor(seconds / 60) + ':' + String(Math.floor(seconds % 60)).padStart(2, '0');
const stamp = seconds => new Date(Math.round(seconds * 1000)).toISOString().slice(11, 23);

// Text tracks cannot be fetched from a page opened from disk, so build the captions in memory.
function captions(figure) {
  for (const old of player.querySelectorAll('track')) {
    URL.revokeObjectURL(old.src);
    old.remove();
  }
  const cues = JSON.parse(figure.dataset.cues || '[]');
  if (!cues.length) return;
  const text = 'WEBVTT\n\n' + cues.map(cue => stamp(cue.start) + ' --> ' + stamp(cue.end) + '\n' + cue.text).join('\n\n');
  const track = document.createElement('track');
  track.kind = 'captions';
  track.srclang = 'en';
  track.label = 'English';
  track.src = URL.createObjectURL(new Blob([text], {type: 'text/vtt'}));
  player.append(track);
}

for (const topic of topics) {
  const name = topic.dataset.section;
  if (!groups.has(name)) {
    const group = document.createElement('details');
    const title = document.createElement('summary');
    title.textContent = name;
    group.append(title);
    contents.append(group);
    groups.set(name, group);
  }
  const link = document.createElement('a');
  link.textContent = topic.querySelector('h1').textContent;
  link.href = '#' + topic.id;
  link.dataset.search = (name + ' ' + topic.textContent).toLowerCase();
  link.dataset.build = topic.dataset.build;
  groups.get(name).append(link);
}
const links = [...contents.querySelectorAll('a')];
const empty = document.createElement('p');
empty.textContent = 'No matches. Try fewer words or choose all builds.';
contents.append(empty);

function expand(open) {
  browse.setAttribute('aria-expanded', String(open));
  contents.classList.toggle('open', open);
}

function filter() {
  const words = search.value.toLowerCase().trim().split(/\s+/);
  matches = topics.filter((topic, i) => {
    const link = links[i];
    // A full demo counts as newer when any of its topics is, since it shows that feature.
    const newer = link.dataset.build === 'later';
    const eligible = version.value === 'all' || (version.value === 'later') === newer;
    link.hidden = !eligible || !words.every(word => link.dataset.search.includes(word));
    return !link.hidden;
  });
  for (const group of groups.values()) {
    group.hidden = !group.querySelector('a:not([hidden])');
    group.open = !!search.value || !!group.querySelector('[aria-current]');
  }
  empty.hidden = matches.length > 0;
  browse.textContent = 'Topics (' + matches.length + ')';
  pagination();
}

function pagination() {
  const i = matches.indexOf(current);
  for (const [id, target] of [['previous', matches[i - 1]], ['next', matches[i + 1]]]) {
    const link = byId(id);
    link.hidden = !target;
    if (!target) continue;
    link.href = '#' + target.id;
    link.textContent = (id === 'previous' ? '← ' : '') + target.querySelector('h1').textContent +
      (id === 'next' ? ' →' : '');
  }
}

function syncStep() {
  const active = times.findLastIndex(time => player.currentTime >= time - 0.05);
  for (const [i, step] of steps.entries()) {
    if (active === i) {
      step.setAttribute('aria-current', 'step');
    } else {
      step.removeAttribute('aria-current');
    }
  }
}

function show() {
  current = topics.find(page => '#' + page.id === location.hash) ||
    (location.hash === '#exercises' ? practice : topics[0]);
  player.pause();
  player.remove();
  failure.remove();
  for (const article of [...topics, practice]) article.hidden = article !== current;
  for (const link of links) {
    if (link.hash === '#' + current.id) link.setAttribute('aria-current', 'page');
    else link.removeAttribute('aria-current');
  }
  const title = current.querySelector('h1');
  document.title = title.textContent + ' · WpfStudio';
  byId('location').textContent = current.dataset.section || 'Practice files';
  if (current !== practice) {
    const figure = current.querySelector('figure');
    player.src = figure.querySelector('a').href;
    player.setAttribute('aria-label', title.textContent + ', narrated demonstration');
    captions(figure);
    figure.prepend(player);
    steps = [...current.querySelectorAll('.notes li')];
    times = (figure.dataset.steps || '0 4 8').split(' ').map(Number);
    for (const [index, step] of steps.entries()) {
      if (step.querySelector('button')) continue;
      const at = times[index];
      const cue = document.createElement('button');
      cue.title = 'Play from ' + clock(at);
      const text = document.createElement('span');
      text.append(...step.childNodes);
      cue.append(text);
      cue.dataset.time = clock(at);
      cue.onclick = () => {
        player.currentTime = at;
        player.play().catch(() => player.focus());
      };
      step.append(cue);
    }
    syncStep();
  }
  filter();
  expand(false);
  const selected = contents.querySelector('[aria-current]');
  if (selected && !compact.matches) selected.scrollIntoView({block: 'nearest'});
  window.scrollTo(0, 0);
  title.tabIndex = -1;
  title.focus({preventScroll: true});
}

// The page follows the system's theme. A choice that differs from it is kept until the reader switches back, and
// the script in the page's head applies it before the first paint.
const theme = byId('theme');
const systemDark = matchMedia('(prefers-color-scheme: dark)');
const themeKey = 'wpfstudio-guide-theme';
const isDark = () => document.documentElement.dataset.theme ? document.documentElement.dataset.theme === 'dark' : systemDark.matches;
const syncTheme = () => theme.setAttribute('aria-pressed', String(isDark()));
theme.onclick = () => {
  const dark = !isDark();
  if (dark === systemDark.matches) delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = dark ? 'dark' : 'light';
  try {
    if (document.documentElement.dataset.theme) localStorage.setItem(themeKey, document.documentElement.dataset.theme);
    else localStorage.removeItem(themeKey);
  } catch {
    // Storage can be off, as for some pages opened from disk; the choice then lasts until the page closes.
  }
  syncTheme();
};
systemDark.addEventListener('change', syncTheme);
syncTheme();
theme.hidden = false;

player.addEventListener('timeupdate', syncStep);
player.addEventListener('error', () => {
  online.href = 'https://coltonspears.github.io/WpfStudio/guide/#' + current.id;
  player.after(failure);
});
window.addEventListener('hashchange', show);
browse.onclick = () => expand(!contents.classList.contains('open'));
contents.onclick = event => { if (event.target.closest('a')) expand(false); };
search.oninput = () => { filter(); expand(true); };
version.onchange = () => {
  filter();
  if (matches.length && !matches.includes(current)) location.hash = matches[0].id;
  else expand(true);
};
search.onkeydown = event => {
  if (event.key === 'Enter' && matches.length) {
    location.hash = matches[0].id;
    expand(false);
  }
  if (event.key === 'Escape') {
    search.value = '';
    filter();
    expand(false);
  }
};
document.addEventListener('keydown', event => {
  if (event.key === '/' && !event.ctrlKey && !event.altKey && event.target !== search) {
    event.preventDefault();
    search.focus();
    search.select();
  }
});
show();
