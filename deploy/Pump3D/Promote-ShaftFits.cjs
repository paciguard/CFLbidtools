const assert = require('node:assert/strict');
const path = require('node:path');
const { hash, json, read } = require('./Build-Pilot.cjs');
const { shaftDimension, matchesShaft } = require('./BareShaftDimensions.cjs');

const [work, catalogPath, output] = process.argv.slice(2);
if (!output) throw new Error('Usage: Promote-ShaftFits.cjs <trial-dir> <input-catalog> <output-catalog>');
const load = file => JSON.parse(read(file));
const trial = file => load(path.join(work, file + '.json'));
const mm = (a, b) => Math.abs(a - b) < 0.02;
const volumeLimit = 0.01;
const modelId = t => t.model + '-api' + t.edition + '-' + t.row +
  (t.coverColumn === 'AB' ? '' : '-' + t.coverColumn.toLowerCase());
const toMeters = pose => pose.map((n, i) => [3, 7, 11].includes(i) ? n / 1000 : n);
const catalog = load(catalogPath);
const records = new Map(catalog.models.map(model => [model.id, model]));
const placements = new Map(trial('native-wet-end-plan').map(t => [modelId(t), t]));
const surfaces = new Map(trial('register-interfaces').map(t => [t.id, t]));
const rejected = [];
const added = { bareShaft: 0, wetEnd: 0 };

function put(model) {
  const existing = records.get(model.id);
  if (existing) { assert.deepEqual(existing, model); return; }
  records.set(model.id, model);
  catalog.models.push(model);
}

function registerSurfaces(body, axis, origin, sign) {
  // Project the actual cylindrical end edges, not the unbounded Inventor surface axes.
  return body.cylinders.filter(c => mm(Math.abs(c.axis[axis]), 1) &&
    c.center.every((n, i) => i === axis || mm(n, 0)) && c.ends?.length >= 2).map(c => {
    const ends = c.ends.map(point => origin + sign * point[axis]);
    return { radius: c.radius, start: Math.min(...ends), end: Math.max(...ends), reversed: c.reversed };
  });
}

function checkRegister(plan) {
  const [casing, cover] = plan.pair.map(part => {
    const record = surfaces.get(part.id);
    assert.equal(record?.sha256, part.sha256, part.name + ' register revision');
    assert.equal(record.bodies.length, 1);
    return record.bodies[0];
  });
  const casingSurfaces = registerSurfaces(casing, 2, 0, 1);
  const coverSurfaces = registerSurfaces(cover, 0, plan.pair[1].transform[11], -1);
  const pilots = casingSurfaces.flatMap(a => coverSurfaces.flatMap(b => {
    if (a.reversed === b.reversed || !mm(a.radius, b.radius)) return [];
    const engagementMm = Math.min(a.end, b.end) - Math.max(a.start, b.start);
    if (engagementMm <= 0.02) return [];
    const previous = Math.min(a.end, b.end + plan.trialGap) - Math.max(a.start, b.start + plan.trialGap);
    return previous > 0.02 ? [{ diameterMm: 2 * a.radius, engagementMm }] : [];
  }));
  return pilots.sort((a, b) => b.diameterMm - a.diameterMm || b.engagementMm - a.engagementMm)[0];
}

for (const model of catalog.models.filter(m => m.scope === 'bare-shaft' && !m.checkBasis.shaftDimension)) {
  const dimension = shaftDimension(model.series, model.apiEdition, model.bearingFrame, model.checkBasis.worksheet.values);
  assert.ok(matchesShaft(dimension, model.checkBasis.f), model.id + ' fails edition-specific shaft rule');
  model.checkBasis.shaftDimension = dimension;
  model.sourceRemark = model.sourceRemark.replace('f =', dimension.symbol + ' =');
}

