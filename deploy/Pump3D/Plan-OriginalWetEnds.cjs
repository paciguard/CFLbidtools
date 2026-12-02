const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { hash, read, json } = require('./Build-Pilot.cjs');
const { shaftDimension, matchesShaft } = require('./BareShaftDimensions.cjs');

const [action, work, original, catalogFile] = process.argv.slice(2);
const load = file => JSON.parse(read(file));
const loadWork = name => load(path.join(work, name + '.json'));
const coverColumns = new Set(['AB', 'AD', 'AF', 'AH', 'AJ']);
const mm = (a, b) => Math.abs(a - b) < 0.02;
const distance = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
const coverPlacement = z => [0, 0, 1, 0, 0, 1, 0, 0, -1, 0, 0, z, 0, 0, 0, 1];

function collect() {
  const catalog = load(catalogFile);
  const scratch = fs.readdirSync(os.tmpdir(), { withFileTypes: true }).filter(d => d.isDirectory() && d.name.startsWith('Cfl3D-'));
  const matches = loadWork('matches').filter(m => m.dimensions?.values.e && m.dimensions.values.h2);
  const jobs = new Map();
  const pairs = [];
  for (const match of matches) for (const bom of match.rows) {
    const casing = bom.parts.find(p => p.column === 'B');
    for (const cover of bom.parts.filter(p => coverColumns.has(p.column))) {
      const entries = [casing, cover];
      if (!entries.every(p => p?.asset)) continue;
      if (catalog.models.some(m => m.scope === 'wet-end' && m.model === match.model && m.apiEdition === match.edition &&
          m.casingDrawing === entries[0].drawing && m.coverDrawing === entries[1].drawing)) continue;
      const pair = [];
      for (const item of entries) {
        let expected = item.revision;
        let native = path.join(original, item.source);
        let needsFactory = Boolean(item.member);
        if (item.member) {
          const file = path.join(work, 'obj', item.asset + '.member.json');
          if (!fs.existsSync(file)) break;
          const output = load(file);
          if (output.sourceSha256 !== item.revision || output.member.name !== item.member.name) break;
          expected = output.generatedSha256;
          needsFactory = output.nativeKind !== 'calculated-solid';
          native = scratch.flatMap(dir => {
            const folder = path.join(os.tmpdir(), dir.name, item.asset);
            return fs.existsSync(folder) ? fs.readdirSync(folder, { recursive: true })
              .filter(p => p.includes(path.sep) && p.endsWith('.ipt')).map(p => path.join(folder, p)) : [];
          }).find(file => hash(fs.readFileSync(file)) === expected);
          if (!native && !needsFactory) {
            const archived = path.join(work, 'standalone-solids', item.member.file);
            if (fs.existsSync(archived)) native = archived;
          }
        }
        if (!native || hash(fs.readFileSync(native)) !== expected) break;
        const source = { id: item.asset, name: item.drawing, path: native, sha256: expected,
          ...(needsFactory ? { factory: { path: path.join(original, item.source), sha256: item.revision } } : {}) };
        jobs.set(source.id, source);
        pair.push(source);
      }
      if (pair.length === 2) pairs.push({ model: match.model, edition: match.edition, series: match.series,
        size: match.size, row: bom.line, coverColumn: cover.column, coverTitle: cover.title, dimensions: match.dimensions, pair });
    }
  }
  for (const unit of loadWork('bearing-models')) for (const node of unit.nodes) {
    if (/Z_(?:Bearing Bracket|Shaft)/i.test(node.name))
      jobs.set(node.asset, { id: node.asset, name: unit.model + ' ' + node.name, path: node.reference.path, sha256: node.reference.sha256 });
  }
  json(path.join(work, 'interface-plan.json'), [...jobs.values()]);
  json(path.join(work, 'pair-plan.json'), pairs);
  console.log(JSON.stringify({ plannedPairs: pairs.length, interfaces: jobs.size }));
}

