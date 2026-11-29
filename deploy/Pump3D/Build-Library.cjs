const fs = require('node:fs');
const path = require('node:path');
const { makeGlb, read, json, hash } = require('./Build-Pilot.cjs');

const [action, auditOrObj, work, rootOrOutput, pilotPath] = process.argv.slice(2);
const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
const partColumns = [['B', 'casing'], ['AB', 'single-cover'], ['AD', 'double-cover'], ['AF', 'plan01-cover']];
const titles = { casing: '泵体', 'single-cover': '单封泵盖', 'double-cover': '双封泵盖', 'plan01-cover': 'Plan 01 泵盖' };
const cell = (row, key) => String(row[key]?.Value ?? '').trim();
function drawing(value) {
  return /^\d[- \d]*$/.test(value) ? value.replace(/[- ]/g, '') : '';
}
const leaves = nodes => nodes.flatMap(node => node.asset ? [node.asset] : leaves(node.children));
const load = file => JSON.parse(read(file));

function pilotData() {
  const catalog = load(pilotPath);
  const model = catalog.models.find(model => (model.scope ?? 'pump') === 'pump' && model.model === 'ZE100-2250');
  if (!model) throw new Error('Verified pilot configuration not found.');
  const assets = Object.fromEntries([...new Set(leaves(model.nodes))].map(id => {
    if (!catalog.assets[id]) throw new Error('Missing pilot asset: ' + id);
    return [id, catalog.assets[id]];
  }));
  return { model, assets };
}

function prepare() {
  const audit = name => load(path.join(auditOrObj, name + '.json'));
  const bom = audit('workbook-cells').flatMap(book => book.Sheets).find(sheet => sheet.Name === '泵部件');
  const features = new Map(audit('part-features').map(item => [item.Path.toLowerCase(), item]));
  const placements = new Map(audit('assembly-placements').map(item => [item.Assembly.toLowerCase(), item]));
  const pilot = pilotData();
  const originalParts = new Map(Object.entries(pilot.assets).map(([id, part]) => [part.source.toLowerCase(), { id, ...part }]));
  const byDrawing = new Map(), parts = new Map(), models = [], excluded = [], configurations = new Set(), expectedCodes = new Map();
  const inside = relative => {
    if (!relative || path.isAbsolute(relative) || relative.split(/[\\/]/).some(bit => bit === '..' || bit === '.'))
      throw new Error('Invalid library path: ' + relative);
    return path.join(rootOrOutput, relative);
  };
  const revision = file => hash(fs.readFileSync(inside(file)));
  function asset(relative) {
    const key = relative.toLowerCase();
    if (parts.has(key)) return parts.get(key);
    const existing = originalParts.get(key);
    const sha = revision(relative);
    if (existing && existing.sha256 !== sha) throw new Error('Pilot source revision changed: ' + relative);
    const part = { id: existing?.id ?? 'part-' + hash(key).slice(0, 12), relative,
      path: inside(relative), revision: sha, reuse: !!existing,
      inspectionUpdate: features.get(relative.replace(/^Pumps\\Z\\/i, '').toLowerCase())?.RequiresUpdate === true };
    parts.set(key, part);
    return part;
  }

  for (const link of audit('part-drawing-links')) {
    if (link.IsFactory || !features.get(link.Part.toLowerCase())?.Read) continue;
    const role = link.Part.startsWith('Volute Casing\\') ? 'casing' : link.Part.startsWith('Casing Cover\\') ? 'cover' : '';
    if (!role) continue;
    for (const number of link.DrawingNumbers) {
      const key = role + ':' + number;
      if (!byDrawing.has(key)) byDrawing.set(key, []);
      byDrawing.get(key).push('Pumps\\Z\\' + link.Part);
    }
  }
  for (const [row, values] of Object.entries(bom.Rows)) {
    const designation = cell(values, 'A');
    const match = /^(Z[AEF])\s*(?:(10|[78])\s+)?(\d+\s*[-–]\s*\d+)(.*)$/i.exec(designation);
    if (!match) continue;
    const series = match[1].toUpperCase();
    const model = series + match[3].replace(/\s/g, '').replace('–', '-');
    const edition = Number(/第\s*(\d+)\s*版/.exec(match[4])?.[1] || match[2]) || undefined;
    const historical = /old|旧|未转化|作废/i.test(designation);
    if (!historical) expectedCodes.set(model, series);
    for (const [column, role] of partColumns) {
      const raw = cell(values, column), number = drawing(raw);
      if (!number) continue;
      const entry = { designation, row: Number(row), column, role, drawing: number };
      if (historical) { excluded.push({ ...entry, reason: 'historical or not converted' }); continue; }
      const candidates = [...new Set(byDrawing.get((role === 'casing' ? 'casing' : 'cover') + ':' + number) ?? [])];
      if (candidates.length !== 1) {
        excluded.push({ ...entry, reason: candidates.length ? 'ambiguous CAD revisions' : 'no exact saved solid', candidates });
        continue;
      }
      const key = [designation, role, number].join('|');
      if (configurations.has(key)) continue;
      configurations.add(key);
      const part = asset(candidates[0]);
      models.push({
        id: 'component-' + hash(key).slice(0, 14), scope: 'parts-' + series, kind: 'part', series, model,
        size: model.slice(2), apiEdition: edition, configLabel: designation + ' · ' + titles[role] + ' · ' + number,
        designation, drawing: number, bomCell: column + row, source: part.relative, sourceSha256: part.revision,
        requiresUpdate: part.inspectionUpdate,
        nodes: [{ id: '1', name: path.win32.basename(part.relative, '.ipt'), asset: part.id, transform: identity }],
        count: 1, missing: [],
      });
    }
  }

  function tree(record, prefix = '', lineage = []) {
    if (!record?.Placements?.length || lineage.includes(record.Assembly)) throw new Error('Missing or recursive assembly reference');
    const nodes = record.Placements.filter(item => !item.Suppressed).map((item, i) => {
      if (item.Error || !item.LocalCandidateExists || item.TransformRowMajorCm?.length !== 16 ||
          !item.TransformRowMajorCm.every(Number.isFinite)) throw new Error('Unresolved occurrence: ' + item.Name);
      const relative = /\\SPCN-3D Library\\(.+)$/i.exec(item.LocalCandidate)?.[1];
      inside(relative);
      const id = prefix + (i + 1);
      const node = { id, name: item.Name, transform: item.TransformRowMajorCm.map((coord, n) =>
        [3, 7, 11].includes(n) ? coord / 100 : coord) };
      if (/\.ipt$/i.test(relative)) return { ...node, asset: asset(relative).id };
      if (!/^Pumps\\Z\\.*\.iam$/i.test(relative)) throw new Error('Unaudited subassembly: ' + relative);
      return { ...node, source: relative, sha256: revision(relative),
        children: tree(placements.get(relative.slice(8).toLowerCase()), id + '.', [...lineage, record.Assembly]) };
    });
    if (!nodes.length) throw new Error('No visible occurrences');
    return nodes;
  }
  for (const record of placements.values()) {
    const frame = /^Bearing Frame Assemblies\\Z\d+-LK\d+-Q[A-Z]+\.iam$/i.test(record.Assembly);
    const drain = /^Casing Drain Piping\\Z[AEF]\\.+\.iam$/i.test(record.Assembly);
    if (!frame && !drain) continue;
    const source = 'Pumps\\Z\\' + record.Assembly;
    const name = path.win32.basename(record.Assembly, '.iam');
    try {
      const nodes = tree(record);
      models.push({ id: 'subassembly-' + hash(source.toLowerCase()).slice(0, 14),
        scope: frame ? 'bearing' : 'drain', kind: 'subassembly', model: name,
        configLabel: frame ? '轴承架组件' : '排液管组', source, assemblySha256: revision(source), nodes,
        count: leaves(nodes).length, missing: [] });
    } catch (error) { excluded.push({ source, reason: error.message }); }
  }
  const pilotModel = { ...pilot.model, scope: 'pump', kind: 'pump' };
  const used = new Set(models.flatMap(model => leaves(model.nodes)));
  const plan = [...parts.values()].filter(part => used.has(part.id) && !part.reuse);
  fs.mkdirSync(work, { recursive: true });
  json(path.join(work, 'plan.json'), plan);
  json(path.join(work, 'models.json'), [pilotModel, ...models]);
  json(path.join(work, 'excluded.json'), excluded);
  json(path.join(work, 'expected-codes.json'), [...expectedCodes.entries()]);
  console.log(JSON.stringify({ plannedMeshes: plan.length, models: models.length + 1, excluded: excluded.length }));
}

