const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { gzipSync } = require('node:zlib');

const [action, input, work, output] = process.argv.slice(2);
const read = file => fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '');
const json = (file, data) => fs.writeFileSync(file, JSON.stringify(data, null, 2) + '\n');
const hash = data => createHash('sha256').update(data).digest('hex');
const pilot = 'Bearing Frame Assemblies\\Parts\\Z_Bearing Bracket -Mod\\ZE100-2250.iam';

function prepare() {
  const root = path.resolve(output);
  const assemblies = new Map(JSON.parse(read(input)).map(item => [item.Assembly.toLowerCase(), item]));
  const parts = new Map();
  const withinLibrary = file => {
    const relative = file.match(/\\SPCN-3D Library\\(.+)$/i)?.[1];
    if (!relative || relative.split('\\').some(piece => piece === '..' || piece === '.'))
      throw new Error('Invalid library reference: ' + file);
    return relative;
  };
  let count = 0;
  function build(key, prefix, ancestors = []) {
    const record = assemblies.get(key.toLowerCase());
    if (!record || ancestors.includes(record.Assembly)) throw new Error('Unresolved assembly: ' + key);
    return record.Placements.filter(item => !item.Suppressed).map((item, index) => {
      if (item.Error || !item.LocalCandidateExists || item.TransformRowMajorCm?.length !== 16 ||
          !item.TransformRowMajorCm.every(Number.isFinite)) throw new Error('Unverified occurrence: ' + item.Name);
      const relative = withinLibrary(item.LocalCandidate);
      const source = path.join(root, relative);
      const transform = item.TransformRowMajorCm.map((value, i) => [3, 7, 11].includes(i) ? value / 100 : value);
      const id = prefix + (index + 1);
      if (source.toLowerCase().endsWith('.iam')) {
        if (!relative.toLowerCase().startsWith('pumps\\z\\')) throw new Error('Subassembly outside audited root: ' + relative);
        return { id, name: item.Name, transform, source: relative, sha256: hash(fs.readFileSync(source)),
          children: build(relative.slice(8), id + '.', [...ancestors, record.Assembly]) };
      }
      if (!source.toLowerCase().endsWith('.ipt')) throw new Error('Expected Inventor part: ' + source);
      if (!parts.has(relative.toLowerCase())) {
        const revision = hash(fs.readFileSync(source));
        parts.set(relative.toLowerCase(), { id: 'part-' + hash(relative.toLowerCase()).slice(0, 12), path: source, relative, revision });
      }
      count++;
      return { id, name: item.Name, transform, asset: parts.get(relative.toLowerCase()).id };
    });
  }
  const nodes = build(pilot, '');
  const explode = [[0, 0, 0], [0, 0, -0.17], [0, 0, -0.37], [0, 0, -0.27], [0, -0.20, 0]];
  nodes.forEach((node, i) => { node.explode = explode[i]; });
  const source = 'Pumps\\Z\\' + pilot;
  const assemblySha256 = hash(fs.readFileSync(path.join(root, source)));
  if (nodes.length !== 5 || count !== 22 || parts.size !== 18) throw new Error('Pilot assembly no longer matches the audited inventory.');
  const model = {
    id: 'ze100-2250-api8-lk2-qwl-2204901282', series: 'ZE', size: '100-250', model: 'ZE100-2250',
    apiEdition: 8, bearingFrame: 'Z8-LK2-QWL', seal: 'John Crane C/14425LK2', warmUpDrain: '2204901282',
    selection: [{ family: 'Z', size: '100-250', xSubtype: 'XE' }, { family: 'ZE', size: '100-250' }],
    source, assemblySha256, nodes, count, missing: ['impeller', 'motor', 'baseplate'],
  };
  fs.mkdirSync(work, { recursive: true });
  json(path.join(work, 'plan.json'), [...parts.values()]);
  json(path.join(work, 'assembly.json'), model);
  console.log(count + ' occurrences, ' + parts.size + ' unique meshes');
}

function pack() {
  const out = path.join(output, 'parts');
  fs.mkdirSync(out, { recursive: true });
  const model = JSON.parse(read(path.join(work, 'assembly.json')));
  const parts = JSON.parse(read(path.join(work, 'plan.json')));
  const assets = {};
  for (const part of parts) {
    const raw = read(path.join(input, part.id + '.obj'));
    const glb = makeGlb(raw, part.id);
    const file = part.id + '-' + hash(glb).slice(0, 12) + '.glb';
    fs.writeFileSync(path.join(out, file), glb);
    assets[part.id] = { file, source: part.relative, sha256: part.revision };
    console.log(file + ': ' + glb.length + ' bytes (' + gzipSync(glb).length + ' gzip)');
  }
  json(path.join(output, 'catalog.json'), { schema: 1, units: 'm', axes: 'Inventor Y up', assets, models: [model] });
}