for (const result of trial('native-wet-end-results')) {
  const pass = result.layoutChecks?.filter(check => Number.isFinite(check.overlap) && check.overlap <= volumeLimit && !check.error);
  if (result.error || !Number.isFinite(result.overlap) || result.overlap > volumeLimit || !pass?.length) continue;
  const plan = placements.get(result.id);
  assert.ok(plan?.trialGap > 0 && plan?.trialGap <= 3.02);
  const check = checkRegister(plan);
  if (!check) { rejected.push({ id: result.id, reason: 'No engaged matching register' }); continue; }
  const group = catalog.originalMatches.find(m => m.model === plan.model && m.edition === plan.edition);
  const bom = group?.rows.find(r => r.line === plan.row);
  assert.ok(bom, result.id);
  assert.equal(group.dimensions.row, plan.dimensions.row);
  for (const [i, part] of plan.pair.entries()) {
    assert.equal(bom.parts.find(p => p.column === (i === 0 ? 'B' : plan.coverColumn)).drawing, part.name);
    assert.equal(catalog.assets[part.id].sha256, part.sha256);
    assert.ok(result.checkedOccurrences.some(o => o.sha256 === part.sha256 &&
      o.transform.every((value, k) => Math.abs(value - toMeters(part.transform)[k]) < 1e-9)));
  }
  const id = 'datum-wet-end-' + result.id.toLowerCase();
  const nodes = plan.pair.map((part, i) => ({ id: String(i + 1),
    name: (i ? 'Casing Cover ' : 'Volute Casing ') + part.name, asset: part.id, transform: toMeters(part.transform) }));
  const verifiedPlacement = hash(JSON.stringify({ id, check, overlap: result.overlap, source: result.checkedOccurrences }));
  const registerFit = { ...check, axialOffsetMm: plan.trialGap, basis: 'workbook-shaft-datum' };
  const wetEnd = { id, kind: 'subassembly', scope: 'wet-end', model: plan.model, series: plan.series, size: plan.size,
    apiEdition: plan.edition, configLabel: 'API ' + plan.edition + ' · 泵体与' + plan.coverTitle + ' · 轴端尺寸定位',
    source: 'Pumps0', assemblySha256: verifiedPlacement, casingDrawing: plan.pair[0].name,
    coverDrawing: plan.pair[1].name, fitBasis: { overlap: result.overlap, bolts: plan.bolts, worksheet: plan.dimensions,
      nativeFileVerified: false, verifiedPlacement, registerFit },
    sourceRemark: '已检查原始实体止口与配合，轴向偏移由轴端尺寸确定；不作为垫片厚度或制造依据。',
    nodes, count: 2, missing: ['bearing', 'seal', 'impeller', 'motor', 'baseplate'] };
  put(wetEnd);
  if (!(bom.wetEnds ??= []).some(e => e.preview === id)) bom.wetEnds.push({ preview: id, title: plan.coverTitle, code: wetEnd.coverDrawing });
  added.wetEnd++;
  for (const bearing of pass) {
    const layout = plan.variants.find(v => v.unit === bearing.unit && v.f === bearing.f);
    const unit = records.get('original-bearing-' + bearing.unit.toLowerCase());
    assert.ok(layout && unit);
    assert.ok(layout.parts.every(p => catalog.assets[p.asset]?.sha256 === p.sha256));
    const dimension = shaftDimension(plan.series, plan.edition, bearing.unit, plan.dimensions.values);
    assert.deepEqual(layout.shaftDimension, dimension);
    assert.ok(matchesShaft(dimension, layout.f));
    const shell = { id: '3', name: unit.model, source: unit.source, sha256: unit.assemblySha256,
      transform: toMeters(layout.transform), children: unit.nodes.map(n => ({ ...n, id: '3.' + n.id })) };
    const shaftId = id.replace('-wet-end-', '-bare-shaft-') + '-' + bearing.unit.split('-').at(-1).toLowerCase();
    put({ ...wetEnd, id: shaftId, scope: 'bare-shaft', bearingFrame: bearing.unit,
      assemblySha256: hash(JSON.stringify({ wet: verifiedPlacement, unit: unit.assemblySha256, placement: shell.transform })),
      configLabel: bearing.unit + ' · ' + plan.coverTitle + ' · 配套表 ' + plan.row,
      checkBasis: { wetEnd: id, bearing: unit.id, f: layout.f, shaftDimension: dimension,
        overlap: bearing.overlap, worksheet: plan.dimensions },
      sourceRemark: '原始零件装配 · ' + dimension.symbol + ' = ' + dimension.expected + ' mm · 止口有效、实体干涉已检查。仅裸轴外部，垫片按项目确认。',
      nodes: [...nodes, shell], count: wetEnd.count + unit.count, missing: [] });
    if (!(bom.bareShaft ??= []).some(e => e.preview === shaftId))
      bom.bareShaft.push({ preview: shaftId, code: unit.model, title: plan.coverTitle });
    added.bareShaft++;
  }
}
assert.ok(added.bareShaft > 0, 'No verified configurations from the trial.');
json(output, catalog);
console.log(JSON.stringify({ ...added, noEngagedRegister: rejected, total: catalog.models.filter(m => m.scope === 'bare-shaft').length }));
