const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { hash, json, makeGlb, read } = require('./Build-Pilot.cjs');
const { shaftDimension, matchesShaft } = require('./BareShaftDimensions.cjs');

const [action, work, original, workbookCells, dimensionCells, catalogFile] = process.argv.slice(2);
const load = file => JSON.parse(read(file));
const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
const editions = { ZA: [7], ZE: [8, 10], ZF: [10] };
const parts = {
  B: ['casing', '泵体'], E: ['open-casing', '开式叶轮泵体'], H: ['impeller', '叶轮 230.01'],
  K: ['impeller', '叶轮 230.02'], N: ['ring', '泵体口环 502.01'], P: ['ring', '泵体口环 502.02'],
  R: ['ring', '叶轮口环 503.01'], T: ['ring', '叶轮口环 503.02'], V: ['plate', '前耐磨板'],
  X: ['plate', '后耐磨板 135.02'], Z: ['plate', '后耐磨板 135.03'],
  AB: ['cover', '单封泵盖'], AD: ['cover', '双封泵盖'], AF: ['cover', 'Plan 01 泵盖'],
  AH: ['cover', '单封泵盖 161.02'], AJ: ['cover', '双封泵盖 161.02'], AN: ['bushing', '喉部衬套']
};
const drawing = value => {
  const digits = String(value ?? '').trim().replace(/[\s-]/g, '');
  return /^\d{10}$/.test(digits) ? digits : '';
};
const drawingInName = name => [...new Set([...name.matchAll(/(?<!\d)\d(?:[ -]*\d){9}(?!\d)/g)]
  .map(m => drawing(m[0])).filter(Boolean))];
const internal = new Set(['impeller', 'ring', 'plate', 'bushing']);
const slash = value => value.replaceAll('/', '\\');
const originalPrefix = 'Pumps0\\Z\\';
const modelKey = (name, edition) => name + ':' + edition;
const isArchive = relative => /(?:^|\\)(?:OldVersions|_old)(?:\\|$)/i.test(relative);

function pumpCode(designation) {
  const code = /^(Z[AEF])\s*(?:(10|[78])\s+)?(\d+)\s*[-–]\s*([0-8])(\d{3})(.*)$/i.exec(designation);
  if (!code || /old|旧|未转化|作废/i.test(code[6])) return;
  const [, family, prefixed, dn, frame, impeller, suffix] = code, series = family.toUpperCase();
  const edition = Number(/第\s*(\d+)\s*版/.exec(suffix)?.[1] ?? prefixed) || (series === 'ZA' ? 7 : 0);
  if (!editions[series].includes(edition)) return;
  return { series, edition, dn, frame, impeller };
}

function specifiesPump(member, code) {
  return [...member.file.matchAll(/\[[^=[\]]+=([^\[\]]+)\]/g)].some(([, value]) => {
    const declared = pumpCode(value.trim());
    return declared && Object.keys(code).every(key => declared[key] === code[key]);
  });
}

function classify(source) {
  if (/^Volute Casing\\/i.test(source)) return 'casing';
  if (/^Casing Cover\\/i.test(source)) return 'cover';
  if (/^Bearing Frame Assemblies\\Parts\\/i.test(source))
    return /(?:^|\\)Z_Shaft\b/i.test(source) ? 'shaft' : 'bearing-part';
  return '';
}

