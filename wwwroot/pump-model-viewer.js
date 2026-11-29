import * as THREE from '/sdoc-assets/vendor/three.module.js';
import { OrbitControls } from './vendor/pump-3d/controls/OrbitControls.js';
import { GLTFLoader } from './vendor/pump-3d/loaders/GLTFLoader.js';
import { pumpModelCatalog } from './pump-model-link.js';

const materials = { casing: 0x287679, cover: 0x507f83, bearing: 0x465a64, shaft: 0xa3b2bc,
  seal: 0xc19a60, drain: 0x839199, fastener: 0x596b76 };
const labels = [
  [/Volute Casing/i, '泵体', 'casing'], [/Casing Cover/i, '泵盖', 'cover'],
  [/Casing Drain|Warm Up/i, '暖泵排液管组', 'drain'], [/^Z8-LK2-QWL/i, '轴承架组件', 'bearing'],
  [/Seal_Z/i, '机械密封', 'seal'], [/Bearing Bracket/i, '轴承架', 'bearing'],
  [/Bearing Cover/i, '轴承端盖', 'bearing'], [/Shaft/i, '泵轴', 'shaft'],
  [/Oil.*(Glass|Window|Sight)|Sight.*Oil/i, '油位视镜', 'fastener'],
  [/Breather|Air Release Filter/i, '呼吸器', 'fastener'], [/Constant Level Oiler/i, '恒位油杯', 'fastener'],
  [/Eye.*Bolt/i, '吊环螺栓', 'fastener'],
  [/Plug/i, '堵头', 'fastener'], [/Flange/i, '法兰', 'drain'],
  [/Elbow/i, '弯头', 'drain'], [/Tee/i, '三通', 'drain'],
  [/Nipple|Pipe|Tube/i, '管段', 'drain'],
];
const directions = { iso: new THREE.Vector3(1.15, 0.72, 1.35), front: new THREE.Vector3(0, 0, 1),
  side: new THREE.Vector3(1, 0, 0) };
const omissions = { impeller: '叶轮', motor: '电机', baseplate: '底座' };
const scopes = { pump: '整泵装配', 'parts-ZA': 'ZA 泵零件', 'parts-ZE': 'ZE 泵零件',
  'parts-ZF': 'ZF 泵零件', bearing: '轴承架组件', drain: '排液管组' };
const scopeOf = model => model.scope ?? 'pump';
const modelGroup = model => scopeOf(model) === 'drain' ? model.model.split('_', 1)[0] : model.model;
const order = new Intl.Collator('zh-CN', { numeric: true });

