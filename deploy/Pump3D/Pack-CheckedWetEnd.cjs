const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { read, json, hash } = require('./Build-Pilot.cjs');

const [catalogPath, auditFolder, destination] = process.argv.slice(2);
if (!destination) throw new Error('Usage: Pack-CheckedWetEnd.cjs <catalog.json> <mate-check-folder> <output.json>');
const load = file => JSON.parse(read(file));
const catalog = load(catalogPath);
const caseId = 'ZE150-3500';
const trial = load(path.join(auditFolder, 'trial-joints.json')).find(item => item.model === caseId);
const report = load(path.join(auditFolder, 'interference.json')).find(item => item.model === caseId);
const pair = report.pairs.find(item => item.a === 'casing' && item.b === 'cover');
assert.ok(!pair.error && pair.overlapMm3 <= 0.01, 'Native casing or cover overlaps');
for (const name of ['e', 'h2']) assert(Math.abs(trial.measured[name] - trial.expected[name]) < 0.01);

const native = path.join(auditFolder, 'ZE8-150-3500-wet-end');
const assembly = 'ZE8-150-3500-Casing-Cover.iam';
const { file, sha256, occurrences } = load(path.join(native, 'native-assembly.json'));
assert.equal(file, assembly);
assert.equal(hash(fs.readFileSync(path.join(native, assembly))), sha256);
assert.equal(occurrences.length, 2);
const drawings = [trial.casing, trial.cover];
const nodes = trial.variants.slice(0, 2).map((part, index) => {
  const drawing = drawings[index];
  const asset = catalog.assets[part.id];
  assert.equal(asset.sha256, part.sha256);
  const occurrence = occurrences.find(item => item.file.startsWith(drawing + '_'));
  assert.equal(occurrence.sha256, asset.sha256);
  const expected = part.transform.map((value, i) => [3, 7, 11].includes(i) ? value / 1000 : value);
  assert.equal(occurrence.matrix.length, 16);
  assert(expected.every((value, i) => Math.abs(value - occurrence.matrix[i]) < 1e-8), 'Saved Inventor occurrence changed');
  return { id: String(index + 1), name: (index === 0 ? 'Volute Casing ' : 'Casing Cover ') + drawing,
    transform: occurrence.matrix, asset: part.id };
});
const id = 'wet-end-ze150-3500-api8';
assert(!catalog.models.some(item => item.id === id), 'Duplicate wet end');
catalog.models.push({ id, kind: 'subassembly', scope: 'wet-end', series: 'ZE', model: caseId, size: '150-500', apiEdition: 8,
  configLabel: 'API 8 · 泵体与单封泵盖', source: assembly, assemblySha256: sha256, casingDrawing: drawings[0], coverDrawing: drawings[1],
  sourceRemark: '原始 CAD：泵体 0104099445、泵盖 0104090349。定位止口和 24 个螺栓中心已核对；Inventor 实体交集为零。轴承架未装配。',
  nodes, count: nodes.length, missing: ['bearing', 'seal', 'impeller', 'motor', 'baseplate'] });
json(destination, catalog);
console.log('Added one casing-and-cover subassembly; complete-pump records unchanged.');
