const fs = require('node:fs');
const path = require('node:path');
const { hash, json, makeGlb, read } = require('./Build-Pilot.cjs');

const [action, work, library, audit, exclusions, catalogFile] = process.argv.slice(2);
const load = file => JSON.parse(read(file));
const identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
const roleTitle = { casing: '泵体', 'single-cover': '单封泵盖', 'double-cover': '双封泵盖', 'plan01-cover': 'Plan 01 泵盖' };
const supportedEditions = { ZA: [7], ZE: [8, 10], ZF: [10] };

function prepare() {
  const byDrawing = new Map();
  for (const factory of load(path.join(audit, 'parameter-map.json'))) {
    const casing = /^Volute Casing\\Z([AEF])_Volute Casing\.ipt$/i.exec(factory.Factory);
    const cover = factory.Factory.startsWith('Casing Cover\\');
    if (!casing && !cover) continue;
    const relative = 'Pumps\\Z\\' + factory.Factory;
    const factoryPath = path.join(library, relative);
    const revision = hash(fs.readFileSync(factoryPath));
    for (const member of factory.Members) {
      if (!member.Name || !member.File || path.win32.basename(member.File) !== member.File) continue;
      for (const drawing of member.DrawingNumbers) {
        const key = (casing ? 'casing:' : 'cover:') + drawing;
        if (!byDrawing.has(key)) byDrawing.set(key, []);
        byDrawing.get(key).push({ relative, path: factoryPath, revision, family: casing && 'Z' + casing[1],
          member: { name: member.Name, file: member.File, tableRow: member.TableRow } });
      }
    }
  }
  const existing = new Set(load(catalogFile).models.filter(m => m.kind === 'part').map(m => m.bomCell));
  const jobs = new Map(), skipped = [];
  for (const record of load(exclusions).excluded) {
    if (record.reason !== 'no exact saved solid') continue;
    const { designation, role, drawing, row, column } = record;
    const bomCell = column + row;
    if (existing.has(bomCell)) continue;
    const match = /^(Z[AEF])\s*(?:(10|[78])\s+)?(\d+\s*[-–]\s*\d+)(.*)$/i.exec(designation);
    if (!match) continue;
    const series = match[1].toUpperCase(), size = match[3].replace(/\s/g, '').replace('–', '-');
    const apiEdition = Number(/第\s*(\d+)\s*版/.exec(match[4])?.[1] ?? match[2]) || (series === 'ZA' ? 7 : undefined);
    if (!supportedEditions[series].includes(apiEdition)) {
      skipped.push({ designation, role, drawing, bomCell, reason: 'outside the selected API editions' });
      continue;
    }
    const candidates = (byDrawing.get((role === 'casing' ? 'casing:' : 'cover:') + drawing) ?? [])
      .filter(candidate => !candidate.family || candidate.family === series);
    if (candidates.length !== 1) {
      skipped.push({ designation, role, drawing, bomCell, reason: candidates.length ? 'multiple factory rows or revisions' : 'no matching factory row' });
      continue;
    }
    const job = candidates[0];
    const id = 'part-' + hash([job.revision, job.member.name, job.member.file].join('|')).slice(0, 12);
    if (!jobs.has(id)) jobs.set(id, { ...job, id, models: [] });
    const modelId = 'component-' + hash([designation, role, drawing].join('|')).slice(0, 14);
    if (jobs.get(id).models.some(model => model.id === modelId)) continue;
    jobs.get(id).models.push({ id: modelId, scope: 'parts-' + series, kind: 'part', series, model: series + size, size,
      apiEdition, configLabel: designation + (match[2] || /第\s*\d+\s*版/.test(match[4]) ? '' : ' · API ' + apiEdition) +
        ' · ' + roleTitle[role] + ' · ' + drawing,
      designation, drawing, bomCell, source: job.relative, factoryMember: job.member,
      sourceRemark: '由原始 Inventor iPart 生成 · ' + job.member.name + ' · Excel 第 ' + job.member.tableRow + ' 行',
      nodes: [{ id: '1', name: job.member.file, asset: id, transform: identity }], count: 1, missing: [] });
  }
  const plan = [...jobs.values()];
  fs.mkdirSync(work, { recursive: true });
  json(path.join(work, 'plan.json'), plan);
  json(path.join(work, 'unmatched.json'), skipped);
  console.log(JSON.stringify({ uniqueMembers: plan.length, partConfigurations: plan.flatMap(p => p.models).length,
    ambiguous: skipped.filter(p => p.reason.startsWith('multiple')).length, unmatched: skipped.filter(p => p.reason.startsWith('no')).length }));
}

function pack() {
  const catalog = load(catalogFile);
  const objectDir = path.join(work, 'obj'), output = path.join(work, 'site');
  const files = path.join(output, 'parts');
  fs.mkdirSync(files, { recursive: true });
  const added = [], failed = [];
  for (const entry of load(path.join(work, 'plan.json'))) {
    try {
      if (catalog.assets[entry.id] || entry.models.some(model => catalog.models.some(saved => saved.id === model.id)))
        throw new Error('Duplicate catalog part');
      const verified = load(path.join(objectDir, entry.id + '.member.json'));
      if (verified.sourceSha256 !== entry.revision || verified.member.name !== entry.member.name ||
          verified.member.file !== entry.member.file || !/^[a-f0-9]{64}$/.test(verified.generatedSha256))
        throw new Error('Export did not verify the pinned factory and member');
      const glb = makeGlb(read(path.join(objectDir, entry.id + '.obj')), entry.id);
      const file = entry.id + '-' + hash(glb).slice(0, 12) + '.glb';
      fs.writeFileSync(path.join(files, file), glb);
      catalog.assets[entry.id] = { file, source: entry.relative, sha256: verified.generatedSha256,
        factorySha256: entry.revision, factoryMember: entry.member };
      const models = entry.models.map(model => ({ ...model, sourceSha256: verified.generatedSha256 }));
      catalog.models.push(...models);
      added.push(...models.map(({ id, series, model, drawing, source, factoryMember }) => ({ id, series, model, drawing, source, factoryMember })));
    } catch (error) { failed.push({ id: entry.id, member: entry.member, reason: error.code === 'ENOENT' ? 'no verified Inventor export' : error.message }); }
  }
  const source = path.join(path.dirname(catalogFile), 'parts');
  for (const asset of Object.values(catalog.assets)) {
    if (!fs.existsSync(path.join(files, asset.file))) fs.copyFileSync(path.join(source, asset.file), path.join(files, asset.file));
  }
  json(path.join(output, 'catalog.json'), catalog);
  json(path.join(work, 'generation-report.json'), { added, failed });
  console.log(JSON.stringify({ added: added.length, failed: failed.length, assets: Object.keys(catalog.assets).length }));
}

if (action === 'prepare' && catalogFile) prepare();
else if (action === 'pack' && catalogFile) pack();
else throw new Error('Usage: Build-FactoryMembers.cjs prepare|pack <work> <library-root> <audit-dir> <coverage.json> <base-catalog>');
