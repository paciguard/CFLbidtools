import * as THREE from '/sdoc-assets/vendor/three.module.js';
import { OrbitControls } from './vendor/pump-3d/controls/OrbitControls.js';
import { GLTFLoader } from './vendor/pump-3d/loaders/GLTFLoader.js';
import { pumpDimensionReferences, pumpModelCatalog } from './pump-model-link.js';
import { mountUnitPlans } from './pump-unit-plans.js';

const materials = { casing: 0x287679, cover: 0x507f83, bearing: 0x465a64, shaft: 0xa3b2bc,
  seal: 0xc19a60, drain: 0x839199, fastener: 0x596b76, unitPipe: 0xa96923, cooler: 0x307a91 };
const labels = [
  [/Volute Casing/i, '泵体', 'casing'], [/Casing Cover/i, '泵盖', 'cover'],
  [/Casing Drain|Warm Up/i, '暖泵排液管组', 'drain'], [/^Z\d+-LK\d+-Q(?:WL|SL|FL)/i, '轴承架组件', 'bearing'],
  [/Seal_Z/i, '机械密封', 'seal'], [/Bearing Bracket/i, '轴承架', 'bearing'],
  [/Bearing Cover/i, '轴承端盖', 'bearing'], [/Shaft/i, '泵轴', 'shaft'],
  [/Oil.*(Glass|Window|Sight)|Sight.*Oil/i, '油位视镜', 'fastener'],
  [/Breather|Air Release Filter/i, '呼吸器', 'fastener'], [/Constant Level Oiler/i, '恒位油杯', 'fastener'],
  [/Eye.*Bolt/i, '吊环螺栓', 'fastener'],
  [/Plug/i, '堵头', 'fastener'], [/Flange/i, '法兰', 'drain'],
  [/Elbow/i, '弯头', 'drain'], [/Tee/i, '三通', 'drain'],
  [/Nipple|Pipe|Tube/i, '管段', 'drain'],
  [/^管段/, '管段', 'unitPipe'], [/Exchanger_WDK9045/i, '换热器 WDK9045', 'cooler'],
  [/Standard_ZA.*Baseplate/i, 'ZA 底座', 'fastener'],
  [/P5400.*\.23\+M(?=:|$)/i, 'Plan 23 + M 管路组件', 'unitPipe'],
  [/P5400.*\.23(?=:|$)/i, 'Plan 23 冲洗管路', 'unitPipe'],
  [/P5400.*\.M(?=:|$)/i, 'M 冷却水管路', 'unitPipe'],
];
const directions = { iso: new THREE.Vector3(1.15, 0.72, 1.35), front: new THREE.Vector3(0, 0, 1),
  side: new THREE.Vector3(1, 0, 0) };
const omissions = { impeller: '叶轮', motor: '电机', baseplate: '底座', seal: '机械密封', drain: '排液管组',
  'motor-support': '电机支撑板 × 2' };
const scopes = { pump: '整泵装配', unit: '存档机组（底座与管路）', baseplate: '底座参考', match: '配套零件', 'bare-shaft': '裸轴外部装配', 'wet-end': '泵体与泵盖', parts: '泵零件',
  bearing: '轴承架组件', 'original-bearing-parts': '原始轴承零件', drain: '排液管组', archive: '存档参考' };
const apiEditions = { ZA: ['7'], ZE: ['8', '10'], ZF: ['10'] };
const bearingCooling = { QWL: '球轴承（无风扇）', QFL: '球轴承（风扇冷却）', QSL: '球轴承（水套冷却）' };
const scopeOf = model => model.scope ?? 'pump';
const editionOf = model => String(model.apiEdition ?? '');
function browseScope(model) {
  const scope = model.kind === 'part' ? 'parts' : scopeOf(model);
  if (['pump', 'parts'].includes(scope) && !apiEditions[model.series]?.includes(editionOf(model))) return 'archive';
  return scope;
}
const bearingMatch = model => /^(Z\d+-LK\d+)-(QWL|QFL|QSL)$/.exec(
  (scopeOf(model) === 'bearing' ? model.model : model.bearingFrame) ?? '');
function modelGroup(model) {
  if (scopeOf(model) === 'drain') return model.model.split('_', 1)[0];
  if (scopeOf(model) === 'bearing') return bearingMatch(model)?.[1] ?? model.model;
  return model.model;
}
function configLabel(model) {
  if (scopeOf(model) === 'drain') return model.model.replace(/^\d+_Casing Drain_/, '').replaceAll('_', ' · ');
  const code = bearingMatch(model)?.[2];
  if (scopeOf(model) === 'bearing' && code) return code + ' · ' + bearingCooling[code] +
    (model.source?.startsWith('Pumps0\\') ? ' · Pumps0' : '');
  const label = model.configLabel ?? ('API ' + model.apiEdition + ' · ' + model.bearingFrame);
  return code ? label + ' · ' + bearingCooling[code] : label;
}
const order = new Intl.Collator('zh-CN', { numeric: true });

