'use strict';
// The files and web addresses in a terminal's output. Ctrl+click opens one.

const linkPattern = new RegExp([
  // https://example.com/a?b=c, without the punctuation after it.
  String.raw`(?<url>https?:\/\/[^\s"'<>\x60|]*[^\s"'<>\x60|.,;:!?(){}\[\]])`,
  // C:\My project\Order.cs, src/Order.cs, Order.cs
  String.raw`(?<path>(?:[A-Za-z]:[\\/](?:[^\\/:*?"<>|\r\n]+[\\/])*?|(?:\.{1,2}[\\/])?(?:[\w.@+-]+[\\/])*)[^\\/:*?"<>|\r\n\s()\[\],;'=]+\.[A-Za-z]\w{0,9})` +
  // (12,5)  (12)  :12:5  :12  :line 12
  String.raw`(?:\((?<line1>\d+)(?:,(?<column1>\d+))?[^)]{0,20}\)|:(?:line )?(?<line2>\d+)(?::(?<column2>\d+))?)?(?![\w\\/])`
].join('|'), 'g');

/** What could be links in a line: { start, length, url } or { start, length, path, line, column }. */
function findLinks(text) {
  const links = [];
  for (const match of text.matchAll(linkPattern)) {
    const { url, path, line1, column1, line2, column2 } = match.groups;
    const link = { start: match.index, length: match[0].length };
    links.push(url ? { ...link, url } : { ...link, path, line: Number(line1 ?? line2 ?? 1), column: Number(column1 ?? column2 ?? 1) });
  }
  return links;
}

/** A line of output that wraps is several rows of the terminal. Gives its text, and the cell each character is in. */
function readLine(terminal, row) {
  const buffer = terminal.buffer.active;
  let first = row;
  while (first > 0 && buffer.getLine(first)?.isWrapped) first--;
  let text = '';
  const cells = [];
  for (let at = first; at < buffer.length && (at === first || buffer.getLine(at).isWrapped) && at < first + 40; at++) {
    const line = buffer.getLine(at);
    for (let x = 0; x < line.length; x++) {
      const cell = line.getCell(x);
      if (!cell || cell.getWidth() === 0) continue;
      const characters = cell.getChars() || ' ';
      for (let index = 0; index < characters.length; index++) cells.push({ x: x + 1, y: at + 1 });
      text += characters;
    }
  }
  return { text, cells };
}

/** Marks links as the pointer comes to their line. Only files that exist are marked, which the host looks up. */
class LinkProvider {
  constructor(terminal, send) {
    this.terminal = terminal;
    this.send = send;
    this.waiting = new Map();
    this.next = 0;
  }

  provideLinks(row, callback) {
    const { text, cells } = readLine(this.terminal, row - 1);
    const found = findLinks(text).slice(0, 32);
    if (found.length === 0) {
      callback(undefined);
      return;
    }
    const id = this.next++;
    this.waiting.set(id, files => {
      const links = found.map((link, index) => this.toLink(link, files[index], text, cells)).filter(link => link);
      callback(links.length > 0 ? links : undefined);
    });
    // Pages need no answer, but come with it.
    this.send({ type: 'resolve', id, paths: found.map(link => link.path ?? '') });
  }

  resolved(id, files) {
    const answer = this.waiting.get(id);
    this.waiting.delete(id);
    answer?.(files);
  }

  toLink(link, file, text, cells) {
    if (!link.url && !file) return undefined;
    const target = link.url ?? file;
    return {
      range: { start: cells[link.start], end: cells[link.start + link.length - 1] },
      text: text.substr(link.start, link.length),
      activate: event => {
        if (!event.ctrlKey) return;
        if (link.url) this.send({ type: 'browse', address: link.url });
        else this.send({ type: 'open', path: file, line: link.line, column: link.column });
      },
      hover: () => { this.terminal.element.title = target + '\nCtrl+click to open'; },
      leave: () => { this.terminal.element.title = ''; }
    };
  }
}
