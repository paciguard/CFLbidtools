import './submission-sheet.js';

const $ = selector => document.querySelector(selector);
const section = $('#batch-handoff');
const form = $('#batch-models');
const status = $('#batch-handoff-status');
let batch;
let version = 0;
let busy = false;
let models = [];

export async function loadBatchHandoff(api) {
  const current = ++version;
  try { batch = JSON.parse(sessionStorage.getItem('cfl.selectedBatch')); } catch { batch = null; }
  section.hidden = !batch?.items?.length;
  form.replaceChildren();
  models = [];
  $('#create-batch').disabled = true;
  if (section.hidden) return false;
  status.textContent = '正在匹配批量泵型…';
  try {
    const choices = await api('batch-models', batch);
    if (current !== version) return true;
    const unmatched = [];
    for (const [index, item] of batch.items.entries()) {
      const label = document.createElement('label');
      label.textContent = (item.details.tag || '设备 ' + (index + 1)) + ' · ' + (item.pump.modelSeries ?? item.pump.series ?? item.pump.family) + ' ' + item.pump.size;
      const select = document.createElement('select');
      if (choices[index].length !== 1) select.add(new Option(choices[index].length ? '请选择型号' : '无匹配 ZTools 型号', ''));
      for (const model of choices[index]) select.add(new Option(model));
      if (!choices[index].length) { select.disabled = true; unmatched.push(item.details.tag || '设备 ' + (index + 1)); }
      select.onchange = sync;
      label.append(select);
      const include = document.createElement('input');
      include.type = 'checkbox';
      include.checked = choices[index].length > 0;
      include.disabled = !choices[index].length;
      include.onchange = sync;
      const includeLabel = document.createElement('label');
      includeLabel.className = 'batch-include';
      includeLabel.append(include, '加入项目');
      const block = document.createElement('div');
      block.append(label, includeLabel);
      models.push({ select, include, supported: choices[index].length > 0 });
      form.append(block);
    }
    status.textContent = unmatched.length ? '这些设备无法在 ZTools 中生成图纸：' + unmatched.join('、') : '';
    sync();
  } catch (error) { if (current === version) status.textContent = error.message; }
  return true;
}

function sync() {
  const included = models.filter(model => model.include.checked);
  $('#create-batch').disabled = busy || !included.length || included.some(model => !model.select.value);
  for (const model of models) {
    model.select.disabled = busy || !model.include.checked;
    model.include.disabled = busy || !model.supported;
  }
}

window.addEventListener('cfl-control-state', event => { busy = event.detail; sync(); });
$('#create-batch').onclick = () => {
  if ($('#create-batch').disabled) return;
  const selected = batch.items.flatMap((item, index) => models[index].include.checked
    ? [{ ...item, model: models[index].select.value }] : []);
  if (selected.length !== batch.items.length && !window.confirm('仅为已勾选的设备创建项目。继续？')) return;
  window.dispatchEvent(new CustomEvent('cfl-new-from-batch', {
    detail: { ...batch, items: selected }
  }));
};
