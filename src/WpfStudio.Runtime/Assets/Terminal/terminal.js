'use strict';
// window.hostLook and window.isPowerShell are set by the program the terminal is in. Without them it stands alone.

const hostLook = window.hostLook;
const terminal = new Terminal({
  fontFamily: hostLook?.fontFamily ?? 'Cascadia Mono, Consolas, monospace',
  fontSize: hostLook?.fontSize ?? 13,
  theme: hostLook?.theme ?? { background: '#18191D', foreground: '#E4E5E9', cursor: '#8C94FF', selectionBackground: '#33386A' },
  // Colours a program chose for a dark window stay readable in a light one.
  minimumContrastRatio: 4.5,
  scrollback: 10000,
  convertEol: false,
  cursorBlink: true,
  allowProposedApi: false,
  linkHandler: {
    activate: (event, address) => { if (event.ctrlKey) send({ type: 'browse', address }); },
    hover: (event, address) => { terminal.element.title = address + '\nCtrl+click to open'; },
    leave: () => { terminal.element.title = ''; }
  }
});
const fit = new FitAddon.FitAddon();
const search = new SearchAddon.SearchAddon();
const send = message => window.chrome.webview.postMessage(message);
const links = new LinkProvider(terminal, send);
const container = document.getElementById('terminal');
const searchBox = document.getElementById('search');
const query = document.getElementById('query');

const colourPage = theme => {
  document.documentElement.style.setProperty('--background', theme.background);
  document.documentElement.style.setProperty('--foreground', theme.foreground);
  document.documentElement.style.setProperty('--accent', theme.cursor);
};

const fitTerminal = () => {
  if (document.body.clientWidth > 20 && document.body.clientHeight > 20) fit.fit();
};

const applyLook = look => {
  terminal.options.fontFamily = look.fontFamily;
  terminal.options.fontSize = look.fontSize;
  terminal.options.theme = look.theme;
  colourPage(look.theme);
  fitTerminal();
};

const openSearch = () => {
  searchBox.hidden = false;
  query.focus();
  query.select();
};

const closeSearch = () => {
  searchBox.hidden = true;
  terminal.focus();
};

const copySelection = () => {
  send({ type: 'copy', data: terminal.getSelection() });
  terminal.clearSelection();
};

// A program that asks for it is told where a paste begins and ends, and runs none of its lines. PowerShell does not ask: its own
// editor of the command line has Ctrl+V for that. Without text on the clipboard, the program gets the key too.
const paste = text => {
  if (!text || window.isPowerShell && !terminal.modes.bracketedPasteMode) terminal.input('\x16');
  else terminal.paste(text);
  terminal.focus();
};

/** The keys that are the terminal's own. False for one that was used here, so the program does not get it as well. */
const handleKey = event => {
  if (event.type !== 'keydown' || !event.ctrlKey || event.altKey) return true;
  const isOwn = event.code === 'KeyF' && event.shiftKey
    || hostLook && event.code === 'KeyC' && (event.shiftKey || terminal.hasSelection())
    || hostLook && event.code === 'KeyV';
  if (!isOwn) return true;
  event.preventDefault();
  if (event.code === 'KeyF') openSearch();
  else if (event.code === 'KeyV') send({ type: 'paste' });
  else if (terminal.hasSelection()) copySelection();
  return false;
};

terminal.loadAddon(fit);
terminal.loadAddon(search);
terminal.open(container);
terminal.onData(data => send({ type: 'input', data }));
terminal.onResize(size => send({ type: 'resize', cols: size.cols, rows: size.rows }));
terminal.attachCustomKeyEventHandler(handleKey);
if (hostLook) {
  colourPage(hostLook.theme);
  terminal.registerLinkProvider(links);
  container.addEventListener('contextmenu', event => {
    event.preventDefault();
    send({ type: 'menu', selection: terminal.getSelection() });
  });
}
new ResizeObserver(fitTerminal).observe(container);

document.getElementById('next').onclick = () => search.findNext(query.value);
document.getElementById('previous').onclick = () => search.findPrevious(query.value);
document.getElementById('close').onclick = closeSearch;
query.onkeydown = event => {
  if (event.key === 'Enter') {
    if (event.shiftKey) search.findPrevious(query.value);
    else search.findNext(query.value);
  }
  if (event.key === 'Escape') closeSearch();
};

const received = {
  output: message => {
    const data = Uint8Array.from(atob(message.data), character => character.charCodeAt(0));
    terminal.write(data, () => send({ type: 'ack' }));
  },
  fit: () => {
    fitTerminal();
    terminal.focus();
  },
  ended: () => terminal.writeln('\r\n\x1b[90m[Process exited]\x1b[0m'),
  look: message => applyLook(message.look),
  paste: message => paste(message.data),
  resolved: message => links.resolved(message.id, message.files),
  deselect: () => terminal.clearSelection(),
  selectAll: () => terminal.selectAll(),
  find: openSearch,
  clear: () => terminal.clear()
};
window.chrome.webview.addEventListener('message', event => received[event.data.type]?.(event.data));

fitTerminal();
terminal.focus();
send({ type: 'ready' });
