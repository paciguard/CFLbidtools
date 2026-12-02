const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { hash, json, read, makeGlb } = require('./Build-Pilot.cjs');

const [action, auditFile, work, catalogPath] = process.argv.slice(2);
if (!catalogPath || !['prepare','pack'].includes(action))
  throw new Error('Usage: Build-OreUnit.cjs prepare|pack <saved-tree.json> <work-dir> <catalog.json>');
const load = f => JSON.parse(read(f));
const catalog = load(catalogPath);
const job = load(auditFile).find(x => x.model === 'ZA100-2200 / 23+M');
assert(job);
const pilot = {
  id: 'ore-unit-za100-2200-23-m', model: 'ZA100-2200', series: 'ZA', size: '100-200',
  apiEdition: 7, bearingFrame: 'Z7-LK2-QWL', casingDrawing: '0104069705', coverDrawing: '1104081220',
  seal: 'Seal_Z_Burgmann-02', warmUpDrain: '2204900259', standardPlan: '23', projectCooling: 'M',
  configLabel: 'Plan 23 + M · 2009-7105 P5400'
};
const leafCount = list => list.reduce((n, x) => n + (x.asset ? 1 : leafCount(x.children)), 0);
const groutSizes = require('./BaseplateGroutSizes.json');
const deckRevision = '474edb8d74bc85ae2bee5d3bc220f00faac2086608360cab96b15a44493e4a84';
const finishedDeck = {
  baseplateSha256: '3520a624bc3f5c5b4dc0cbea1b1a003b62b27dfb5e5766ef3257e4b34e40789e',
  meshSha256: '8291f7f8534a6ce0ce8402b42a021e5667d1df3c87aa944509b08080386ed912',
  grout: { count: 12, deckCutDiameterMm: 77 },
  vent: { count: 24, deckCutDiameterMm: 15 }
};
// Reviewed body-less documents in the P5400 archive. The actual four swept tubes are separate solids.
const withoutSolid = new Map([
  ['cd38236b1c43dca0483511c5e565336e865634b75407c4ce970e3860e90b27a8', 'construction-surface'],
  ['ca7d76ea73a63b1bc68fa5e1bdda239fea85c3cac88b42b2617fb4fb04090887', 'reference'],
  ['3ec89860213965254375ec5dc43946c08ea069fe2d5a0a5b11dd87e25761defd', 'route'],
  ['899c9adff6f1c56fff290907099fecd988f3dd474077c32fc16e8fe205eef5c4', 'route'],
  ['9d91a17e744aa2db6e5b80f5c1345be0cc21c54f2363a04beefcd2217c7cf081', 'route'],
  ['fa7ac95d2f560cc886226d7dc006feb0574f98b9007f0b9cea68a6f2e2b6b003', 'route']
]);

