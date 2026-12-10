import { updateProjectFolder } from './project-folder.js';

const $ = selector => document.querySelector(selector);
const section = $('#equipment-sheet'), table = $('#sheet-table'), status = $('#sheet-status');
const groupFilter = $('#sheet-group'), save = $('#sheet-save'), reset = $('#sheet-reset');
const cells = new Map();
let job, serial = 0, loading = false, busy = false, saving = false;
const dirty = () => [...cells.values()].filter(c => c.value() !== c.initial);
const coordinate = f => f.sheet + '!' + f.address;
const column = f => coordinate(f).replace(/\d+$/, '');
const element = (name, text) => Object.assign(document.createElement(name), { textContent: text ?? '' });
function controls() {
  const locked = busy || saving || loading;
  table.inert = locked;
  groupFilter.disabled = locked;
  reset.disabled = locked;
  save.disabled = locked || !dirty().length;
}
function filter() {
  for (const cell of table.querySelectorAll('[data-group]'))
    cell.hidden = !!groupFilter.value && cell.dataset.group !== groupFilter.value;
}
groupFilter.onchange = filter;

function editor(td, row, group, f) {
  const isPercent = group === 'hydraulics' && /^Q\d+$/.test(f.address);
  const value = isPercent && f.value ? String(Number((Number(f.value) * 100).toFixed(8))) : f.value ?? '';
  if (f.readOnly) { td.append(element('span', value)); td.className = 'sheet-locked'; return; }
  const input = document.createElement(f.strictChoices ? 'select' : 'input');
  input.setAttribute('aria-label', f.label);
  const key = coordinate(f);
  input.dataset.cell = key;
  if (f.strictChoices) {
    input.add(new Option('请选择', ''));
    for (const v of new Set([...(f.choices ?? []), ...(value ? [value] : [])]))
      input.add(new Option(f.choiceLabels?.[v] ?? v, v));
  } else if (f.choices?.length) {
    const list = document.createElement('datalist');
    list.id = 'sheet-options-' + row + '-' + cells.size;
    for (const v of f.choices) list.append(new Option(v, v));
    input.setAttribute('list', list.id);
    td.append(list);
  }
  input.value = value;
  cells.set(key, { row, group, initial: value, value: () => input.value,
    change: () => ({ sheet: f.sheet, address: f.address,
      value: isPercent && input.value.trim() ? String(Number(input.value) / 100) : input.value }) });
  td.append(input);
}

function draw(rows) {
  cells.clear();
  table.replaceChildren();
  const previous = groupFilter.value;
  groupFilter.replaceChildren(new Option('全部参数', ''));
  if (!rows.length) return;
  const columns = [];
  const header = table.createTHead().insertRow();
  header.append(element('th', '设备 / 位号'));
  for (const [group, form] of Object.entries(rows[0].forms)) {
    groupFilter.add(new Option(form.title, group));
    const found = new Set();
    for (const row of rows) for (const f of row.forms[group].fields) {
      if (found.has(column(f))) continue;
      found.add(column(f));
      columns.push({ group, key: column(f) });
      const th = element('th', f.label);
      th.title = form.title; th.scope = 'col'; th.dataset.group = group;
      header.append(th);
    }
  }
  const body = table.createTBody();
  for (const row of rows) {
    const tr = body.insertRow(); tr.dataset.row = row.row;
    const label = element('th', [row.tag, row.model].filter(Boolean).join(' · ') || '设备 ' + (row.row + 1));
    label.scope = 'row'; tr.append(label);
    if (row.review) {
      const box = element('input'); box.type = 'checkbox'; box.checked = row.review === 'confirmed';
      const address = 'I' + (21 + row.row);
      box.dataset.cell = 'CFL-App!' + address;
      const review = element('label'); review.append(box, '已核对原表'); label.append(review);
      const value = () => box.checked ? 'confirmed' : 'pending';
      cells.set(box.dataset.cell, { row: row.row, group: 'review', value, initial: row.review,
        change: () => ({ sheet: 'CFL-App', address, value: value() }) });
    }
    if (row.proposalNotes?.some(Boolean)) {
      const notes = element('details');
      notes.append(element('summary', '原表备注'), element('small', row.proposalNotes.join('\n')));
      label.append(notes);
    }
    for (const { group, key } of columns) {
      const td = tr.insertCell(); td.dataset.group = group;
      const f = row.forms[group].fields.find(field => column(field) === key);
      if (f) editor(td, row.row, group, f);
    }
  }
  groupFilter.value = previous; filter();
}
async function reload(state) {
  const id = ++serial;
  job = state.job; loading = true;
  section.hidden = !state.rows.length;
  cells.clear(); table.replaceChildren(); controls();
  status.textContent = section.hidden ? '' : '正在读取…';
  try {
    if (!section.hidden) {
      const rows = await window.cflSubmissionRequest('batch-parameters', {});
      if (id !== serial) return;
      draw(rows); status.textContent = rows.length + ' 台设备';
    }
  } catch (e) { if (id === serial) status.textContent = e.message; }
  finally { if (id === serial) { loading = false; controls(); } }
}
let state;
window.addEventListener('cfl-data-rendered', e => { state = e.detail; reload(state); });
window.addEventListener('cfl-control-state', e => { busy = e.detail; controls(); });
table.addEventListener('input', e => {
  if (!e.target.dataset.cell) return;
  const tr = e.target.closest('tr');
  const review = tr.querySelector('th input');
  if (review && review !== e.target) review.checked = false;
  e.target.closest('td')?.classList.toggle('sheet-changed', cells.get(e.target.dataset.cell).initial !== e.target.value);
  controls(); status.textContent = dirty().length ? '有未保存的更改' : '';
});
reset.onclick = () => { if (state && (!dirty().length || confirm('放弃表格中未保存的更改？'))) reload(state); };
document.addEventListener('click', e => {
  if ((!dirty().length && !saving) || section.contains(e.target) || !e.target.closest('button')) return;
  e.preventDefault(); e.stopImmediatePropagation(); status.textContent = '请先保存或撤销表格更改。';
  section.scrollIntoView({ block: 'nearest' });
}, true);
window.addEventListener('beforeunload', e => { if (dirty().length) { e.preventDefault(); e.returnValue = ''; } });
$('#sheet-form').onsubmit = async e => {
  e.preventDefault();
  if (save.disabled) return;
  const grouped = new Map(), edits = dirty(), originalJob = job;
  // Editing a confirmed row invalidates its review server-side, even if it is reconfirmed immediately.
  for (const c of cells.values()) if (c.group === 'review' && c.value() === 'confirmed' &&
    edits.some(v => v.row === c.row) && !edits.includes(c)) edits.push(c);
  for (const c of edits) {
    const key = c.row + ':' + c.group;
    if (!grouped.has(key)) grouped.set(key, { row: c.row, group: c.group, changes: [] });
    grouped.get(key).changes.push(c.change());
  }
  saving = true; controls(); status.textContent = '正在保存…';
  try {
    const result = await window.cflSubmissionRequest('save-batch', [...grouped.values()]);
    if (job !== originalJob) return;
    await updateProjectFolder(result);
    window.dispatchEvent(new CustomEvent('cfl-project-updated', { detail: result }));
  } catch (err) { status.textContent = err.message; }
  finally { saving = false; controls(); }
};
window.addEventListener('cfl-focus-sheet', e => {
  groupFilter.value = e.detail.group || ''; filter();
  const input = [...table.querySelectorAll('[data-cell]')].find(i => i.dataset.cell === e.detail.address);
  (input ?? groupFilter).focus();
});