function prepare() {
  const catalog = load(catalogFile);
  const books = load(workbookCells);
  const book = books.find(b => b.Sheets.some(s => s.Name === '泵部件'));
  const workbookHash = hash(fs.readFileSync(path.join(original, book.Path)));
  assert.equal(workbookHash, 'cef51cffdaa5616187d14166944ffc843d3d014ef1951487862d5093a689ca56',
    'The original BOM changed. Re-read the workbook before generating a parts list.');
  const geometry = new Map(Object.entries(catalog.assets).map(([id, a]) => [a.sha256, id]));
  const files = fs.readdirSync(original, { recursive: true, withFileTypes: true })
    .filter(file => file.isFile() && /\.(?:ipt|iam)$/i.test(file.name))
    .map(file => slash(path.relative(original, path.join(file.parentPath ?? file.path, file.name))))
    .filter(file => !isArchive(file));
  const hashes = new Map();
  const revision = source => {
    if (!hashes.has(source)) hashes.set(source, hash(fs.readFileSync(path.join(original, source))));
    return hashes.get(source);
  };
  const saved = new Map(), factories = new Map();
  function add(map, role, number, candidate) {
    if (!number) return;
    const key = role + ':' + number;
    if (!map.has(key)) map.set(key, []);
    map.get(key).push(candidate);
  }
  for (const source of files.filter(file => /\.ipt$/i.test(file))) {
    const role = classify(source);
    if (!role) continue;
    for (const number of drawingInName(path.win32.basename(source))) add(saved, role, number, { source });
  }
  for (const factory of load(path.join(work, 'factories.json'))) {
    assert.equal(revision(factory.source), factory.revision, factory.source);
    const role = classify(factory.source);
    for (const { name, file, tableRow } of factory.members) {
      if (!name || !file || file !== path.win32.basename(file) || !/\.ipt$/i.test(file)) continue;
      for (const number of drawingInName(file)) add(factories, role, number, { source: factory.source,
        revision: factory.revision, member: { name, file, tableRow } });
    }
  }
  const bom = Object.entries(book.Sheets.find(s => s.Name === '泵部件').Rows).flatMap(([line, values]) => {
    const designation = String(values.A?.Value ?? '').trim();
    const code = pumpCode(designation);
    return code ? [{ line: Number(line), designation, code, values }] : [];
  });
  const coverUses = new Set();
  for (const { code, values } of bom) {
    for (const [col, [role]] of Object.entries(parts)) {
      const number = drawing(values[col]?.Value);
      if (role === 'cover' && number) coverUses.add([code.series, code.edition, code.dn, code.frame, code.impeller, col, number].join(':'));
    }
  }
  const jobs = new Map(), materials = new Map();
  function match(role, number, series, edition, code, column) {
    const shared = role === 'cover' && edition === 10 && code && coverUses.has(
      [series === 'ZE' ? 'ZF' : 'ZE', edition, code.dn, code.frame, code.impeller, column, number].join(':'));
    const key = [role, number, series, edition, shared ? 'shared' : '',
      role === 'cover' && code ? code.dn + '-' + code.frame + code.impeller : ''].join(':');
    if (materials.has(key)) return materials.get(key);
    const query = (role === 'open-casing' ? 'casing' : role) + ':' + number;
    const compatible = candidate => {
      const family = /^Volute Casing\\(Z[AEF])_/i.exec(candidate.source)?.[1];
      if (family && family !== series) return false;
      if (/^Casing Cover\\ZE_10th_/i.test(candidate.source)) return edition === 10 && (series === 'ZE' || shared);
      if (/^Casing Cover\\ZA ZE_/i.test(candidate.source)) return series === 'ZA' || series === 'ZE' && edition === 8;
      if (/^Casing Cover\\ZF_/i.test(candidate.source)) return series === 'ZF' || shared;
      return true;
    };
    const copies = (saved.get(query) ?? []).filter(compatible).map(c => ({ ...c, revision: revision(c.source) }));
    const uniqueCopies = [...new Map(copies.map(c => [c.revision, c])).values()];
    const sourceRows = (factories.get(query) ?? []).filter(compatible);
    const namedRows = role === 'cover' && code && sourceRows.length > 1
      ? sourceRows.filter(candidate => specifiesPump(candidate.member, code)) : [];
    // A single original row identifies the current shape even when several saved copies exist.
    const candidates = namedRows.length === 1 ? namedRows : uniqueCopies.length === 1 ? uniqueCopies
      : sourceRows.length === 1 || !uniqueCopies.length ? sourceRows : uniqueCopies;
    let result;
    if (candidates.length !== 1) {
      result = { state: candidates.length ? 'multiple' : 'missing', candidates: candidates.map(c => c.member?.file ?? c.source) };
    } else {
      const candidate = candidates[0];
      const existing = candidate.member
        ? Object.entries(catalog.assets).find(([, a]) => a.factorySha256 === candidate.revision &&
          a.factoryMember?.name === candidate.member.name && a.factoryMember?.file === candidate.member.file)?.[0]
        : geometry.get(candidate.revision);
      const id = existing ?? 'part-' + hash([candidate.revision, candidate.member?.name, candidate.member?.file].join('|')).slice(0, 12);
      if (!existing && !jobs.has(id)) jobs.set(id, { ...candidate, id,
        path: path.join(original, candidate.source), relative: originalPrefix + candidate.source });
      result = { state: candidate.member ? 'factory' : 'saved', asset: id, source: candidate.source,
        revision: candidate.revision, ...(candidate.member ? { member: candidate.member } : {}) };
    }
    materials.set(key, result);
    return result;
  }
  const tables = load(dimensionCells);
  const bySize = new Map();
  for (const [series, name] of [['ZA', 'Sheet1'], ['ZE', 'PumpDimensions_ZE_ePM_new'], ['ZF', 'PumpDimensions_ZF_ePM_new']]) {
    const book = tables.find(b => b.sheets[name]);
    for (const [row, { values: v, hidden }] of Object.entries(book.sheets[name])) {
      if (hidden || !/^\d+-\d{3}$/.test(v.A) || !/^[0-8]$/.test(v.B)) continue;
      const key = [series, v.A, v.B].join(':');
      const za = series === 'ZA';
      const reference = { DNdis: 'C', DNsuc: 'D', e: 'E', f: 'F', 'f (long)': za ? '' : 'G',
        h2: za ? 'G' : 'H', h3: za ? 'H' : 'I', h1: za ? 'I' : '', h4: za ? '' : 'J',
        c1: za ? 'J' : 'K', c2: za ? 'K' : 'L', m1: za ? 'L' : 'M', m2: za ? 'M' : 'N',
        m4: za ? 'N' : 'O', m5: za ? 'O' : 'P', n1: za ? 'P' : 'R',
        d: za ? 'W' : 'AA', l: za ? 'X' : 'AB', t: za ? 'Y' : 'AE', u: za ? 'Z' : 'AF' };
      const values = Object.fromEntries(Object.entries(reference).map(([label, column]) => [label, Number(v[column])])
        .filter(([, n]) => Number.isFinite(n) && n > 0));
      if (!bySize.has(key)) bySize.set(key, []);
      bySize.get(key).push({ sheet: name, row: Number(row), workbook: path.win32.basename(book.file), workbookSha256: book.sha256, values });
    }
  }
  const groups = new Map();
  const bearing = [];
  const placementFile = path.join(work, 'bearing-placements.json');
  const library = path.dirname(path.dirname(original));
  for (const entry of fs.existsSync(placementFile) ? load(placementFile) : []) {
    const model = path.win32.basename(entry.Assembly, '.iam');
    if (!/^Z(?:7|8|10)-LK[0-8]-Q(?:WL|FL|SL)$/.test(model) || entry.Error) continue;
    const leaf = entry.Occurrences.filter(o => !o.Suppressed);
    if (!leaf.length || leaf.some(o => o.Error || !o.Source?.endsWith('.ipt') || o.Transform?.length !== 16 ||
        !o.Transform.every(Number.isFinite))) continue;
    const libraryPath = relative => {
      assert.ok(!path.isAbsolute(relative) && relative.split(/[\\/]/).every(p => p && p !== '..' && p !== '.'));
      return path.join(library, relative);
    };
    const assemblySha256 = hash(fs.readFileSync(libraryPath(entry.Assembly)));
    assert.equal(assemblySha256, entry.SourceSha256.toLowerCase());
    const nodes = leaf.map((item, i) => {
      const file = libraryPath(item.Source);
      const sha = hash(fs.readFileSync(file));
      const asset = geometry.get(sha) ?? 'part-' + hash([sha, '', ''].join('|')).slice(0, 12);
      if (!catalog.assets[asset] && !jobs.has(asset)) jobs.set(asset, { source: item.Source, relative: item.Source,
        id: asset, path: file, revision: sha });
      return { id: String(i + 1), asset, name: item.Name, transform: item.Transform,
        reference: { path: file, sha256: sha } };
    });
    bearing.push({ id: 'original-bearing-' + model.toLowerCase(), kind: 'subassembly', scope: 'bearing',
      model, configLabel: model + ' · Pumps0', source: entry.Assembly, assemblySha256, nodes, count: nodes.length, missing: [] });
  }
  for (const { line, values, designation, code } of bom) {
    const { series, edition, dn, frame, impeller } = code;
    const model = series + dn + '-' + frame + impeller, size = dn + '-' + impeller;
    const key = modelKey(model, edition);
    if (!groups.has(key)) {
      const dimensions = bySize.get([series, size, frame].join(':')) ?? [];
      const matches = bearing.filter(m => new RegExp('^Z' + edition + '-LK' + frame + '-Q(WL|FL|SL)$').test(m.model));
      groups.set(key, { model, series, size, edition, frame: Number(frame), rows: [],
        dimensions: dimensions.length === 1 ? dimensions[0] : null,
        bearing: matches.map(m => ({ code: m.model, preview: m.id })),
        bearingFiles: files.filter(file => new RegExp('^Bearing Frame Assemblies\\\\Z' + edition + '-LK' + frame + '-Q(WL|FL|SL)\\.iam$', 'i').test(file))
          .map(file => path.win32.basename(file, '.iam')) });
    }
    const row = [];
    for (const [column, [role, title]] of Object.entries(parts)) {
      const number = drawing(values[column]?.Value);
      if (!number) continue;
      row.push({ column, title, drawing: number, ...(internal.has(role) ? { state: 'internal' } : match(role, number, series, edition, code, column)) });
    }
    if (row.length) groups.get(key).rows.push({ designation, line, parts: row });
  }
  // Shaft and bearing-unit iParts are independent of the wet-end BOM. Export the original rows
  // by drawing so they can be audited without assigning a generic shaft to a special pump.
  for (const key of new Set([...saved.keys(), ...factories.keys()])) {
    const [role, number] = key.split(':');
    if (['shaft', 'bearing-part'].includes(role)) match(role, number, 'Z', 0);
  }
  const configs = [...groups.values()].filter(m => m.rows.length);
  const priority = new Set(configs.filter(m => ['ZF150-4560', 'ZE150-3500', 'ZE50-2160', 'ZA50-2315'].includes(m.model))
    .flatMap(m => m.rows.flatMap(r => r.parts.map(p => p.asset))));
  json(path.join(work, 'plan.json'), [...jobs.values()].sort((a, b) => Number(priority.has(b.id)) - Number(priority.has(a.id))));
  json(path.join(work, 'matches.json'), configs);
  json(path.join(work, 'materials.json'), [...materials.entries()]);
  json(path.join(work, 'bearing-models.json'), bearing);
  console.log(JSON.stringify({ models: configs.length, bomRows: configs.reduce((n, m) => n + m.rows.length, 0),
    dimensions: configs.filter(m => m.dimensions).length, newSolids: jobs.size }));
}

