const dialog = document.querySelector('#version-log');
const status = document.querySelector('#version-log-status');
const content = document.querySelector('#version-log-content');
let loading = false;
let drag;
let notesSource;
let notesDate;
let dateTimer;
const historyDate = new Intl.DateTimeFormat('en', { timeZone: 'Asia/Shanghai',
  year: 'numeric', month: '2-digit', day: '2-digit' });
const isoDate = /^\d{4}-\d{2}-\d{2}$/;

function todayInShanghai() {
  const date = Object.fromEntries(historyDate.formatToParts(new Date()).map(({ type, value }) => [type, value]));
  return date.year + '-' + date.month + '-' + date.day;
}

function positionDialog(rect, edge = '', dx = 0, dy = 0) {
  const margin = 8;
  const rightLimit = document.documentElement.clientWidth - margin;
  const bottomLimit = document.documentElement.clientHeight - margin;
  const minWidth = Math.min(320, rightLimit - margin);
  const minHeight = Math.min(220, bottomLimit - margin);
  const clamp = (value, min, max) => Math.min(Math.max(value, min), max);
  const width = clamp(rect.width, minWidth, rightLimit - margin);
  const height = clamp(rect.height, minHeight, bottomLimit - margin);
  const moving = edge === 'move';
  let left = clamp(rect.left + (moving ? dx : 0), margin, rightLimit - width);
  let top = clamp(rect.top + (moving ? dy : 0), margin, bottomLimit - height);
  let right = left + width;
  let bottom = top + height;

  if (!moving) {
    if (edge.includes('w')) left = clamp(rect.left + dx, margin, right - minWidth);
    if (edge.includes('e')) right = clamp(rect.right + dx, left + minWidth, rightLimit);
    if (edge.includes('n')) top = clamp(rect.top + dy, margin, bottom - minHeight);
    if (edge.includes('s')) bottom = clamp(rect.bottom + dy, top + minHeight, bottomLimit);
  }

  dialog.classList.add('is-resized');
  Object.assign(dialog.style, {
    left: left + 'px', top: top + 'px', width: right - left + 'px', height: bottom - top + 'px'
  });
}

function fitDialog() {
  if (dialog.open && dialog.classList.contains('is-resized')) positionDialog(dialog.getBoundingClientRect());
}

function stopDrag() {
  drag = null;
  dialog.classList.remove('is-moving');
}

dialog.addEventListener('pointerdown', event => {
  const titleBar = event.target.closest('[data-move-dialog]') && !event.target.closest('button');
  const edge = titleBar ? 'move' : event.target.closest('[data-resize-edge]')?.dataset.resizeEdge;
  if (!edge || drag || event.button !== 0 || event.pointerType === 'touch') return;
  event.preventDefault();
  dialog.setPointerCapture(event.pointerId);
  drag = { edge, id: event.pointerId, x: event.clientX, y: event.clientY, rect: dialog.getBoundingClientRect() };
  if (titleBar) dialog.classList.add('is-moving');
});
dialog.addEventListener('pointermove', event => {
  if (drag?.id !== event.pointerId) return;
  positionDialog(drag.rect, drag.edge, event.clientX - drag.x, event.clientY - drag.y);
});
for (const event of ['pointerup', 'pointercancel', 'lostpointercapture']) {
  dialog.addEventListener(event, pointer => {
    if (drag?.id === pointer.pointerId) stopDrag();
  });
}
dialog.addEventListener('close', () => {
  stopDrag();
  clearInterval(dateTimer);
});
window.addEventListener('resize', fitDialog);

function append(parent, tag, text = '') {
  const element = document.createElement(tag);
  element.textContent = text;
  parent.append(element);
  return element;
}

function addRow(table, label, date) {
  const row = append(table, 'tr');
  row.setAttribute('role', 'row');
  const heading = append(row, 'th', label);
  heading.setAttribute('role', 'rowheader');
  heading.scope = 'row';
  const cell = append(row, 'td');
  cell.setAttribute('role', 'cell');
  if (isoDate.test(date)) append(cell, 'time', date).dateTime = date;
  else cell.textContent = date || '—';
  const details = append(row, 'td');
  details.setAttribute('role', 'cell');
  return [heading, details];
}

