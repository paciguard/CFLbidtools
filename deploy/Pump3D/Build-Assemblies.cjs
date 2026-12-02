const fs = require('node:fs');
const path = require('node:path');
const { makeGlb, read, json, hash } = require('./Build-Pilot.cjs');

const [action, input, libraryOrSite, work, base] = process.argv.slice(2);
const load = file => JSON.parse(read(file));
const spde = 'SPDE-3D Library\\1_SPDE-3D Library\\Pumps\\Z\\';
const ze80Step = {
  source: 'Bare shaft pump models\\OH2\\ZE\\ZE80-2315\\GA_ZE80-2315_V0.stp',
  sha256: '9791a623ce78e9b2bfa03a72f49876e1d67697fa7d9acfdbb63e5b73da810f37',
  casing: '0104099694',
  cover: '0104090305',
  frame: 'Z8-LK2-QWL',
  drain: '2204644829',
  bomRow: 264,
};
const nonGeometry = new Map([['Test\\Part2.ipt', 'f77e2dec03af46d8345e7aed454473dc6934d59102107809da03f89a552e5780']]);
const standardOmissions = ['seal', 'impeller', 'motor', 'baseplate'];
const archivedBearing = ['QFL', 'QWL', 'ZFL'].map(code =>
  'Pumps\\Z\\Bearing Frame Assemblies\\_old\\ZF25-2200-' + code + '-10th.iam');
const leafCount = nodes => nodes.reduce((count, node) => count + (node.asset ? 1 : leafCount(node.children)), 0);
const auxiliary = /^(?:3104047702_Guide piece|4104043149_Guide piece|4104089593_Hexagon nipple_L=60_RME250-380|DN15PN40sw_flange|0\.5x2,77pipe_104961104206_1|DIN 125-2 - B 13A|DIN 933 - M12  x 25|ISO 4032 - M12DIN EN|DIN 835 - M12 x 40 - 1,75)(?:\.ipt|:\d+)$/i;
function zf(model, size, project, casing, cover, frameFile, bearingFrame, variant, allowAuxiliary = true) {
  return { source: spde + 'ZF\\' + model + '_' + project + '.iam', model, size, series: 'ZF', casing,
    cover, frameFile, bearingFrame, configLabel: project + ' · ' + variant + ' · API 版次未核实',
    sourceRemark: 'SPDE 项目装配，轴端与轴承架为外形模型。',
    missing: standardOmissions, allowAuxiliary };
}
const cases = [
  { source: 'Test\\OldVersions\\ZA40-2250.0002.iam', model: 'ZA40-2250', size: '40-250', series: 'ZA',
    casing: '0104069566', cover: '1104081148', bearingFrame: 'Z7-LK2-QWL', bomRow: 82,
    configLabel: 'Z7-LK2-QWL · 存档装配 0002', missing: ['seal', 'impeller', 'drain', 'motor', 'baseplate'],
    sourceRemark: 'Inventor 0002 存档；泵型及泵体、泵盖图号与配套表第 82 行一致。' },
  { source: 'Test\\OldVersions\\Assembly2.0001.iam', model: 'ZA150-3315', size: '150-315', series: 'ZA',
    casing: '0104069592', cover: '0104069648', bearingFrame: 'Z7-LK3-QWL', bomRow: 423,
    configLabel: 'Z7-LK3-QWL · 存档装配 0001', missing: ['seal', 'impeller', 'drain', 'motor', 'baseplate'],
    sourceRemark: 'Inventor 0001 存档；泵型及泵体、泵盖图号与配套表第 423 行一致。' },
  { source: 'Test\\Assembly2.iam', model: 'ZA100-3500', size: '100-500', series: 'ZA',
    casing: '0104069758', cover: '0104069389', bearingFrame: 'Z7-LK3-QWL', bomRow: 387,
    configLabel: 'Z7-LK3-QWL · 标准泵盖', missing: ['seal', 'impeller', 'drain', 'motor', 'baseplate'] },
  { source: 'Test\\ZEG50-2250.iam', model: 'ZEG50-2250', size: '50-250', series: 'ZE', apiEdition: 8,
    casing: '0104099597', cover: '1104081683', bearingFrame: 'Z8-LK2-QWL', bomRow: 158,
    configLabel: 'ZE8 · Z8-LK2-QWL · 夹套', missing: ['seal', 'impeller', 'motor', 'baseplate'] },
  { source: spde + 'ZE\\ZE25-2200_103452-050.iam', model: 'ZE25-2200', size: '25-200', series: 'ZE',
    casing: '0104093773', cover: '1204642122', bearingFrame: 'NEP 2 · 无风扇',
    frameFile: 'Bearing frame size 2 - without fan.ipt',
    configLabel: '103452-050 · 150RF · API 版次未核实', missing: ['seal', 'impeller', 'motor', 'baseplate'],
    sourceRemark: 'SPDE 项目装配，轴端与轴承架为外形模型。' },
  zf('ZF150-3400', '150-400', '103482-050', '0204640312', '0104091794', 'Bearing frame size 3.ipt', 'NEP 3', '600RF', false),
  zf('ZF100-3500', '100-500', '103476-050-100', '0104099912', '0204641913', 'Bearing frame size 3.ipt', 'NEP 3', '600RF'),
  zf('ZF40-2315', '40-315', '103454-050', '0204654654', '0204650573', 'Bearing frame size 2 - without fan.ipt', 'NEP 2 · 无风扇', 'PN40'),
  zf('ZF400-6500', '400-500', '103454-100', '0204654655', '0204654181', 'Bearing frame size 6 - without fan.ipt', 'NEP 6 · 无风扇', 'PN64'),
  zf('ZF50-3400', '50-400', '103463-050', 'XXX_Volute Casing_ZF50-X400_600 RJF', '0204641452', 'Bearing frame size 3.ipt',
    'NEP 3', '600RJF · 泵体暂无正式图号', false),
  ...['103404-050', '4', '8'].map(project =>
    zf('ZF80-2250', '80-250', project, '0104090851', '0204650808', 'Bearing frame size 2 - without fan.ipt', 'NEP 2 · 无风扇', '600RF')),
  ...['103049-050', '103563-050-200'].map(project =>
    zf('ZFn200-7630', '200-630', project, '0204654468', '0204650039', '0204654484_Bearing bracket_ZFn200-7630.ipt',
      '0204654484 · ZFn200-7630', 'ZFn')),
];