function faces(body, axis, direction) {
  const indices = axis === 2 ? [0, 1] : [2, 1];
  const planes = new Map();
  for (const plane of body.planes.filter(p => mm(p.normal[axis], direction))) {
    const coordinate = Math.round(plane.point[axis] * 1000) / 1000;
    if (!planes.has(coordinate)) planes.set(coordinate, { coordinate, rings: [], holes: [] });
    const result = planes.get(coordinate);
    for (const c of plane.circles) {
      const center = indices.map(i => c.center[i]);
      if (Math.hypot(...center) < 0.02) result.rings.push(c.radius);
      else if (c.full && c.radius > 2 && !result.holes.some(h => distance(h.center, center) < 0.02 && mm(h.radius, c.radius)))
        result.holes.push({ center, radius: c.radius, orbit: Math.hypot(...center) });
    }
  }
  return [...planes.values()].filter(p => p.rings.length && p.holes.length >= 4);
}

function pairFaces(a, b, checkRegister = true) {
  for (const hole of a.holes) {
    const one = a.holes.filter(p => mm(p.orbit, hole.orbit) && mm(p.radius, hole.radius));
    if (one.length < 4 || checkRegister && !a.rings.some(x => x < hole.orbit && b.rings.some(y => mm(x, y)))) continue;
    const two = b.holes.filter(p => mm(p.orbit, hole.orbit));
    const meets = one.every(p => two.some(q => distance(p.center, q.center) < 0.02));
    if (meets && two.every(q => one.some(p => distance(p.center, q.center) < 0.02))) return one.length;
  }
  return 0;
}

function nozzleDatum(body, axis, expected) {
  if (mm(body.max[axis], expected)) return true;
  if (body.max[axis] < expected || body.max[axis] - expected > 10) return false;
  return body.planes.some(p => mm(p.normal[axis], 1) && mm(p.point[axis], expected) && p.circles.some(hole => {
    const radial = c => Math.hypot(...c.center.filter((_, i) => i !== axis));
    return radial(hole) > 0 && hole.full && p.circles.filter(c =>
      mm(radial(hole), radial(c)) && mm(hole.radius, c.radius) && c.full).length >= 4;
  }));
}

function product(a, b) {
  return a.map((_, i) => [0, 1, 2, 3].reduce((sum, k) => sum + a[Math.floor(i / 4) * 4 + k] * b[k * 4 + i % 4], 0));
}

function inverse(a) {
  const r = identity.map((n, i) => i < 12 && i % 4 < 3 ? a[i % 4 * 4 + Math.floor(i / 4)] : n);
  for (let row = 0; row < 3; row++) r[row * 4 + 3] = -[0, 1, 2].reduce((s, k) => s + r[row * 4 + k] * a[k * 4 + 3], 0);
  return r;
}

function mmPlacement(transform) {
  return transform.map((n, i) => [3, 7, 11].includes(i) ? n * 1000 : n);
}

function shaftLayout(candidate, cover, z, units, bodies, trials, issues) {
  const frame = candidate.model.split('-')[1][0];
  const values = candidate.dimensions.values;
  const variants = [];
  for (const unit of units.filter(u => u.model.startsWith('Z' + candidate.edition + '-LK' + frame + '-'))) {
    const issue = (reason, measured) => issues.push({ model: candidate.model, edition: candidate.edition,
      row: candidate.row, coverColumn: candidate.coverColumn, unit: unit.model, reason,
      shaftDimension: dimension, measured });
    const dimension = shaftDimension(candidate.series, candidate.edition, unit.model, values);
    if (!dimension) { issue('Required shaft dimension unavailable'); continue; }
    const bracket = unit.nodes.find(n => /Z_Bearing Bracket/i.test(n.name));
    const shaft = unit.nodes.find(n => /Z_Shaft/i.test(n.name));
    const housing = bodies.get(bracket?.asset), axis = bodies.get(shaft?.asset);
    if (!housing || !axis) { issue('Missing measured bracket or shaft'); continue; }
    const mounting = faces(housing, 0, -1);
    const positions = new Map();
    const measured = new Set();
    for (const face of faces(cover, 0, 1)) for (const mount of mounting) {
      if (pairFaces(face, mount, false) !== 4) continue;
      const bracketPlacement = coverPlacement(z - face.coordinate + mount.coordinate);
      const transform = product(bracketPlacement, inverse(mmPlacement(bracket.transform)));
      const shaftPlacement = product(transform, mmPlacement(shaft.transform));
      if (![shaftPlacement[0], shaftPlacement[4], shaftPlacement[3], shaftPlacement[7]].every(n => mm(n, 0)) ||
          !mm(shaftPlacement[8], -1)) continue;
      const measuredF = axis.max[0] - shaftPlacement[11];
      measured.add(Number(measuredF.toFixed(3)));
      const layout = { unit: unit.model, f: measuredF, shaftDimension: dimension, transform,
        parts: unit.nodes.map(n => ({ ...n.reference, asset: n.asset,
          transform: product(transform, mmPlacement(n.transform)) })) };
      if (matchesShaft(dimension, measuredF)) {
        positions.set(transform.map(n => n.toFixed(3)).join(','), layout);
      } else if (trials) {
        const offsetMm = dimension.expected - measuredF;
        // A small gap can represent the gasket stack. Dimensions alone do not validate it.
        if (offsetMm > 0.02 && offsetMm <= 3.02) {
          const shift = pose => pose.map((n, i) => i === 11 ? n - offsetMm : n);
          trials.push({ z: z - offsetMm, offsetMm,
            ...layout, f: measuredF + offsetMm, transform: shift(transform),
            parts: layout.parts.map(p => ({ ...p, transform: shift(p.transform) })) });
        }
      }
    }
    if (positions.size === 1) variants.push(...positions.values());
    else issue(positions.size > 1 ? 'Ambiguous bracket mounting faces'
      : measured.size ? 'Shaft end does not match required dimension' : 'No coaxial bracket mounting face', [...measured]);
  }
  return variants;
}

