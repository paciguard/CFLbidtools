const flushing = [
  ['01', '泵内循环'], ['02', '无外部循环'], ['11', '排出口冲洗'], ['12', '带过滤器的排出口冲洗'],
  ['13', '回流至吸入口'], ['14', '排出口与吸入口循环'], ['21', '冷却冲洗'], ['22', '过滤及冷却冲洗'],
  ['23', '密封腔冷却循环'], ['31', '旋流分离冲洗'], ['32', '外部供液冲洗'], ['41', '分离及冷却冲洗']
];
const sealSupport = [
  ['52', '非加压缓冲液罐'], ['53A', '加压隔离液罐'], ['53B', '囊式蓄能器'],
  ['53C', '活塞式蓄能器'], ['54', '外部隔离液系统'], ['55', '外部缓冲液系统'],
  ['62', '外部急冷'], ['72', '缓冲气供应'], ['74', '隔离气供应']
];
const projectCooling = ['A', 'B', 'C', 'D', 'D(8)', 'E', 'F', 'G', 'H', 'J', 'K', 'K(8)', 'L', 'M', 'N',
  'O', 'P', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Y'];
const storagePrefix = 'cfl.unit-plan.v1.';

function savedRouting(model, flush, support, cooling) {
  return flush === '23' && !support && cooling === 'M' && model.model === 'ZA100-2200' &&
    model.apiEdition === 7 && model.bearingFrame === 'Z7-LK2-QWL' &&
    model.casingDrawing === '0104069705' && model.coverDrawing === '1104081220';
}

export function mountUnitPlans(root, findUnit, openUnit) {
  const panel = root.querySelector('#model-unit-plans');
  const status = root.querySelector('#model-plan-status');
  const view = root.querySelector('#model-open-unit');
  const flush = root.querySelector('#model-flushing-plan');
  const support = root.querySelector('#model-seal-plan');
  const cooling = root.querySelector('#model-cooling-plan');
  const controls = [flush, support, cooling];
  const memory = new Map();
  let current;
  const plans = items => items.map(([code, name]) => new Option('Plan ' + code + ' · ' + name, code));
  flush.replaceChildren(new Option('未指定', ''), ...plans(flushing));
  support.replaceChildren(new Option('无附加方案', ''), ...plans(sealSupport));
  cooling.replaceChildren(new Option('未指定', ''), new Option('无独立冷却', 'none'),
    ...projectCooling.map(code => new Option(code === 'M' ? 'M · 换热器冷却水' : code, code)));

  function update() {
    if (!current) return;
    const codes = [flush.value, support.value].filter(Boolean);
    const plan = codes.length ? 'Plan ' + codes.join(' + ') : '';
    const selected = [plan, cooling.value === 'none' ? '无独立冷却' : cooling.value].filter(Boolean).join(' · ');
    const archive = savedRouting(current, flush.value, support.value, cooling.value);
    const unit = archive ? findUnit(current, flush.value, cooling.value) : undefined;
    view.hidden = !unit;
    view.onclick = unit ? () => openUnit(unit) : null;
    const route = unit ? '存档机组可预览' + (unit.missing?.includes('motor-support') ? '（缺电机支撑板）' : '')
      : archive ? '有存档，3D 管路待验证' : '3D 管路未验证';
    status.textContent = selected ? selected + ' ／ ' + route : '未指定方案';
  }

  for (const select of controls) select.addEventListener('change', () => {
    if (!current) return;
    const values = controls.map(control => control.value);
    memory.set(current.id, values);
    try { localStorage.setItem(storagePrefix + current.id, JSON.stringify(values)); } catch {}
    update();
  });

  return model => {
    current = model;
    panel.hidden = !current;
    if (!current) return;
    let values = memory.get(current.id);
    if (!values) {
      try { values = JSON.parse(localStorage.getItem(storagePrefix + current.id)); } catch {}
    }
    controls.forEach((control, i) => {
      const code = Array.isArray(values) ? values[i] : null;
      control.value = [...control.options].some(option => option.value === code) ? code : '';
    });
    update();
  };
}