function prepare() {
  const bundle = load(base);
  const native = ['placements.json', 'spde-placements.json', 'archive-placements.json'].flatMap(name => load(path.join(input, name)));
  const assemblies = new Map(native.map(entry => [entry.Assembly.toLowerCase(), entry]));
  const assets = new Map(Object.entries(bundle.assets).map(([id, asset]) => [asset.source.toLowerCase(), { id, ...asset }]));
  const pending = new Map();
  const resolve = relative => {
    if (!relative || path.win32.isAbsolute(relative) || relative.split(/[\\/]/).some(segment => segment === '.' || segment === '..'))
      throw new Error('Invalid library reference: ' + relative);
    return path.join(libraryOrSite, relative);
  };
  const digest = relative => hash(fs.readFileSync(resolve(relative)));
  function tree(file, limits, prefix = '', lineage = []) {
    const record = assemblies.get(file.toLowerCase());
    if (!record || record.Error || lineage.includes(record.Assembly)) throw new Error('Unresolved assembly: ' + file);
    if (record.SourceSha256.toLowerCase() !== digest(file)) throw new Error('File changed after CAD inspection: ' + file);
    return record.Occurrences.filter(node => !node.Suppressed).flatMap((node, i) => {
      if (nonGeometry.has(node.Source)) {
        if (digest(node.Source) !== nonGeometry.get(node.Source)) throw new Error('Construction document changed: ' + node.Source);
        return [];
      }
      const missing = node.Name ?? path.win32.basename(node.SavedReference ?? '');
      if (limits.allowAuxiliary && node.Error && auxiliary.test(missing)) {
        limits.omitted.push(missing);
        return [];
      }
      if (node.Error || !node.Source || node.Transform?.length !== 16 || !node.Transform.every(Number.isFinite))
        throw new Error('Unresolved occurrence: ' + (node.Name ?? node.SavedReference));
      const id = prefix + (i + 1);
      const occurrence = { id, name: node.Name, transform: node.Transform };
      if (/\.iam$/i.test(node.Source)) return { ...occurrence, source: node.Source, sha256: digest(node.Source),
        children: tree(node.Source, limits, id + '.', [...lineage, record.Assembly]) };
      if (!/\.ipt$/i.test(node.Source)) throw new Error('Unsupported source: ' + node.Source);
      const key = node.Source.toLowerCase();
      const previous = assets.get(key);
      const sha = digest(node.Source);
      if (previous) {
        if (previous.sha256 !== sha) throw new Error('Previously exported part revision changed: ' + node.Source);
        return { ...occurrence, asset: previous.id };
      }
      if (!pending.has(key)) pending.set(key, { id: 'part-' + hash(key).slice(0, 12),
        relative: node.Source, revision: sha, path: resolve(node.Source) });
      return { ...occurrence, asset: pending.get(key).id };
    });
  }
  const bom = load(path.join(work, 'workbook-cells.json')).flatMap(book => book.Sheets).find(sheet => sheet.Name === '泵部件');
  const drawing = value => String(value ?? '').replace(/[-\s]/g, '');
  const verified = [];
  for (const review of cases) {
    const { source, casing, cover, frameFile, bomRow, allowAuxiliary, ...metadata } = review;
    const leaves = assemblies.get(source.toLowerCase())?.Occurrences.filter(node => !node.Suppressed) ?? [];
    const byName = number => leaves.filter(node => node.Source && path.win32.basename(node.Source).includes(number));
    const frame = frameFile ?? (metadata.bearingFrame + '.iam');
    if (byName(casing).length !== 1 || byName(cover).length !== 1 ||
        leaves.filter(node => path.win32.basename(node.Source ?? '') === frame).length !== 1)
      throw new Error('Saved assembly no longer matches the reviewed casing, cover and frame: ' + source);
    if (metadata.series === 'ZE' && metadata.apiEdition && !frame.startsWith('Z' + metadata.apiEdition + '-'))
      throw new Error('ZE bearing frame does not match the API edition: ' + source);
    if (bomRow) {
      const row = bom.Rows[bomRow];
      if (drawing(row.B?.Value) !== casing || drawing(row.AB?.Value) !== cover ||
          (metadata.apiEdition && !String(row.A?.Value).includes('第' + metadata.apiEdition + '版')))
        throw new Error('Source drawings no longer match BOM row ' + bomRow);
      if (source.includes('\\OldVersions\\') && row.A?.Value !== metadata.model)
        throw new Error('The archived model does not match the BOM engineering code: ' + source);
    }
    const omitted = [];
    const nodes = tree(source, { allowAuxiliary, omitted });
    verified.push({ ...metadata, id: 'pump-native-' + hash(source.toLowerCase()).slice(0, 14), kind: 'pump', scope: 'pump',
      configLabel: metadata.configLabel + (omitted.length ? ' · 缺 ' + omitted.length + ' 项' : ''),
      casingDrawing: casing.startsWith('XXX') ? undefined : casing, coverDrawing: cover, source,
      assemblySha256: digest(source), bomRow, nodes, count: leafCount(nodes), unresolvedOccurrences: omitted });
  }
  const source = archivedBearing[0];
  const baseline = assemblies.get(source.toLowerCase())?.Occurrences;
  if (!baseline || archivedBearing.some(file => JSON.stringify(assemblies.get(file.toLowerCase())?.Occurrences) !== JSON.stringify(baseline)))
    throw new Error('The three archived ZF25 bearing layouts are no longer identical.');
  const nodes = tree(source, {});
  verified.push({ id: 'bearing-zf25-2200-api10-archive', kind: 'subassembly', scope: 'bearing',
    model: 'ZF25-2200', series: 'ZF', apiEdition: 10, configLabel: 'API 10 · QFL / QWL / ZFL 存档',
    sourceRemark: '三个存档的零件和放置相同；此为轴承架组件，未核实各冷却配置。',
    source, assemblySha256: digest(source), equivalentArchives: archivedBearing.slice(1).map(file => ({ file, sha256: digest(file) })),
    nodes, count: leafCount(nodes), missing: [] });
  json(path.join(work, 'plan.json'), [...pending.values()]);
  json(path.join(work, 'assemblies.json'), verified);
  console.log(verified.length + ' assemblies and ' + pending.size + ' new part assets.');
}