if (action === 'prepare') {
  const lookup = new Map(job.trees.map(tree => [tree.file.toLowerCase(), tree]));
  const base = job.trees[0];
  const digest = file => hash(fs.readFileSync(file));
  const refs = new Map();
  const queue = new Map();
  const omitted = [];
  const existing = new Map(Object.entries(catalog.assets).filter(([id]) => !id.startsWith('ore-part-'))
    .map(([id, asset]) => [asset.sha256, id]));
  assert.equal(digest(base.file), job.sha256);
  assert.equal(job.sha256, '9e8d7361db483fdaf04cf67a892f8974209056a59565865622334a31faa55c8f');
  const names = base.occurrences.map(v => v.name).join('\n');
  for (const expected of [pilot.bearingFrame, pilot.casingDrawing, pilot.coverDrawing, pilot.seal, 'Baseplate', '23+M'])
    assert(names.includes(expected), 'Pilot lacks ' + expected);
  const baseplate = base.occurrences.find(occ => /Baseplate/i.test(occ.name));
  assert.equal(digest(baseplate.resolved), finishedDeck.baseplateSha256);
  const roots = ['C:\\Data\\SPCN-3D Library\\', 'C:\\Data\\ORE\\'];
  function source(file) {
    const root = roots.find(r => file.toLowerCase().startsWith(r.toLowerCase()));
    assert(root, 'Unknown part source');
    return path.basename(root.slice(0,-1)) + '\\' + file.slice(root.length);
  }
  function digestOf(file) {
    if (!refs.has(file)) refs.set(file, digest(file));
    return refs.get(file);
  }
  function tree(record, prefix = '', lineage = []) {
    assert(record && !record.error && !lineage.includes(record.file));
    return record.occurrences.map((occ, i) => {
      assert(typeof occ.resolved === 'string' && occ.transformMm.length === 16 && occ.transformMm.every(Number.isFinite),
        'Unresolved or ambiguous occurrence: ' + occ.name);
      const file=occ.resolved;
      const id=prefix+(i+1);
      const transform=occ.transformMm.map((n,k)=>[3,7,11].includes(k)?n/1000:n);
      const name=occ.name ?? path.basename(file);
      const revision=digestOf(file);
      const relative=source(file);
      if (/\.iam$/i.test(file)) return { id,name,transform,source:relative,sha256:revision,
        children:tree(lookup.get(file.toLowerCase()),id+'.',[...lineage,record.file]) };
      assert.match(file,/\.ipt$/i);
      const reason = withoutSolid.get(revision);
      if (reason) {
        if (reason === 'construction-surface') {
          // Plate 4 is a hidden derived work surface. Both physical Plate 3 occurrences are retained.
          const solid = record.occurrences.find(candidate => candidate.name === name.replace('4:', '3:'));
          assert(solid && solid.name !== name && /电机支撑板3\.ipt$/i.test(solid.resolved));
          assert(solid.transformMm.every((value, i) => Math.abs(value - occ.transformMm[i]) < 1e-8));
        }
        omitted.push({ name, reason, sha256:revision });
        return null;
      }
      const finish = revision === deckRevision ? finishedDeck : undefined;
      const asset=(finish ? undefined : existing.get(revision)) ?? 'ore-part-' + revision.slice(0,16);
      if (finish || !existing.has(revision)) queue.set(asset,{id:asset,path:file,relative,revision,finishedDeck:finish});
      return { id,name,transform,asset };
    }).filter(Boolean);
  }
  // The archive uses +Z as vertical. Rotate the entire unit into the viewer's +Y frame.
  const nodes=tree(base).map(node => ({
    ...node, transform: [...node.transform.slice(0, 4), ...node.transform.slice(8, 12),
      ...node.transform.slice(4, 8).map(value => -value), ...node.transform.slice(12)]
  }));
  assert.equal(omitted.filter(item => item.reason === 'construction-surface').length, 2);
  assert.equal(omitted.length, 7);
  assert.equal(leafCount(nodes), 124);
  const standard = groutSizes.options.find(option => option.id === groutSizes.defaultId);
  assert.equal(standard.outerDiameter, 108);
  assert.equal(standard.wall, 4);
  const model={...pilot, kind:'subassembly',scope:'unit', source:source(base.file),assemblySha256:job.sha256,
    sourceRemark:'P5400 存档：底座集液板含 12 × Ø77 灌浆开孔及 24 × Ø15 排气孔。开孔径不是套管外径。新底座常用 Ø108 × 4，Ø76 × 4 仅用于空间受限。仅供参考，不作为制造依据。',
    nodes,count:leafCount(nodes),missing:['impeller'],archivedOmissions:omitted};
  json(path.join(work,'unit-model.json'),model);
  json(path.join(work,'mesh-plan.json'),[...queue.values()]);
  console.log(JSON.stringify({occurrences:model.count,newParts:queue.size}));
} else {
  const model=load(path.join(work,'unit-model.json'));
  const plan=load(path.join(work,'mesh-plan.json'));
  const target=path.join(work,'unit-assets');
  fs.mkdirSync(target,{recursive:true});
  const unavailable=[];
  for(const part of plan){
    const obj=part.finishedDeck ? path.join(work,'p5400-deck-with-openings.obj') : path.join(work,'obj',part.id+'.obj');
    if(!fs.existsSync(obj)) { unavailable.push(part.relative); continue; }
    try {
      assert.equal(hash(fs.readFileSync(part.path)),part.revision);
      if (part.finishedDeck) assert.equal(hash(fs.readFileSync(obj)), part.finishedDeck.meshSha256,
        'The P5400 deck must come from the reviewed assembly-context export.');
      const bytes=makeGlb(read(obj),part.id);
      const file=part.id+'-'+hash(bytes).slice(0,12)+'.glb';
      fs.writeFileSync(path.join(target,file),bytes);
      catalog.assets[part.id]={file,source:part.relative,sha256:part.revision,finishedDeck:part.finishedDeck};
    } catch(error) { unavailable.push(part.relative+': '+error.message); }
  }
  json(path.join(work,'unit-unavailable.json'),unavailable);
  assert.equal(unavailable.length,0,'Unresolved solid; do not publish incomplete routing');
  const previous = catalog.models.findIndex(m => m.id === model.id);
  if (previous < 0) catalog.models.push(model);
  else {
    assert.equal(catalog.models[previous].scope, 'unit');
    assert.equal(catalog.models[previous].assemblySha256, model.assemblySha256);
    catalog.models[previous] = model;
  }
  json(path.join(work,'catalog-unit.json'),catalog);
  console.log(JSON.stringify({pilot:model.id,occurrences:model.count,assets:plan.length}));
}
