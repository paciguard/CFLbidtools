const dialog = document.querySelector('#version-log');
const status = document.querySelector('#version-log-status');
const content = document.querySelector('#version-log-content');
let loading = false;
let drag;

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
dialog.addEventListener('close', stopDrag);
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
  if (/^\d{4}-\d{2}-\d{2}$/.test(date)) append(cell, 'time', date).dateTime = date;
  else cell.textContent = date || '—';
  const details = append(row, 'td');
  details.setAttribute('role', 'cell');
  return [heading, details];
}

function renderNotes(notes) {
  const table = document.querySelector('#version-notes');
  table.replaceChildren();
  let list;
  for (const raw of notes.split('\n')) {
    const line = raw.trim();
    if (line.startsWith('## ')) {
      const [title, date, build, revision] = line.slice(3).split('|').map(part => part.trim());
      const label = title === 'Unreleased' ? '未发布' : /^\d/.test(title) ? 'v' + title : title;
      const [heading, details] = addRow(table, label, date?.replace(/^Updated /, ''));
      if (build) append(heading, 'small', '构建 ' + build);
      if (revision) append(heading, 'code', revision);
      list = append(details, 'ul');
    } else if (line.startsWith('- ') && list) {
      append(list, 'li', line.slice(2));
    }
  }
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
  if (loading || !content.hidden) return;
  loading = true;
  status.textContent = '正在读取版本记录…';
  try {
    const response = await fetch('/api/version');
    if (!response.ok) throw new Error('Version log unavailable');
    const { version, buildNumber, notes, revisions, applicationSourceLines, projectSourceLines } = await response.json();
    renderNotes(notes);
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