function writeMesh(inputFile, meshId, output, source, revision) {
  const glb = makeGlb(read(inputFile), meshId);
  const file = meshId + '-' + hash(glb).slice(0, 12) + '.glb';
  fs.writeFileSync(path.join(output, file), glb);
  return { file, sha256: revision, source };
}

function reviewedStep(assets, output) {
  const folder = path.join(work, 'step-ze80');
  const placements = path.join(folder, 'step-placements.json');
  if (!fs.existsSync(placements)) return null;
  const { sourceSha256, nodes: roots } = load(placements);
  const bom = load(path.join(work, 'workbook-cells.json')).flatMap(book => book.Sheets).find(sheet => sheet.Name === '泵部件');
  const row = bom.Rows[ze80Step.bomRow];
  const drawing = value => String(value ?? '').replace(/[-\s]/g, '');
  if (sourceSha256.toLowerCase() !== ze80Step.sha256 ||
      row.A?.Value !== 'ZE80-2315第8版' || drawing(row.B?.Value) !== ze80Step.casing || drawing(row.AB?.Value) !== ze80Step.cover)
    throw new Error('ZE80-2315 STEP revision or pump BOM changed.');
  if (roots.length !== 4 || ![ze80Step.casing, ze80Step.cover, ze80Step.frame, ze80Step.drain]
    .every(expected => roots.filter(node => node.Name.includes(expected)).length === 1))
    throw new Error('ZE80-2315 STEP casing, cover, frame, or drain does not match the reviewed record.');
  function convert(node) {
    const base = { id: node.Id, name: node.Name, transform: node.Transform };
    if (node.Mesh && /^step-\d+(?:-\d+)*$/.test(node.Mesh)) {
      const source = ze80Step.source + '#' + node.Mesh;
      const id = 'part-' + hash(ze80Step.sha256 + '#' + node.Mesh).slice(0, 12);
      if (!assets[id]) assets[id] = writeMesh(path.join(folder, node.Mesh + '.obj'), id, output, source, ze80Step.sha256);
      return { ...base, asset: id };
    }
    if (!node.Children?.length) throw new Error('Unresolved STEP component: ' + node.Name);
    return { ...base, children: node.Children.map(convert), source: ze80Step.source + '#' + node.Id, sha256: ze80Step.sha256 };
  }
  const nodes = roots.map(convert);
  if (leafCount(nodes) !== 15) throw new Error('Unexpected ZE80-2315 STEP part count.');
  return { id: 'pump-step-ze80-2315-api8', kind: 'pump', scope: 'pump', series: 'ZE',
    model: 'ZE80-2315', size: '80-315', apiEdition: 8, configLabel: 'ZE8 · Z8-LK2-QWL · STEP 参考',
    bearingFrame: ze80Step.frame, casingDrawing: ze80Step.casing, coverDrawing: ze80Step.cover,
    warmUpDrain: ze80Step.drain, source: ze80Step.source, sourceRoot: '3D drawings',
    sourceRemark: 'STEP 根名称为旧占位型号；泵体、泵盖和配套表第 264 行均确认 ZE80-2315 第 8 版。',
    assemblySha256: ze80Step.sha256, bomRow: ze80Step.bomRow, nodes, count: leafCount(nodes), missing: standardOmissions };
}

function pack() {
  const catalog = load(base);
  const models = load(path.join(work, 'assemblies.json'));
  const assets = { ...catalog.assets };
  const output = path.join(libraryOrSite, 'parts');
  fs.mkdirSync(output, { recursive: true });
  for (const part of load(path.join(work, 'plan.json')))
    assets[part.id] = writeMesh(path.join(input, part.id + '.obj'), part.id, output, part.relative, part.revision);
  const step = reviewedStep(assets, output);
  if (step) models.push(step);
  const ids = new Set(models.map(model => model.id));
  const [first, ...rest] = catalog.models.filter(model => !ids.has(model.id));
  const pilot = { ...first, casingDrawing: '0104099297', coverDrawing: '0104090747' };
  json(path.join(libraryOrSite, 'catalog.json'), { ...catalog, assets, models: [pilot, ...models, ...rest] });
}

if (action === 'prepare' && base) prepare();
else if (action === 'pack' && base) pack();
else throw new Error('Usage: Build-Assemblies.cjs <prepare|pack> <placement-dir|obj-dir> <library-root|staging-site> <work-dir> <previous-catalog>');