function plan(testGaps = false) {
  const records = new Map(loadWork('interfaces').filter(r => r.bodies?.length === 1).map(r => [r.id, r]));
  const bodies = new Map([...records].map(([id, r]) => [id, r.bodies[0]]));
  const result = [], rejected = [], shaftIssues = [], units = loadWork('bearing-models');
  for (const candidate of loadWork('pair-plan')) {
    const [a, b] = candidate.pair.map(p => records.get(p.id)?.sha256 === p.sha256 ? bodies.get(p.id) : undefined);
    const values = candidate.dimensions.values;
    const reject = reason => rejected.push({ model: candidate.model, edition: candidate.edition, row: candidate.row,
      coverColumn: candidate.coverColumn, coverDrawing: candidate.pair[1].name, reason });
    if (!a || !b) { reject('No readable single solid'); continue; }
    if (!nozzleDatum(a, 2, values.e) || !nozzleDatum(a, 1, values.h2)) {
      reject('CAD e or h2 differs from the workbook'); continue;
    }
    const alignments = new Map();
    for (const casing of faces(a, 2, -1)) for (const cover of faces(b, 0, -1)) {
      const bolts = pairFaces(casing, cover);
      if (!bolts) continue;
      const z = casing.coordinate + cover.coordinate;
      if (z - b.max[0] >= casing.coordinate) continue;
      alignments.set(z.toFixed(2), { z, bolts });
    }
    if (alignments.size !== 1) { reject(alignments.size ? 'More than one matching register' : 'No identical coaxial register and bolt layout'); continue; }
    const { z, bolts } = [...alignments.values()][0];
    const gaps = testGaps ? [] : null;
    const variants = shaftLayout(candidate, b, z, units, bodies, gaps, shaftIssues);
    const pair = [{ ...candidate.pair[0], transform: identity }, { ...candidate.pair[1], transform: coverPlacement(z) }];
    if (!testGaps) result.push({ ...candidate, bolts, variants, pair });
    else if (gaps.length) {
      const offsets = new Map(gaps.map(gap => [gap.offsetMm.toFixed(3), gap.offsetMm]));
      // The native run has one casing/cover placement per BOM row. Skip competing offsets.
      if (offsets.size !== 1) continue;
      result.push({ ...candidate, bolts, trialGap: [...offsets.values()][0], variants: gaps,
        pair: [pair[0], { ...pair[1], transform: coverPlacement(gaps[0].z) }] });
    }
  }
  json(path.join(work, 'native-wet-end-plan.json'), result);
  json(path.join(work, 'rejected-mates.json'), rejected);
  json(path.join(work, 'shaft-mate-issues.json'), shaftIssues);
  console.log(JSON.stringify({ plannedNativeChecks: result.length, rejected: rejected.length,
    shaftLayouts: result.flatMap(r => r.variants).length }));
}
if (action === 'collect' && catalogFile) collect();
else if (action === 'plan') plan();
else if (action === 'trial-gaps') plan(true);
else throw new Error('Usage: Plan-OriginalWetEnds.cjs collect|plan|trial-gaps <work> <Pumps0/Z> <catalog>');