function makeGlb(obj, name) {
  const sourcePositions = [], sourceNormals = [], map = new Map(), positions = [], normals = [], indices = [];
  const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
  for (const line of obj.split(/\r?\n/)) {
    const [kind, ...args] = line.trim().split(/\s+/);
    if (kind === 'v' || kind === 'vn') {
      const vector = args.slice(0, 3).map(Number);
      if (vector.length !== 3 || !vector.every(Number.isFinite)) throw new Error('Invalid vector: ' + name);
      (kind === 'v' ? sourcePositions : sourceNormals).push(vector);
    } else if (kind === 'f') {
      const face = args.map(ref => {
        const [v, , n] = ref.split('/').map(Number);
        const vertex = sourcePositions[v > 0 ? v - 1 : sourcePositions.length + v];
        const normal = sourceNormals[n > 0 ? n - 1 : sourceNormals.length + n];
        if (!vertex || !normal) throw new Error('Missing position or normal: ' + name + ': ' + ref);
        const key = v + '/' + n;
        if (!map.has(key)) {
          const magnitude = Math.hypot(...normal);
          if (!magnitude) throw new Error('Zero normal: ' + name);
          map.set(key, positions.length / 3);
          vertex.forEach((coord, axis) => { min[axis] = Math.min(min[axis], coord); max[axis] = Math.max(max[axis], coord); });
          positions.push(...vertex);
          normals.push(...normal.map(coord => coord / magnitude));
        }
        return map.get(key);
      });
      if (face.length !== 3) throw new Error('Expected triangular OBJ: ' + name);
      indices.push(...face);
    }
  }
  if (!indices.length) throw new Error('Empty mesh: ' + name);
  if (max.some((value, i) => value - min[i] > 5)) throw new Error('Unexpected pump part dimensions in metres: ' + name);
  const short = positions.length / 3 <= 65536;
  const chunks = [Float32Array.from(positions), Float32Array.from(normals),
    short ? Uint16Array.from(indices) : Uint32Array.from(indices)];
  const bytes = Buffer.concat(chunks.map(chunk => Buffer.from(chunk.buffer)));
  let offset = 0;
  const bufferViews = chunks.map((chunk, i) => {
    const view = { buffer: 0, byteOffset: offset, byteLength: chunk.byteLength, target: i === 2 ? 34963 : 34962 };
    offset += chunk.byteLength;
    return view;
  });
  const document = {
    asset: { version: '2.0', generator: 'CFL Inventor display export' },
    scene: 0, scenes: [{ nodes: [0] }], nodes: [{ name, mesh: 0 }],
    meshes: [{ primitives: [{ attributes: { POSITION: 0, NORMAL: 1 }, indices: 2 }] }],
    accessors: [
      { bufferView: 0, componentType: 5126, count: positions.length / 3, type: 'VEC3', min: min.map(Math.fround), max: max.map(Math.fround) },
      { bufferView: 1, componentType: 5126, count: normals.length / 3, type: 'VEC3' },
      { bufferView: 2, componentType: short ? 5123 : 5125, count: indices.length, type: 'SCALAR' },
    ], bufferViews, buffers: [{ byteLength: bytes.length }],
  };
  function chunk(data, type, pad) {
    const length = Math.ceil(data.length / 4) * 4;
    const result = Buffer.alloc(8 + length, pad);
    result.writeUInt32LE(length, 0);
    result.writeUInt32LE(type, 4);
    data.copy(result, 8);
    return result;
  }
  const data = [chunk(Buffer.from(JSON.stringify(document)), 0x4e4f534a, 0x20), chunk(bytes, 0x004e4942, 0)];
  const header = Buffer.alloc(12);
  header.write('glTF');
  header.writeUInt32LE(2, 4);
  header.writeUInt32LE(12 + data[0].length + data[1].length, 8);
  return Buffer.concat([header, ...data]);
}

function installAddons() {
  for (const key of ['controls/OrbitControls.js', 'loaders/GLTFLoader.js', 'utils/BufferGeometryUtils.js']) {
    const target = path.join(work, key);
    fs.mkdirSync(path.dirname(target), { recursive: true });
    fs.writeFileSync(target, read(path.join(input, 'examples', 'jsm', key))
      .replace("from 'three';", "from '/sdoc-assets/vendor/three.module.js';"));
  }
  fs.copyFileSync(path.join(input, 'LICENSE'), path.join(work, 'LICENSE'));
}

module.exports = { makeGlb, read, json, hash };
if (require.main === module) {
  if (action === 'prepare' && output) prepare();
  else if (action === 'pack' && output) pack();
  else if (action === 'addons' && work) installAddons();
  else throw new Error('Usage: Build-Pilot.cjs prepare <assembly-placements.json> <workdir> <library-root> | pack <obj-dir> <workdir> <output-dir>');
}