function renderNotes(notes, today) {
  const table = document.querySelector('#version-notes');
  table.replaceChildren();
  const daily = new Map();
  const history = [];
  let entry;
  for (const raw of notes.split('\n')) {
    const line = raw.trim();
    if (line.startsWith('## ')) {
      const [title, rawDate = '', build, revision] = line.slice(3).split('|').map(part => part.trim());
      const date = rawDate.replace(/^Updated /, '');
      const isDaily = (title === 'Daily' || title === 'Unreleased') && isoDate.test(date);
      entry = { title, date, build, revision, isDaily, changes: [] };
      if (isDaily) {
        if (!daily.has(date)) daily.set(date, entry);
        entry = daily.get(date);
      } else history.push(entry);
    } else if (line.startsWith('- ') && entry) {
      entry.changes.push(line.slice(2));
    }
  }
  const ongoing = daily.get(today) ?? { date: today, isDaily: true, changes: [] };
  daily.delete(today);
  const previous = [...daily.values(), ...history].sort((a, b) => b.date.localeCompare(a.date));
  for (const row of [ongoing, ...previous]) {
    const { title, date, build, revision, isDaily, changes } = row;
    const label = row === ongoing ? '今日版本' : isDaily ? '每日版本' : /^\d/.test(title) ? 'v' + title : title;
    const [heading, details] = addRow(table, label, date);
    if (isoDate.test(date)) {
      const state = row === ongoing ? 'current' : date > today ? 'planned' : 'released';
      append(heading, 'small', { current: '进行中', planned: '计划中', released: '已发布' }[state])
        .dataset.releaseState = state;
    }
    if (build) append(heading, 'small', '构建 ' + build);
    if (revision) append(heading, 'code', revision);
    if (changes.length) {
      const list = append(details, 'ul');
      for (const change of changes) append(list, 'li', change);
    } else if (row === ongoing) append(details, 'p', '暂无更新记录。');
  }
}

function refreshNotes() {
  const today = todayInShanghai();
  if (notesSource === undefined || today === notesDate) return;
  notesDate = today;
  renderNotes(notesSource, today);
}

function renderRevisions(revisions) {
  const table = document.querySelector('#version-revisions');
  table.replaceChildren();
  for (const line of revisions) {
    const reference = line.match(/^([0-9a-f]+) \((.*), (\d{4}-\d{2}-\d{2})\)$/);
    const [, hash, summary, date] = reference ?? line.match(/^([0-9a-f]+) (.*)$/) ?? ['', '—', line];
    const [heading, details] = addRow(table, '', date);
    append(heading, 'code', hash);
    details.textContent = summary;
  }
  document.querySelector('#version-revisions-title').textContent = '源代码修订 (' + revisions.length + ')';
  document.querySelector('#version-revisions-empty').hidden = revisions.length > 0;
  document.querySelector('#version-revision-table').hidden = revisions.length === 0;
}

document.querySelector('#open-version-log').onclick = async () => {
  dialog.showModal();
  fitDialog();
  refreshNotes();
  dateTimer = setInterval(refreshNotes, 30000);
  if (loading || !content.hidden) return;
  loading = true;
  status.textContent = '正在读取版本记录…';
  try {
    const response = await fetch('/api/version');
    if (!response.ok) throw new Error('Version log unavailable');
    const { version, buildNumber, notes, revisions, applicationSourceLines, projectSourceLines } = await response.json();
    notesSource = notes;
    refreshNotes();
    renderRevisions(revisions);
    status.textContent = 'v' + version + ' · 构建 ' + buildNumber;
    const counts = document.querySelector('#version-source-lines');
    if (Number.isInteger(applicationSourceLines) && Number.isInteger(projectSourceLines)) {
      counts.textContent = '应用源码：' + applicationSourceLines.toLocaleString('zh-CN') +
        ' 行 · 项目合计：' + projectSourceLines.toLocaleString('zh-CN') + ' 行';
      counts.hidden = false;
    }
    content.hidden = false;
  } catch {
    status.textContent = '暂时无法读取此构建的版本记录。';
  } finally {
    loading = false;
  }
};