function description(node) {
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
  let catalog, active, pendingId, sourceContext, selected, assembly, grid, loadId = 0;
  let lastWidth = 0, lastHeight = 0, assembledSize = 0;
  const scopeSelect = el('scope'), pumpSelect = el('pump'), configSelect = el('config'), explode = el('explode');
  const enabled = [explode, el('front'), el('side'), el('fit'), el('show-all')];
  const exportNote = el('footnote'), status = el('status');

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
    if (!file || !/^part-[a-f0-9-]+\.glb$/.test(file)) return Promise.reject(new Error('Missing part asset: ' + asset));
    return loader.loadAsync('/pump-models/parts/' + file).then(gltf => {
      const mesh = gltf.scene.children[0];
      if (!mesh?.isMesh || !mesh.geometry?.attributes.position?.count) throw new Error('Empty part: ' + asset);
      mesh.material.dispose();
      return mesh.geometry;
    });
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
        new THREE.MeshStandardMaterial({ color: materials[material], roughness: 0.48, metalness: 0.25 }));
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
    for (const entry of entries.values()) {
      if (!entry.depth) continue;
      const parent = entry.instance.parent;
      const center = new THREE.Box3().setFromObject(entry.instance).getCenter(new THREE.Vector3());
      const groupCenter = new THREE.Box3().setFromObject(parent).getCenter(new THREE.Vector3());
      entry.offset.copy(parent.worldToLocal(center).sub(parent.worldToLocal(groupCenter))).multiplyScalar(0.48);
    }
  }

  explode.oninput = () => {
    const t = Number(explode.value) / 100;
    for (const entry of entries.values()) {
      entry.instance.matrix.copy(entry.base);
      const values = entry.instance.matrix.elements;
      values[12] += t * entry.offset.x;
      values[13] += t * entry.offset.y;
      values[14] += t * entry.offset.z;
      entry.instance.matrixWorldNeedsUpdate = true;
    }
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
      el('part-source').textContent = entry.node.name;
    }
    draw();
  }

  function makePartRow(node) {
    const entry = entries.get(node.id);
    const row = document.createElement('div');
    row.className = node.asset ? 'model-part' : 'model-part model-group';
    const visible = document.createElement('input');
    visible.type = 'checkbox';
    visible.checked = true;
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
      button.title = node.name;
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

  let currentMeshes = [];
  async function load(model) {
    if (!model || active?.id === model.id || pendingId === model.id) return;
    const version = ++loadId;
    pendingId = model.id;
    delete root.dataset.activeModel;
    status.textContent = '正在加载 ' + model.model + '…';
    status.hidden = false;
    el('retry').hidden = true;
    exportNote.hidden = true;
    el('identity').hidden = true;
    el('component-identity').hidden = true;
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
      currentMeshes.forEach(mesh => mesh.dispose());
      currentMeshes = [];
      assembly = grid = active = undefined;
      entries.clear();
      leafMeshes.length = 0;
      el('parts').replaceChildren();
      el('part-count').textContent = '';
      draw();
    }
    try {
      const assets = new Set();
      function scan(nodes) {
        for (const node of nodes) node.asset ? assets.add(node.asset) : scan(node.children);
      }
      scan(model.nodes);
      const settled = await Promise.allSettled([...assets].map(async id => [id, await loadGeometry(id)]));
      const meshes = settled.filter(result => result.status === 'fulfilled').map(result => result.value);
      const failure = settled.find(result => result.status === 'rejected');
      if (failure || version !== loadId) {
        meshes.forEach(([, mesh]) => mesh.dispose());
        if (version !== loadId) return;
        throw failure.reason;
      }
      currentMeshes = meshes.map(([, mesh]) => mesh);
      const geometry = new Map(meshes);
      assembly = new THREE.Group();
      model.nodes.forEach(node => place(node, assembly, 0, geometry));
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
      const isPart = model.kind === 'part';
      const isPump = scopeOf(model) === 'pump';
      el('parts-title').textContent = isPart ? '零件' : '装配零件';
      el('identity').hidden = !isPump;
      if (isPump) {
        el('seal').textContent = model.seal || '—';
        el('drain').textContent = model.warmUpDrain || '—';
      }
      if (isPart) {
        el('component-identity').hidden = false;
        el('designation').textContent = model.designation;
        el('drawing').textContent = model.drawing;
      }
      exportNote.textContent = isPart
        ? '零件预览，非整泵装配' + (model.requiresUpdate ? ' · 保存状态，源文件待更新' : '')
        : !isPump ? '独立组件，未指定整泵配置'
          : model.missing?.length ? '源装配未含：' + model.missing.map(part => omissions[part] ?? part).join('、') : '';
      exportNote.hidden = !exportNote.textContent;
      explode.value = '0';
      enabled.forEach(control => { control.disabled = false; });
      explode.disabled = isPart;
      active = model;
      status.hidden = true;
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

  function configs(id) {
    const models = catalog.models.filter(model => scopeOf(model) === scopeSelect.value && modelGroup(model) === pumpSelect.value);
    configSelect.replaceChildren(...models.map(model => new Option(
      scopeOf(model) === 'drain' ? model.model.replace(/^\d+_Casing Drain_/, '').replaceAll('_', ' · ')
        : model.configLabel ?? ('API ' + model.apiEdition + ' · ' + model.bearingFrame), model.id)));
    if (models.some(model => model.id === id)) configSelect.value = id;
    return models.find(model => model.id === configSelect.value);
  }
  function selectScope(scope, modelCode, id) {
    scopeSelect.value = scope;
    const names = [...new Set(catalog.models.filter(model => scopeOf(model) === scope).map(modelGroup))];
    pumpSelect.replaceChildren(...names.sort(order.compare).map(name => new Option(name)));
    if (names.includes(modelCode)) pumpSelect.value = modelCode;
    return configs(id);
  }
  scopeSelect.onchange = () => { updateContext(undefined); load(selectScope(scopeSelect.value)); };
  pumpSelect.onchange = () => { updateContext(undefined); load(configs()); };
  configSelect.onchange = () => { updateContext(undefined); load(catalog.models.find(model => model.id === configSelect.value)); };

  function updateContext(context) {
    sourceContext = context;
    const note = el('selection-context');
    note.textContent = context ? '对应 ' + context.title + ' 水力尺寸。以下为参考装配，不代表已选定机械配置。' : '';
    note.hidden = !context;
  }
  async function open(context) {
    updateContext(context);
    try {
      catalog ??= await pumpModelCatalog();
      if (root.hidden) return;
      const current = sourceContext;
      if (!scopeSelect.options.length) {
        const available = new Set(catalog.models.map(scopeOf));
        scopeSelect.replaceChildren(...Object.entries(scopes).filter(([key]) => available.has(key))
          .map(([key, name]) => new Option(name, key)));
        scopeSelect.disabled = pumpSelect.disabled = configSelect.disabled = false;
      }
      const reference = catalog.models.find(model => model.id === current?.id);
      const preferred = reference ?? active ?? catalog.models[0];
      await load(selectScope(scopeOf(preferred), modelGroup(preferred), preferred.id));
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
