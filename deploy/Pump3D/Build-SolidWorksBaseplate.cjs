const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { read, json, hash, makeGlb } = require('./Build-Pilot.cjs');

const [work, input] = process.argv.slice(2);
if (!input) throw new Error('Usage: Build-SolidWorksBaseplate.cjs <export-folder> <catalog.json>');
const report = JSON.parse(read(path.join(work, 'solidworks-assembly.json')));
const catalog = JSON.parse(read(input));
const profiles = {
  '2024-12-23-1': {
    id: 'baseplate-sw-mza-50-250-200', size: '50-250', model: 'MZA 半集液 · 50-250 / 200',
    unresolved: ['Mirror立板1-11'], count: 92, length: 1950, width: 700,
    remark: 'SolidWorks 存档：泵座 50-250，电机座板 200。保存的 CAD 与当前 Excel 参数不完全一致。仅作底座参考，不适用于 P5400。',
    label: 'MZA 50-250 / 200（样件）',
    reason: '100-200 / 200L 的 MZA 表值为 LK1、轴中心高 420 mm；P5400 为 LK2、400 mm，安装未核对。',
    previewStatus: 'SolidWorks 样件：50-250 / 200 机座。未装入 P5400。'
  },
  '2022-11-11-1': {
    id: 'baseplate-sw-mza-100-2200-200l', size: '100-2200', model: 'MZA100-2200 / 200L',
    unresolved: [], count: 84, length: 1840, width: 675, nominalMatch: true,
    remark: 'SolidWorks 原始装配：MZA100-2200 / 200L，图号 3-071 2037G。CAD 名义尺寸 1840 × 675 mm。底座独立预览，未装入 P5400。',
    label: 'MZA100-2200 / 200L',
    reason: '仅替换底座；泵、电机和管路位置不变。MZA（LK1、420 mm）与 P5400（LK2、400 mm）的支撑及管路安装点未核对。',
    swap: {
      unitSha256: '9e8d7361db483fdaf04cf67a892f8974209056a59565865622334a31faa55c8f',
      baseplateSha256: '3520a624bc3f5c5b4dc0cbea1b1a003b62b27dfb5e5766ef3257e4b34e40789e',
      node: '7',
      // Rotate the MZA length onto the P5400 shaft axis and align the two pump pad centers and top faces.
      transform: [0,0,1,0, 0,1,0,0.12, -1,0,0,-0.19, 0,0,0,1],
      remark: 'MZA 半集液底座：图号 3-071 2037G，1840 × 675 mm。保留 P5400 泵、电机与 Plan 23 + M 原管路。仅作装配预览，不作为安装或制造依据。'
    }
  }
};
const revision = path.win32.basename(path.win32.dirname(report.source));
const profile = profiles[revision];
assert(profile, 'Unreviewed SolidWorks baseplate source');
const { id } = profile;
const assembly = 'Solidworks/' + revision + '/MZA半集液底座组件.SLDASM';
const workbook = 'Solidworks/' + revision + '/MZA主界面.xlsx';
const source = name => path.join('C:/Data/Baseplate', name);
const canonical = value => path.win32.normalize(value).toLowerCase();
assert.equal(canonical(source(assembly)), canonical(report.source));
assert.equal(canonical(source(workbook)), canonical(report.workbook));
assert.equal(hash(fs.readFileSync(source(assembly))), report.assemblySha256);
assert.equal(hash(fs.readFileSync(source(workbook))), report.workbookSha256);
assert.equal(report.openWarning, 0);
assert.equal(report.configuration, 'Default');
assert.deepEqual(report.unresolved, profile.unresolved);
assert.equal(report.placements.length, profile.count);
assert.equal(report.dimensionsMm['L@Plane2'], profile.length);
assert.equal(report.dimensionsMm['B@Distance6'], profile.width);
assert.equal(report.placements.filter(entry => /泵体座板/.test(entry.Name) && entry.Configuration === profile.size).length, 2);
assert.equal(report.placements.filter(entry => /电机座板/.test(entry.Name) && entry.Configuration.endsWith('-200')).length, 2);
if (profile.nominalMatch) assert(report.placements.some(entry =>
  /轴承架支脚/.test(entry.Name) && entry.Configuration === 'LK1'));

// SolidWorks -Y points toward the pump pads. Turn the complete assembly upright in the viewer.
const viewFrame = [1,0,0,0, 0,-1,0,0, 0,0,-1,0, 0,0,0,1];
const previous = catalog.models.find(model => model.id === id);
if (previous) {
  const old = new Set(previous.nodes.map(node => node.asset));
  for (const asset of old) delete catalog.assets[asset];
  catalog.models = catalog.models.filter(model => model !== previous);
}
const folder = path.join(work, 'parts');
fs.mkdirSync(folder, { recursive: true });
const ids = new Set();
const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
const nodes = report.placements.map(entry => {
  assert.match(entry.Id, /^sw-\d{3}$/);
  assert(entry.Triangles > 0 && !ids.has(entry.Id));
  ids.add(entry.Id);
  const asset = 'part-' + hash(id + '/' + entry.Id).slice(0,12);
  assert(!catalog.assets[asset]);
  const mesh = makeGlb(read(path.join(work, entry.Id + '.obj')), asset);
  const bounds = JSON.parse(mesh.toString('utf8', 20, 20 + mesh.readUInt32LE(12))).accessors[0];
  for (let axis = 0; axis < 3; axis++) {
    min[axis] = Math.min(min[axis], bounds.min[axis]);
    max[axis] = Math.max(max[axis], bounds.max[axis]);
  }
  const file = asset + '-' + hash(mesh).slice(0,12) + '.glb';
  fs.writeFileSync(path.join(folder,file), mesh);
  catalog.assets[asset] = {
    file, source: assembly, sha256: report.assemblySha256,
    component: path.win32.basename(entry.Source), configuration: entry.Configuration
  };
  return { id: entry.Id, name: entry.Name, asset, transform: viewFrame };
});
assert([...min, ...max].every((value, i) => Math.abs(value - report.boundsM[i]) < 0.01),
  'Exported occurrence positions do not match the saved assembly envelope');

catalog.models.push({
  id, kind: 'subassembly', scope: 'baseplate', model: profile.model,
  series: 'MZA', configLabel: 'SolidWorks · Default（存档）',
  source: assembly, assemblySha256: report.assemblySha256,
  workbook: { source: workbook, sha256: report.workbookSha256 },
  sourceRemark: profile.remark,
  unresolvedOccurrences: report.unresolved, nodes, count: nodes.length, missing: [],
  baseplateComparison: {
    target: 'ore-unit-za100-2200-23-m',
    label: profile.label,
    reason: profile.reason,
    previewStatus: profile.previewStatus,
    swap: profile.swap,
    nominalMatch: profile.nominalMatch,
    drawingNumber: profile.nominalMatch ? '3-071 2037G' : undefined,
    worksheet: { name: 'MZA外形尺寸表', row: 393, bearingSize: 'LK1', shaftHeightMm: 420, lengthMm: 1840 },
    targetMount: { bearingSize: 'LK2', shaftHeightMm: 400, lengthMm: 2100 },
    savedDimensionsMm: report.dimensionsMm
  }
});
json(path.join(work, 'catalog-mza.json'), catalog);
console.log('Packed ' + nodes.length + ' original SolidWorks placements.');