function pack() {
  const pilot = pilotData();
  const models = load(path.join(work, 'models.json'));
  const skipped = load(path.join(work, 'excluded.json'));
  const assets = { ...pilot.assets }, failed = [];
  const parts = path.join(rootOrOutput, 'parts');
  fs.mkdirSync(parts, { recursive: true });
  for (const part of Object.values(pilot.assets))
    fs.copyFileSync(path.join(path.dirname(pilotPath), 'parts', part.file), path.join(parts, part.file));
  for (const entry of load(path.join(work, 'plan.json'))) {
    try {
      const glb = makeGlb(read(path.join(auditOrObj, entry.id + '.obj')), entry.id);
      const file = entry.id + '-' + hash(glb).slice(0, 12) + '.glb';
      fs.writeFileSync(path.join(parts, file), glb);
      assets[entry.id] = { file, source: entry.relative, sha256: entry.revision };
    } catch (error) { failed.push({ source: entry.relative, asset: entry.id, reason: error.code === 'ENOENT' ? 'no display export' : error.message }); }
  }
  const emitted = models.filter(model => {
    const absent = leaves(model.nodes).filter(id => !assets[id]);
    if (!absent.length) return true;
    skipped.push({ model: model.model, source: model.source, reason: 'display asset unavailable', absent });
    return false;
  });
  const used = new Set(emitted.flatMap(model => leaves(model.nodes)));
  const retained = Object.fromEntries(Object.entries(assets).filter(([id]) => used.has(id)));
  json(path.join(rootOrOutput, 'catalog.json'), { schema: 1, units: 'm', axes: 'Inventor Y up', assets: retained, models: emitted });
  const counts = {};
  for (const model of emitted) (counts[model.scope] ??= []).push(model.model);
  const summary = Object.fromEntries(Object.entries(counts).map(([scope, names]) =>
    [scope, { configurations: names.length, modelCodes: new Set(names).size }]));
  const expected = load(path.join(work, 'expected-codes.json'));
  const missingCodes = expected.filter(([model, series]) => !counts['parts-' + series]?.includes(model)).map(([model]) => model);
  const report = { summary, sourceModelCodes: expected.length, missingCodes, assetCount: Object.keys(retained).length,
    failedExports: failed, excluded: skipped };
  json(path.join(work, 'coverage.json'), report);
  console.log(JSON.stringify({ summary, meshes: report.assetCount, failedExports: failed.length, excluded: skipped.length }));
}

if (action === 'prepare' && pilotPath) prepare();
else if (action === 'pack' && pilotPath) pack();
else throw new Error('Usage: Build-Library.cjs <prepare|pack> <audit-dir|obj-dir> <work-dir> <library-dir|output-dir> <pilot-catalog>');