function pack() {
  const catalog = load(catalogFile);
  const output = path.join(work, 'site');
  const folder = path.join(output, 'parts');
  fs.mkdirSync(folder, { recursive: true });
  const configs = load(path.join(work, 'matches.json'));
  const retryFile = path.join(work, 'retry.json');
  const attempted = new Set((fs.existsSync(retryFile) ? load(retryFile) : []).map(job => job.id));
  const failed = [];
  for (const job of load(path.join(work, 'plan.json'))) {
    try {
      const base = path.join(work, 'obj', job.id);
      const metadata = job.member ? load(base + '.member.json') : null;
      if (metadata) {
        assert.equal(metadata.sourceSha256, job.revision);
        assert.equal(metadata.member.name, job.member.name);
        assert.equal(metadata.member.file, job.member.file);
        assert.match(metadata.generatedSha256, /^[a-f0-9]{64}$/);
      }
      const glb = makeGlb(read(base + '.obj'), job.id);
      const file = job.id + '-' + hash(glb).slice(0, 12) + '.glb';
      fs.writeFileSync(path.join(folder, file), glb);
      catalog.assets[job.id] = { file, source: job.relative, sha256: metadata?.generatedSha256 ?? job.revision,
        ...(metadata?.nativeKind === 'calculated-solid' ? { nativeKind: metadata.nativeKind } : {}),
        ...(job.member ? { factorySha256: job.revision, factoryMember: job.member } : {}) };
    } catch (error) {
      failed.push({ source: job.source, member: job.member, id: job.id, reason: error.code === 'ENOENT' ? 'No verified CAD export' : error.message });
    }
  }
  const used = new Set();
  const bearing = load(path.join(work, 'bearing-models.json')).filter(m => m.nodes.every(n => catalog.assets[n.asset]));
  const bearingIds = new Set(bearing.map(m => m.id));
  catalog.models.push(...bearing.map(m => ({ ...m, nodes: m.nodes.map(({ reference, ...node }) => node) })));
  for (const m of configs) {
    m.bearing = m.bearing.filter(entry => bearingIds.has(entry.preview));
    for (const row of m.rows) {
      for (const part of row.parts) {
        if (!part.asset) continue;
        const asset = catalog.assets[part.asset];
        if (!asset) { part.state = attempted.has(part.asset) ? 'export-failed' : 'pending'; continue; }
        used.add(part.asset);
        const key = hash([m.model, m.edition, row.line, part.column, part.asset].join('|')).slice(0, 14);
        const id = 'original-component-' + key;
        const preview = {
          id, scope: 'parts-' + m.series, kind: 'part', series: m.series, model: m.model, size: m.size, apiEdition: m.edition,
          configLabel: row.designation + ' · ' + part.title + ' · ' + part.drawing + ' · Pumps0',
          designation: row.designation, drawing: part.drawing, bomCell: part.column + row.line, source: originalPrefix + part.source,
          sourceSha256: asset.sha256, sourceRemark: 'Pumps0 · ' + part.source +
            (asset.nativeKind === 'calculated-solid' ? ' · 原 iPart 已计算实体副本（独立模型）' : ''),
          nodes: [{ id: '1', name: part.title, asset: part.asset, transform: identity }], count: 1, missing: []
        };
        catalog.models.push(preview);
        part.preview = id;
      }
    }
  }
  // Publish non-BOM shaft and bearing pieces as independent component previews, not pump configurations.
  for (const [key, entry] of load(path.join(work, 'materials.json'))) {
    const [role, number] = key.split(':');
    const asset = catalog.assets[entry.asset];
    if (!asset || !['shaft', 'bearing-part'].includes(role) || used.has(entry.asset)) continue;
    used.add(entry.asset);
    catalog.models.push({ id: 'original-standalone-' + entry.asset, kind: 'inventory-part', scope: 'original-bearing-parts',
      model: number, configLabel: path.win32.basename(entry.member?.file ?? entry.source, '.ipt'),
      source: originalPrefix + entry.source, sourceSha256: asset.sha256, count: 1, missing: [],
      nodes: [{ id: '1', name: path.win32.basename(entry.member?.file ?? entry.source, '.ipt'), asset: entry.asset, transform: identity }] });
  }
  const wetEnds = path.join(work, 'native-wet-end-results.json');
  if (fs.existsSync(wetEnds)) {
    const trials = load(path.join(work, 'native-wet-end-plan.json'));
    for (const result of load(wetEnds)) {
      if (result.error || !Number.isFinite(result.overlap) || result.overlap > 0.01) continue;
      const plan = trials.find(t => result.id === t.model + '-api' + t.edition + '-' + t.row +
        (t.coverColumn && t.coverColumn !== 'AB' ? '-' + t.coverColumn.toLowerCase() : ''));
      if (!plan || plan.trialGap || !plan.pair.every(p => catalog.assets[p.id]?.sha256 === p.sha256)) continue;
      const checked = result.assembly ? result.occurrences : result.checkedOccurrences;
      if (checked?.length !== 2) continue;
      if (result.assembly) {
        const folder = path.join(work, 'native-wet-ends');
        assert.equal(hash(fs.readFileSync(path.join(folder, result.assembly.file))), result.assembly.sha256);
      }
      const nodes = plan.pair.map((part, i) => {
        const expected = part.transform.map((n, index) => [3, 7, 11].includes(index) ? n / 1000 : n);
        const saved = checked.find(o => part.sha256 === o.sha256 && o.transform.length === 16 &&
          o.transform.every((value, k) => Math.abs(expected[k] - value) < 1e-9));
        assert.ok(saved, result.id + ' checked occurrence changed');
        return { id: String(i + 1), name: (i === 0 ? 'Volute Casing ' : 'Casing Cover ') + part.name, asset: part.id, transform: saved.transform };
      });
      const id = 'original-wet-end-' + result.id.toLowerCase();
      const row = configs.find(m => m.model === plan.model && m.edition === plan.edition)?.rows.find(r => r.line === plan.row);
      const coverTitle = plan.coverTitle ?? '单封泵盖';
      const verifiedPlacement = hash(JSON.stringify({ id: result.id, checked, overlap: result.overlap }));
      const fitBasis = { overlap: result.overlap, bolts: plan.bolts, worksheet: plan.dimensions,
        nativeFileVerified: Boolean(result.assembly), verifiedPlacement };
      if (row) (row.wetEnds ??= []).push({ preview: id, title: coverTitle, code: plan.pair[1].name });
      const wetEnd = { id, kind: 'subassembly', scope: 'wet-end', model: plan.model, series: plan.series,
        size: plan.size, apiEdition: plan.edition, configLabel: 'API ' + plan.edition + ' · 泵体与' + coverTitle + ' · Pumps0',
        source: result.assembly?.file ?? 'Pumps0', assemblySha256: result.assembly?.sha256 ?? verifiedPlacement,
        fitBasis,
        casingDrawing: plan.pair[0].name, coverDrawing: plan.pair[1].name,
        sourceRemark: plan.dimensions.sheet + ' 第 ' + plan.dimensions.row + ' 行 · 已核对 e、h₂、止口和 ' +
          plan.bolts + ' 个螺栓中心及实体干涉。轴承架未装配。' +
          (result.assembly ? '' : ' 仅提供网页装配预览，未保存 Inventor 装配文件。'),
        nodes, count: 2, missing: ['bearing', 'seal', 'impeller', 'motor', 'baseplate'] };
      catalog.models.push(wetEnd);
      for (const check of result.layoutChecks ?? []) {
        if (check.error || typeof check.overlap !== 'number' || check.overlap > 0.01) continue;
        const layout = plan.variants.find(v => v.unit === check.unit && v.f === check.f);
        const unit = bearing.find(v => v.model === check.unit);
        if (!layout || !unit || !layout.parts.every(p => catalog.assets[p.asset]?.sha256 === p.sha256)) continue;
        const dimension = shaftDimension(plan.series, plan.edition, check.unit, plan.dimensions.values);
        if (!matchesShaft(dimension, check.f)) continue;
        const placement = layout.transform.map((n, index) => [3, 7, 11].includes(index) ? n / 1000 : n);
        const shell = { id: '3', name: unit.model, source: unit.source, sha256: unit.assemblySha256, transform: placement,
          children: unit.nodes.map(({ reference, ...n }) => ({ ...n, id: '3.' + n.id })) };
        const exteriorId = id.replace('-wet-end-', '-bare-shaft-') + '-' + check.unit.split('-').at(-1).toLowerCase();
        const checkBasis = { wetEnd: id, bearing: unit.id, f: check.f, shaftDimension: dimension, overlap: check.overlap,
          worksheet: plan.dimensions };
        const provenance = hash(JSON.stringify({ wetEnd: wetEnd.assemblySha256, bearing: unit.assemblySha256, placement }));
        catalog.models.push({ ...wetEnd, id: exteriorId, scope: 'bare-shaft', source: 'Pumps0',
          bearingFrame: unit.model, configLabel: unit.model + ' · ' + coverTitle + ' · 配套表 ' + plan.row,
          assemblySha256: provenance, checkBasis,
          sourceRemark: plan.dimensions.sheet + ' 第 ' + plan.dimensions.row + ' 行 · 已核对 e、h₂、' + dimension.symbol + ' = ' +
            Number(check.f.toFixed(2)) + ' mm 与泵体、泵盖、轴承单元干涉。仅裸轴外部件。',
          nodes: [...nodes, shell], count: nodes.length + unit.count, missing: [] });
        if (row) (row.bareShaft ??= []).push({ preview: exteriorId, code: unit.model, title: coverTitle });
      }
    }
  }
  for (const id of catalog.models.flatMap(m => {
    const assets = nodes => nodes.flatMap(n => n.asset ? [n.asset] : assets(n.children));
    return assets(m.nodes);
  })) used.add(id);
  catalog.assets = Object.fromEntries(Object.entries(catalog.assets).filter(([id]) => used.has(id)));
  catalog.originalMatches = configs;
  json(path.join(output, 'catalog.json'), catalog);
  json(path.join(work, 'failed-exports.json'), failed);
  console.log(JSON.stringify({ matches: configs.length, verifiedNewParts: Object.values(catalog.assets)
    .filter(a => a.source.startsWith(originalPrefix)).length, previewedMatches: configs.flatMap(m => m.rows.flatMap(r => r.parts)).filter(p => p.preview).length, failed: failed.length }));
}

if (action === 'prepare' && catalogFile) prepare();
else if (action === 'pack' && catalogFile) pack();
else throw new Error('Usage: Build-OriginalParts.cjs prepare|pack <work> <Pumps0/Z> <bom-cells.json> <dimension-cells.json> <catalog.json>');