function description(node) {
  if (!node.name) return { title: '未命名部件 · ' + node.id, material: 'fastener' };
  const label = labels.find(([pattern]) => pattern.test(node.name));
  if (!label) return { title: node.name.replace(/:\d+$/, ''), material: 'fastener' };
  const drawing = node.name.match(/\d{10}/)?.[0];
  return { title: label[1] + (drawing ? ' ' + drawing : ''), material: label[2] };
}

export function mountPumpModels(root) {
  const el = id => root.querySelector('#model-' + id);
  const canvas = el('canvas');
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: false });
  renderer.setPixelRatio(Math.min(devicePixelRatio || 1, 2));
  renderer.setClearColor(0xe7eeed);
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(35, 1, 0.001, 100);
  const controls = new OrbitControls(camera, canvas);
  controls.enableDamping = false;
  controls.maxPolarAngle = Math.PI * 0.985;
  scene.add(new THREE.HemisphereLight(0xfaffff, 0x748690, 2.25));
  const key = new THREE.DirectionalLight(0xfff2de, 2.4);
  key.position.set(3, 4, 4);
  const fill = new THREE.DirectionalLight(0xe5f4ff, 1.35);
  fill.position.set(-4, 2, -3);
  scene.add(key, fill);

  const loader = new GLTFLoader();
  const raycaster = new THREE.Raycaster();
  const entries = new Map();
  const leafMeshes = [];
  let catalog, dimensions, models, active, pendingId, sourceContext, selected, assembly, grid, returnMatch, loadId = 0;
  let lastWidth = 0, lastHeight = 0, assembledSize = 0;
  const scopeSelect = el('scope'), pumpSelect = el('pump'), configSelect = el('config'), explode = el('explode');
  const familySelect = el('family'), editionSelect = el('edition'), bearingSelect = el('bearing');
  const enabled = [explode, el('front'), el('side'), el('fit'), el('show-all')];
  const exportNote = el('footnote'), status = el('status');
  const showUnitPlans = mountUnitPlans(root, (pump, flush, cooling) => models?.find(unit =>
    unit.scope === 'unit' && unit.model === pump.model && unit.apiEdition === pump.apiEdition &&
    unit.bearingFrame === pump.bearingFrame && unit.casingDrawing === pump.casingDrawing &&
    unit.coverDrawing === pump.coverDrawing && unit.standardPlan === flush && unit.projectCooling === cooling),
  unit => load(selectScope('unit', unit)));

  function showDimensions(model) {
    const panel = el('dimensions');
    const worksheet = model.checkBasis?.worksheet;
    const ref = dimensions?.[model.id] ?? (worksheet ? {
      series: model.series, size: model.size, bearingFrame: model.bearingFrame, apiEdition: model.apiEdition,
      key: model.model, workbook: worksheet.workbook, sheet: worksheet.sheet, rows: [worksheet.row],
      values: Object.entries(worksheet.values).filter(([key]) => !key.startsWith('DN'))
    } : undefined);
    const values = el('dimension-values');
    values.replaceChildren();
    if (!ref || ref.series !== model.series || ref.size !== model.size ||
        ref.bearingFrame !== model.bearingFrame || ref.apiEdition !== (model.apiEdition ?? null)) {
      panel.hidden = true;
      return;
    }
    panel.hidden = false;
    const source = ref.rows.length ? ref.sheet + ' · 第 ' + ref.rows.join('、') + ' 行' : '';
    el('dimension-source').textContent = [ref.key, ref.workbook, source].filter(Boolean).join(' · ');
    const shaft = model.checkBasis?.shaftDimension;
    const shaftNote = shaft ? '本装配轴端基准：' + shaft.symbol + ' = ' + shaft.expected + ' mm。' : '';
    el('dimension-note').textContent = ref.key
      ? [shaftNote, '仅供尺寸参考，非安装或制造依据。', ref.jacketReference ? '未核实夹套尺寸。' : '',
        shaft ? '' : ref.footnote].filter(Boolean).join(' ')
      : '仅匹配公称尺寸，未匹配轴承架。' +
        (ref.candidateFrames.length ? '工作表轴承架：' + ref.candidateFrames.join('、') + '。' : '');
    for (const [symbol, value] of ref.values ?? []) {
      const term = document.createElement('dt');
      const dimension = document.createElement('dd');
      const label = symbol === 'f (left)' ? 'f' : symbol === 'f (long)' ? 'f*' : symbol;
      term.textContent = shaft?.symbol === label ? label + '（当前装配）' : label;
      dimension.textContent = typeof value === 'number' ? value + ' mm' : value;
      values.append(term, dimension);
    }
  }

  function draw() {
    if (!root.hidden && lastWidth && lastHeight) renderer.render(scene, camera);
  }
  function fit(direction) {
    if (!assembly || !lastWidth || !lastHeight) return;
    const bounds = new THREE.Box3().setFromObject(assembly);
    const size = bounds.getSize(new THREE.Vector3());
    const target = bounds.getCenter(new THREE.Vector3());
    grid.position.y = bounds.min.y - assembledSize * 0.04;
    const forward = direction.clone().normalize();
    const side = new THREE.Vector3().crossVectors(camera.up, forward).normalize();
    const up = new THREE.Vector3().crossVectors(forward, side);
    const vertical = Math.tan(THREE.MathUtils.degToRad(camera.fov * 0.5));
    let distance = 0;
    for (const x of [-1, 1]) for (const y of [-1, 1]) for (const z of [-1, 1]) {
      const corner = new THREE.Vector3(x * size.x / 2, y * size.y / 2, z * size.z / 2);
      distance = Math.max(distance, corner.dot(forward) + 1.17 *
        Math.max(Math.abs(corner.dot(up)) / vertical, Math.abs(corner.dot(side)) / (vertical * camera.aspect)));
    }
    controls.target.copy(target);
    controls.minDistance = assembledSize * 0.08;
    controls.maxDistance = assembledSize * 7;
    camera.position.copy(target).addScaledVector(forward, distance);
    controls.update();
    draw();
  }
  new ResizeObserver(() => {
    if (!canvas.clientWidth || !canvas.clientHeight) return;
    const changed = lastWidth !== canvas.clientWidth || lastHeight !== canvas.clientHeight;
    lastWidth = canvas.clientWidth;
    lastHeight = canvas.clientHeight;
    renderer.setSize(lastWidth, lastHeight, false);
    camera.aspect = lastWidth / lastHeight;
    camera.updateProjectionMatrix();
    if (changed && assembly) fit(camera.position.clone().sub(controls.target));
    else draw();
  }).observe(canvas);
  controls.addEventListener('change', draw);
  el('fit').onclick = () => fit(directions.iso);
  el('front').onclick = () => fit(directions.front);
  el('side').onclick = () => fit(directions.side);

  function loadGeometry(asset) {
    const file = catalog.assets[asset]?.file;
    if (!file || !/^(?:part-[a-f0-9]{12}|ore-part-[a-f0-9]{16})-[a-f0-9]{12}\.glb$/.test(file))
      return Promise.reject(new Error('Missing part asset: ' + asset));
    return loader.loadAsync('/pump-models/parts/' + file).then(gltf => {
      const mesh = gltf.scene.children[0];
      if (!mesh?.isMesh || !mesh.geometry?.attributes.position?.count) throw new Error('Empty part: ' + asset);
      mesh.material.dispose();
      return mesh.geometry;
    });
  }

  async function loadGeometries(nodes, existing = new Map()) {
    const assets = new Set();
    function scan(items) {
      for (const node of items) {
        if (!node.asset) scan(node.children);
        else if (!existing.has(node.asset)) assets.add(node.asset);
      }
    }
    scan(nodes);
    const settled = await Promise.allSettled([...assets].map(async id => [id, await loadGeometry(id)]));
    const meshes = settled.filter(result => result.status === 'fulfilled').map(result => result.value);
    const failure = settled.find(result => result.status === 'rejected');
    if (failure) {
      meshes.forEach(([, mesh]) => mesh.dispose());
      throw failure.reason;
    }
    return meshes;
  }

  function place(node, parent, depth, geometry) {
    const instance = new THREE.Group();
    const base = new THREE.Matrix4().set(...node.transform);
    instance.matrixAutoUpdate = false;
    instance.matrix.copy(base);
    parent.add(instance);
    const { title, material } = description(node);
    const entry = { node, title, instance, base, depth, offset: new THREE.Vector3() };
    entries.set(node.id, entry);
    if (node.asset) {
      const mesh = new THREE.Mesh(geometry.get(node.asset),
        new THREE.MeshStandardMaterial({ color: materials[material],
          roughness: 0.48, metalness: 0.25 }));
      mesh.userData.part = node.id;
      leafMeshes.push(mesh);
      entry.mesh = mesh;
      instance.add(mesh);
    } else for (const child of node.children) place(child, instance, depth + 1, geometry);
  }

  function calculateOffsets(model) {
    assembly.updateMatrixWorld(true);
    const modelCenter = new THREE.Box3().setFromObject(assembly).getCenter(new THREE.Vector3());
    for (const node of model.nodes) {
      const entry = entries.get(node.id);
      const center = new THREE.Box3().setFromObject(entry.instance).getCenter(new THREE.Vector3());
      const preferred = node.explode;
      if (preferred) entry.offset.set(...preferred);
      else entry.offset.copy(center.sub(modelCenter)).multiplyScalar(0.45);
    }
    for (const entry of entries.values()) if (entry.depth) calculateChildOffset(entry);
  }

  function calculateChildOffset(entry) {
    const parent = entry.instance.parent;
    const center = new THREE.Box3().setFromObject(entry.instance).getCenter(new THREE.Vector3());
    const groupCenter = new THREE.Box3().setFromObject(parent).getCenter(new THREE.Vector3());
    entry.offset.copy(parent.worldToLocal(center).sub(parent.worldToLocal(groupCenter))).multiplyScalar(0.48);
  }

  function applyExplosion(entry, t) {
    entry.instance.matrix.copy(entry.base);
    const values = entry.instance.matrix.elements;
    values[12] += t * entry.offset.x;
    values[13] += t * entry.offset.y;
    values[14] += t * entry.offset.z;
    entry.instance.matrixWorldNeedsUpdate = true;
  }

  explode.oninput = () => {
    const t = Number(explode.value) / 100;
    for (const entry of entries.values()) applyExplosion(entry, t);
    fit(camera.position.clone().sub(controls.target));
  };

  function select(entry) {
    if (selected) {
      selected.button?.setAttribute('aria-pressed', 'false');
      selected.mesh.material.emissive.setHex(0);
    }
    selected = entry;
    el('part-info').hidden = !entry;
    if (entry) {
      entry.button?.setAttribute('aria-pressed', 'true');
      entry.mesh.material.emissive.setHex(0x357d76);
      el('part-name').textContent = entry.title;
      el('part-source').textContent = entry.node.name || entry.title;
    }
    draw();
  }

  function makePartRow(node) {
    const entry = entries.get(node.id);
    const row = document.createElement('div');
    row.className = node.asset ? 'model-part' : 'model-part model-group';
    const visible = document.createElement('input');
    visible.type = 'checkbox';
    visible.checked = entry.instance.visible;
    visible.setAttribute('aria-label', '显示 ' + entry.title);
    visible.onchange = () => {
      entry.instance.visible = visible.checked;
      if (!visible.checked && selected && (selected === entry || selected.node.id.startsWith(node.id + '.'))) select(undefined);
      draw();
    };
    entry.checkbox = visible;
    row.append(visible);
    if (node.asset) {
      const button = document.createElement('button');
      button.type = 'button';
      button.textContent = entry.title;
      button.title = node.name || entry.title;
      button.setAttribute('aria-pressed', 'false');
      button.onclick = () => {
        let part = entry;
        while (part) {
          part.checkbox.checked = part.instance.visible = true;
          const index = part.node.id.lastIndexOf('.');
          part = index < 0 ? undefined : entries.get(part.node.id.slice(0, index));
        }
        select(entry);
      };
      entry.button = button;
      row.append(button);
      return row;
    }
    const heading = document.createElement('strong');
    heading.textContent = entry.title;
    row.append(heading);
    const group = document.createElement('div');
    group.className = 'model-part-group';
    group.append(row, ...node.children.map(makePartRow));
    return group;
  }
  el('show-all').onclick = () => {
    for (const entry of entries.values()) entry.checkbox.checked = entry.instance.visible = true;
    draw();
  };

  let pointer;
  canvas.addEventListener('pointerdown', event => {
    pointer = event.isPrimary && event.button === 0 ? { x: event.clientX, y: event.clientY, id: event.pointerId } : undefined;
  });
  canvas.addEventListener('pointerup', event => {
    if (!pointer || pointer.id !== event.pointerId || !assembly ||
        Math.hypot(pointer.x - event.clientX, pointer.y - event.clientY) > 6) return;
    const box = canvas.getBoundingClientRect();
    raycaster.setFromCamera(new THREE.Vector2((event.clientX - box.left) / box.width * 2 - 1,
      1 - (event.clientY - box.top) / box.height * 2), camera);
    const shown = leafMeshes.filter(mesh => {
      for (let item = mesh; item; item = item.parent) if (!item.visible) return false;
      return true;
    });
    const hit = raycaster.intersectObjects(shown, false)[0];
    select(hit ? entries.get(hit.object.userData.part) : undefined);
  });

  function showMatch(model) {
    const { match, bom } = model;
    el('match-title').textContent = match.model + ' · API ' + match.edition + ' · LK' + match.frame;
    const reference = match.dimensions;
    el('match-bom').textContent = '配套表第 ' + bom.line + ' 行 · ' +
      (reference ? reference.sheet + ' · 第 ' + reference.row + ' 行' : '未找到唯一装配尺寸行');
    el('match-bom').title = reference?.workbook ?? '';
    const fields = { DNdis: '排出口 DN', DNsuc: '吸入口 DN', e: 'e', f: 'f', h2: 'h₂' };
    el('match-dimensions').replaceChildren(...Object.entries(reference?.values ?? {}).map(([key, value]) => {
      const pair = document.createElement('div'), field = document.createElement('dt'), text = document.createElement('dd');
      field.textContent = fields[key] ?? key;
      text.textContent = value + (key.startsWith('DN') ? '' : ' mm');
      pair.append(field, text);
      return pair;
    }));
    el('match-dimensions').hidden = !reference;
    const rows = [...(bom.bareShaft ?? []).map(assembly => ({ ...assembly,
      title: ['已核对裸轴外部装配', assembly.title].filter(Boolean).join(' · ') })),
      ...(bom.wetEnds ?? []).map(assembly => ({ ...assembly, title: '已核对泵体与' + assembly.title })),
      ...(bom.wetEnd ? [{ title: '已核对泵体与泵盖装配', code: match.model, preview: bom.wetEnd }] : []),
      ...bom.parts.filter(part => part.state !== 'internal').map(part => ({ ...part, code: part.drawing })),
      ...match.bearingFiles.map(code => ({ title: '轴承单元 · ' + bearingCooling[code.split('-').at(-1)], code,
        state: 'saved-unit', preview: match.bearing.find(item => item.code === code)?.preview }))];
    el('match-rows').replaceChildren(...rows.map(part => {
      const row = document.createElement('tr');
      row.insertCell().textContent = part.title;
      row.insertCell().textContent = part.code;
      const cell = row.insertCell();
      if (part.preview) {
        const button = document.createElement('button');
        button.type = 'button';
        button.textContent = '预览';
        button.setAttribute('aria-label', '预览 ' + part.title + ' ' + part.code);
        button.onclick = () => {
          returnMatch = model;
          const preview = models.find(m => m.id === part.preview);
          load(selectScope(browseScope(preview), preview));
        };
        cell.append(button);
      } else {
        cell.textContent = { multiple: '待确认 CAD 版本', 'export-failed': '原始模型未能生成', pending: '已匹配源文件，待生成',
          'saved-unit': '源装配待核对', missing: '未找到同图号原始模型' }[part.state] ?? '无预览';
      }
      return row;
    }));
  }

  let currentGeometry = new Map();
  function showSource(model, baseplate) {
    const source = el('source-remark');
    const unresolved = model.unresolvedOccurrences ?? [];
    source.textContent = [baseplate ? baseplate.baseplateComparison.swap.remark : model.sourceRemark,
      unresolved.length && ('源装配有 ' + unresolved.length + ' 项未找到：' + [...new Set(unresolved)].join('、'))]
      .filter(Boolean).join(' ');
    source.hidden = !source.textContent;
  }

  function showBaseplateOptions(unit) {
    const panel = el('baseplate-options');
    const style = el('baseplate-style');
    const notice = el('baseplate-status');
    const choices = unit?.scope === 'unit' ? models.flatMap(reference => {
      const comparison = reference.baseplateComparison;
      const swap = comparison?.swap;
      const original = swap && unit.nodes.find(node => node.id === swap.node && node.sha256 === swap.baseplateSha256);
      return comparison?.target === unit.id && swap?.unitSha256 === unit.assemblySha256 && original
        ? [{ reference, original }] : [];
    }) : [];
    panel.hidden = !choices.length;
    style.onchange = null;
    delete root.dataset.activeBaseplate;
    if (!choices.length) return;
    root.dataset.activeBaseplate = unit.id;
    fillOptions(style, [new Option('ZA 原装底座', unit.id), ...choices.map(({ reference }) =>
      new Option(reference.baseplateComparison.label, reference.id))], unit.id);
    notice.textContent = '';
    let current;
    style.onchange = async () => {
      const choice = choices.find(({ reference }) => reference.id === style.value);
      if (choice === current) return;
      const version = loadId;
      const original = (choice ?? current).original;
      const swap = choice?.reference.baseplateComparison.swap;
      const replacement = choice ? {
        id: original.id, name: choice.reference.model + ' 半集液底座',
        transform: swap.transform,
        children: (swap.outline?.nodes ?? choice.reference.nodes).map(node => ({ ...node, id: original.id + '.' + node.id }))
      } : original;
      style.disabled = true;
      notice.textContent = '正在加载底座…';
      try {
        const meshes = await loadGeometries([replacement], currentGeometry);
        if (version !== loadId) {
          meshes.forEach(([, geometry]) => geometry.dispose());
          return;
        }
        for (const [id, geometry] of meshes) currentGeometry.set(id, geometry);
        const old = entries.get(original.id);
        const row = old.checkbox.closest('.model-part-group');
        const isBaseplate = id => id === original.id || id.startsWith(original.id + '.');
        if (selected && isBaseplate(selected.node.id)) select(undefined);
        assembly.remove(old.instance);
        for (const [id, entry] of entries) {
          if (!isBaseplate(id)) continue;
          if (entry.mesh) {
            leafMeshes.splice(leafMeshes.indexOf(entry.mesh), 1);
            entry.mesh.material.dispose();
          }
          entries.delete(id);
        }
        place(replacement, assembly, 0, currentGeometry);
        const mounted = entries.get(original.id);
        mounted.instance.visible = old.instance.visible;
        mounted.offset.copy(old.offset);
        assembly.updateMatrixWorld(true);
        const amount = Number(explode.value) / 100;
        for (const [id, entry] of entries) if (isBaseplate(id) && entry.depth) calculateChildOffset(entry);
        for (const [id, entry] of entries) if (isBaseplate(id)) applyExplosion(entry, amount);
        row.replaceWith(makePartRow(replacement));
        el('part-count').textContent = leafMeshes.length + ' 件';
        current = choice;
        root.dataset.activeBaseplate = current?.reference.id ?? unit.id;
        const comparison = current?.reference.baseplateComparison;
        notice.textContent = comparison?.swap?.status ?? comparison?.reason ?? '';
        showSource(unit, current?.reference);
        draw();
      } catch (error) {
        if (version !== loadId) return;
        style.value = current?.reference.id ?? unit.id;
        notice.textContent = '底座加载失败，已保留当前装配。请重试。';
        console.error(error);
      } finally {
        if (version === loadId) style.disabled = false;
      }
    };
  }

  async function load(model) {
    showUnitPlans(model && ['pump', 'bare-shaft'].includes(browseScope(model)) &&
      apiEditions[model.series]?.includes(editionOf(model)) ? model : null);
    if (model && (active?.id === model.id || pendingId === model.id)) return;
    const version = ++loadId;
    pendingId = model?.id;
    delete root.dataset.activeModel;
    showBaseplateOptions();
    el('layout').hidden = scopeSelect.value === 'match' && !!model;
    el('matches').hidden = !el('layout').hidden;
    el('back-match').hidden = !returnMatch || el('layout').hidden;
    status.textContent = model ? '正在加载 ' + model.model + '…'
      : '该系列与版次暂无' + (scopeSelect.value === 'pump' ? '已标注的整泵装配' : '零件模型') + '。';
    status.hidden = false;
    el('retry').hidden = true;
    exportNote.hidden = true;
    el('identity').hidden = true;
    el('component-identity').hidden = true;
    el('dimensions').hidden = true;
    el('source-remark').hidden = true;
    enabled.forEach(control => { control.disabled = true; });
    if (assembly) {
      select(undefined);
      scene.remove(assembly);
      if (grid) {
        scene.remove(grid);
        grid.geometry.dispose();
        grid.material.dispose();
      }
      leafMeshes.forEach(mesh => mesh.material.dispose());
      for (const geometry of currentGeometry.values()) geometry.dispose();
      currentGeometry = new Map();
      assembly = grid = active = undefined;
      entries.clear();
      leafMeshes.length = 0;
      el('parts').replaceChildren();
      el('part-count').textContent = '';
      draw();
    }
    if (!model) return;
    if (model.match) {
      showMatch(model);
      active = model;
      pendingId = undefined;
      root.dataset.activeModel = model.id;
      return;
    }
    try {
      const meshes = await loadGeometries(model.nodes);
      if (version !== loadId) {
        meshes.forEach(([, mesh]) => mesh.dispose());
        return;
      }
      currentGeometry = new Map(meshes);
      assembly = new THREE.Group();
      model.nodes.forEach(node => place(node, assembly, 0, currentGeometry));
      scene.add(assembly);
      const bounds = new THREE.Box3().setFromObject(assembly);
      const size = bounds.getSize(new THREE.Vector3());
      assembledSize = Math.max(size.x, size.y, size.z);
      calculateOffsets(model);
      grid = new THREE.GridHelper(assembledSize * 3, 24, 0xb2c4c2, 0xc5d4d1);
      grid.position.copy(bounds.getCenter(new THREE.Vector3()));
      scene.add(grid);
      el('parts').replaceChildren(...model.nodes.map(makePartRow));
      el('part-count').textContent = leafMeshes.length + ' 件';
      const isPart = ['part', 'inventory-part'].includes(model.kind);
      const bareShaft = scopeOf(model) === 'bare-shaft';
      const isPump = ['pump', 'unit'].includes(scopeOf(model)) || bareShaft;
      el('parts-title').textContent = isPart ? '零件' : '装配零件';
      el('identity').hidden = !isPump;
      if (isPump) {
        el('api-edition').textContent = model.apiEdition == null ? '未标注' :
          '第 ' + model.apiEdition + ' 版' + (model.editionBasis?.casingCoverChainRow ? '（泵体/泵盖）' : '');
        const code = bearingMatch(model)?.[2];
        el('bearing-frame').textContent = code ? model.bearingFrame + ' · ' + bearingCooling[code] : model.bearingFrame || '—';
        el('casing-drawing').textContent = model.casingDrawing ?? '—';
        el('cover-drawing').textContent = model.coverDrawing ?? '—';
        el('seal').textContent = model.seal || '—';
        el('drain').textContent = model.warmUpDrain || '—';
        showDimensions(model);
      }
      showSource(model);
      if (model.kind === 'part') {
        el('component-identity').hidden = false;
        el('designation').textContent = model.designation;
        el('drawing').textContent = model.drawing;
      }
      exportNote.textContent = isPart
        ? '零件预览，非整泵装配' + (model.requiresUpdate ? ' · 保存状态，源文件待更新' : '')
        : bareShaft ? '裸轴外部装配'
          : model.scope === 'baseplate' ? 'SolidWorks 底座存档参考'
          : !isPump ? '独立组件，未指定整泵配置'
          : model.missing?.length ? '源装配未含：' + model.missing.map(part => omissions[part] ?? part).join('、') : '';
      exportNote.hidden = !exportNote.textContent;
      explode.value = '0';
      enabled.forEach(control => { control.disabled = false; });
      explode.disabled = isPart;
      active = model;
      status.hidden = true;
      showBaseplateOptions(model);
      root.dataset.activeModel = model.id;
      fit(directions.iso);
    } catch (error) {
      if (version !== loadId) return;
      status.textContent = '装配零件加载失败。请重试或检查应用文件。';
      status.hidden = false;
      el('retry').hidden = false;
      console.error(error);
    } finally {
      if (version === loadId) pendingId = undefined;
    }
  }

  const pumpBrowser = () => ['pump', 'unit', 'match', 'parts', 'bare-shaft'].includes(scopeSelect.value);
  const familyBrowser = () => pumpBrowser() || scopeSelect.value === 'archive';
  const scoped = () => models.filter(model => browseScope(model) === scopeSelect.value);
  const byFamily = () => scoped().filter(model => !familyBrowser() || model.series === familySelect.value);
  const byEdition = () => byFamily().filter(model => !pumpBrowser() || editionOf(model) === editionSelect.value);
  const byModel = () => byEdition().filter(model => modelGroup(model) === pumpSelect.value);
  const sorted = values => [...new Set(values)].sort(order.compare);
  function fillOptions(select, options, value) {
    select.replaceChildren(...options);
    select.disabled = !options.length;
    if (options.some(option => option.value === value && !option.disabled)) select.value = value;
  }
  function compatibleFrames() {
    // Engineering codes such as ZE150-3500 carry the LK size before the three-digit impeller size.
    const frame = /^Z[AEF]\d+-(\d)\d{3}$/.exec(pumpSelect.value)?.[1];
    const edition = editionSelect.value;
    if (frame == null || !edition) return undefined;
    const prefix = 'Z' + edition + '-LK' + frame;
    return catalog.models.filter(model => scopeOf(model) === 'bearing' && bearingMatch(model)?.[1] === prefix);
  }
  function configs(preferred) {
    const mode = bearingSelect.value;
    const parts = scopeSelect.value === 'parts';
    const models = mode ? (parts ? compatibleFrames() ?? [] : byModel())
      .filter(model => bearingMatch(model)?.[2] === mode) : byModel();
    fillOptions(configSelect, models.map(model => new Option(configLabel(model), model.id)), preferred?.id);
    return models.find(model => model.id === configSelect.value);
  }
  function selectBearing(preferred) {
    const parts = scopeSelect.value === 'parts';
    const pump = ['pump', 'bare-shaft', 'unit'].includes(scopeSelect.value);
    const options = parts ? compatibleFrames() : pump ? byModel() : undefined;
    const modes = new Set(options?.map(model => bearingMatch(model)?.[2]).filter(Boolean));
    el('bearing-field').hidden = !(parts ? options : pump && modes.size);
    const choices = Object.entries(bearingCooling).map(([code, name]) => {
      const available = modes.has(code);
      const option = new Option(code + ' · ' + name + (available ? '' : ' · 暂无模型'), code);
      option.disabled = !available;
      return option;
    });
    fillOptions(bearingSelect, [new Option(parts ? '泵体 / 泵盖' : '全部已保存', ''), ...choices],
      pump ? bearingMatch(preferred ?? {})?.[2] : '');
    return configs(preferred);
  }
  function selectSize(preferred) {
    const names = sorted(byEdition().map(modelGroup));
    const family = familySelect.value;
    fillOptions(pumpSelect, names.map(name => new Option(
      familyBrowser() && name.startsWith(family) && /^\d/.test(name.slice(family.length)) ? name.slice(family.length) : name, name)),
    preferred ? modelGroup(preferred) : pumpSelect.value);
    return selectBearing(preferred);
  }
  function selectEdition(preferred) {
    const editions = ['bare-shaft', 'unit'].includes(scopeSelect.value) ? sorted(byFamily().map(editionOf))
      : pumpBrowser() ? apiEditions[familySelect.value] ?? [] : [];
    fillOptions(editionSelect, editions.map(edition => new Option('第 ' + edition + ' 版', edition)),
      preferred ? editionOf(preferred) : editionSelect.value);
    return selectSize(preferred);
  }
  function selectFamily(preferred) {
    const families = pumpBrowser() && !['bare-shaft', 'unit'].includes(scopeSelect.value)
      ? Object.keys(apiEditions) : sorted(scoped().map(model => model.series).filter(Boolean));
    fillOptions(familySelect, families.map(series => new Option(series, series)),
      preferred?.series ?? familySelect.value);
    return selectEdition(preferred);
  }
  function selectScope(scope, preferred) {
    scopeSelect.value = scope;
    el('family-field').hidden = !familyBrowser();
    el('edition-field').hidden = !pumpBrowser();
    return familyBrowser() ? selectFamily(preferred) : selectSize(preferred);
  }
  function change(choose) {
    returnMatch = undefined;
    updateContext(undefined);
    load(choose());
  }
  scopeSelect.onchange = () => change(() => selectScope(scopeSelect.value));
  familySelect.onchange = () => change(selectEdition);
  editionSelect.onchange = () => change(selectSize);
  pumpSelect.onchange = () => change(selectBearing);
  bearingSelect.onchange = () => change(configs);
  configSelect.onchange = () => change(() => models.find(model => model.id === configSelect.value));
  el('back-match').onclick = () => {
    const match = returnMatch;
    returnMatch = undefined;
    if (match) load(selectScope('match', match));
  };

  function updateContext(context) {
    sourceContext = context;
    const note = el('selection-context');
    note.textContent = context ? '对应 ' + context.title + ' 水力尺寸。以下为参考装配，不代表已选定机械配置。' : '';
    note.hidden = !context;
  }
  async function open(context) {
    updateContext(context);
    try {
      [catalog, dimensions] = await Promise.all([catalog ?? pumpModelCatalog(), dimensions ?? pumpDimensionReferences()]);
      models ??= [...catalog.models, ...(catalog.originalMatches ?? []).flatMap(match => match.rows.map(bom => ({
        id: 'match-' + match.model + '-' + match.edition + '-' + bom.line, scope: 'match', model: match.model,
        series: match.series, apiEdition: match.edition, configLabel: bom.designation + ' · 配套表 ' + bom.line, match, bom
      })))];
      if (root.hidden) return;
      const current = sourceContext;
      const firstVisit = !scopeSelect.options.length;
      if (firstVisit) {
        scopeSelect.replaceChildren(...Object.entries(scopes).filter(([key]) => models.some(model => browseScope(model) === key))
          .map(([key, name]) => new Option(name, key)));
        scopeSelect.disabled = false;
      }
      const reference = models.find(model => model.id === current?.id);
      if (!reference && !firstVisit) {
        await load(models.find(model => model.id === configSelect.value));
        draw();
        return;
      }
      const preferred = reference ?? active ?? catalog.models[0];
      await load(selectScope(browseScope(preferred), preferred));
      draw();
    } catch (error) {
      status.textContent = '无法加载三维模型目录。';
      status.hidden = false;
      el('retry').hidden = false;
      console.error(error);
    }
  }
  el('retry').onclick = () => open(sourceContext);
  return { open };
}
