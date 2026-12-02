const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { hash, json, makeGlb } = require('./Build-Pilot.cjs');
const { ShapeUtils, Vector2 } = require('../../vendor/SDOCtools/ZTools.Standalone/wwwroot/vendor/three.core.js');

const [catalogFile, workbook] = process.argv.slice(2);
assert(catalogFile && workbook, 'Usage: Build-MzaOutline.cjs <catalog.json> <P5400 底座参数表.xls>');
const folder = path.join(path.dirname(catalogFile), 'parts');
const data = JSON.parse(fs.readFileSync(catalogFile, 'utf8'));
const mza = data.models.find(model => model.id === 'baseplate-sw-mza-100-2200-200l');
assert.equal(mza.assemblySha256, '7f2c08ce96af60ade8780d8f3bde4cac2b158e77038f77de77c62f219ae9ebd2');
const comparison = mza.baseplateComparison;
const swap = comparison.swap;
const outline = {
  workbook: '底座参数表.xls',
  sha256: '014dffbcfac0bab5ac9ddc91f85351932b83316299c6fa8cf4ae067143bfec5c',
  dimensionsMm: { length: 2100, width: 1065, channelHeight: 140 },
  cells: { length: 'GA!D9', width: 'GA!D15', channelHeight: 'GA!D20' }
};
assert.equal(hash(fs.readFileSync(workbook)), outline.sha256, 'Review the GA values for this workbook revision.');
const { length, width, channelHeight } = outline.dimensionsMm;
const nativeLength = comparison.savedDimensionsMm['L@Plane2'] / 1000;
const nativeWidth = comparison.savedDimensionsMm['B@Distance6'] / 1000;
const widening = (width / 1000 - nativeWidth) / 2;
const front = -swap.transform[11];
const rear = length / 1000 - nativeLength - front;
assert(widening > 0 && rear > 0 && front > 0);

const capTolerance = 1e-6;
const coordinateKey = point => point.map(v => Math.round(v / capTolerance)).join(',');
function readMesh(asset) {
  const bytes = fs.readFileSync(path.join(folder, asset.file));
  const header = bytes.readUInt32LE(12) + 20;
  const doc = JSON.parse(bytes.toString('utf8', 20, header));
  const [positions, normals, indices] = doc.accessors;
  const offset = accessor => header + 8 + doc.bufferViews[accessor.bufferView].byteOffset + (accessor.byteOffset ?? 0);
  const vector = (accessor, i) => [0, 4, 8].map(k => bytes.readFloatLE(offset(accessor) + i * 12 + k));
  const vertices = Array.from({ length: positions.count }, (_, i) => [vector(positions, i), vector(normals, i)]);
  const shorts = indices.componentType === 5123;
  const index = i => shorts ? bytes.readUInt16LE(offset(indices) + i * 2) : bytes.readUInt32LE(offset(indices) + i * 4);
  const faces = Array.from({ length: indices.count / 3 }, (_, i) => [0, 1, 2].map(k => vertices[index(i * 3 + k)]));
  return { faces, min: positions.min, max: positions.max };
}

function extend(faces, axis, edge, delta, label, drop = 0) {
  const cap = [], solid = [];
  for (const face of faces) (face.every(([point]) => Math.abs(point[axis] - edge) < capTolerance) ? cap : solid).push(face);
  assert(cap.length, 'No CAD end face to extend: ' + label);
  const segments = new Map();
  for (const face of cap) for (let i = 0; i < 3; i++) {
    const a = face[i][0], b = face[(i + 1) % 3][0];
    const start = coordinateKey(a), end = coordinateKey(b);
    if (start === end) continue;
    const key = [start, end].sort().join('/');
    if (segments.has(key)) {
      assert.equal(coordinateKey(segments.get(key)[0]), end, 'Inconsistent CAD cap winding: ' + label);
      segments.delete(key);
    } else segments.set(key, [a, b]);
  }
  assert(segments.size >= 3, 'No closed CAD profile: ' + label);
  const d = [0, drop, 0];
  d[axis] += delta;
  const move = point => point.map((value, i) => value + d[i]);
  solid.push(...cap.map(face => face.map(([point, normal]) => [move(point), normal])));
  for (const [a, b] of segments.values()) {
    const v = b.map((value, i) => value - a[i]);
    const normal = [v[1] * d[2] - v[2] * d[1], v[2] * d[0] - v[0] * d[2], v[0] * d[1] - v[1] * d[0]];
    assert(Math.hypot(...normal) > 0, label);
    solid.push([[a, normal], [b, normal], [move(b), normal]],
      [[a, normal], [move(b), normal], [move(a), normal]]);
  }
  return solid;
}

function continueRail(faces, cut, end) {
  const sign = Math.sign(end - cut);
  const body = [], profile = new Map();
  const mix = (a, b) => {
    const t = (cut - a[0][0]) / (b[0][0] - a[0][0]);
    return a.map((vector, i) => vector.map((v, j) => i === 0 && j === 0 ? cut : v + t * (b[i][j] - v)));
  };
  const move = ([p, n]) => [[end, p[1], p[2]], n];
  for (const face of faces) {
    const clipped = [];
    for (let i = 0; i < 3; i++) {
      const a = face[i], b = face[(i + 1) % 3];
      const keepA = (a[0][0] - cut) * sign < 0, keepB = (b[0][0] - cut) * sign < 0;
      if (keepA) clipped.push(a);
      if (keepA !== keepB) clipped.push(mix(a, b));
    }
    for (let i = 1; i + 1 < clipped.length; i++) body.push([clipped[0], clipped[i], clipped[i + 1]]);
    for (let i = 0; i < clipped.length; i++) {
      const a = clipped[i], b = clipped[(i + 1) % clipped.length];
      if (a[0][0] !== cut || b[0][0] !== cut) continue;
      const key = coordinateKey(a[0]);
      const next = coordinateKey(b[0]);
      if (key === next) continue;
      assert(!profile.has(key), 'Ambiguous channel slice at ' + key + ', next ' + next);
      profile.set(key, [a, b]);
    }
  }
  assert(profile.size >= 8, 'Full channel profile not found behind the end cutback');
  const contour = [];
  const first = profile.keys().next().value;
  let key = first;
  for (let i = 0; i < profile.size; i++) {
    const segment = profile.get(key);
    assert(segment && (i === 0 || key !== first), 'Channel slice must be one continuous U-section');
    const [a, b] = segment;
    contour.push(a[0]);
    body.push([b, a, move(a)], [b, move(a), move(b)]);
    key = coordinateKey(b[0]);
  }
  assert.equal(key, first, 'Open channel profile');
  const section = contour.map(([, y, z]) => new Vector2(y, z));
  const triangles = ShapeUtils.triangulateShape(section, []);
  assert(triangles.length && ShapeUtils.area(section) !== 0);
  for (const [i, j, k] of triangles) {
    const a = section[i], b = section[j], c = section[k];
    const area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
    const indices = area * sign > 0 ? [i, j, k] : [i, k, j];
    body.push(indices.map(index => [[end, section[index].x, section[index].y], [sign, 0, 0]]));
  }
  return body;
}

const outlineAssetId = nodeId => 'part-' + hash(mza.id + '/p5400-outline/' + nodeId).slice(0, 12);
function saveMesh(node, faces) {
  const id = outlineAssetId(node.id);
  let index = 0;
  const obj = faces.map(face =>
    face.map(([v, n]) => 'v ' + v.join(' ') + '\nvn ' + n.join(' ') + '\n').join('') +
    'f ' + face.map(() => { index++; return index + '//' + index; }).join(' ')).join('\n');
  const mesh = makeGlb(obj, id);
  const file = id + '-' + hash(mesh).slice(0, 12) + '.glb';
  fs.writeFileSync(path.join(folder, file), mesh);
  data.assets[id] = { ...data.assets[node.asset], file,
    outline: { sourceAsset: node.asset, workbookSha256: outline.sha256 } };
  return { ...node, asset: id };
}

function channelFaces(outside, inward, profile, drain, joints = []) {
  const { span, rise, depth, thickness } = profile;
  const half = span / 2;
  const clearance = 0.001;
  const accessY = drain ? [drain.min[1] - clearance, drain.max[1] + clearance] : [];
  const accessZ = drain ? [drain.min[2] - clearance, drain.max[2] + clearance] : [];
  const planes = [
    [outside, outside + inward * thickness, outside + inward * depth].sort((a, b) => a - b),
    [0, thickness, ...accessY, rise - thickness, rise],
    [-half, ...accessZ, ...joints.flat(), half].sort((a, b) => a - b)
  ];
  assert(planes.every(values => values.every((v, i) => !i || v > values[i - 1])), 'End channel clearance conflicts with a flange');
  const limits = planes.map(values => values.length - 1);
  const web = inward === 1 ? 0 : 1;
  const occupied = cell => {
    if (cell.some((i, axis) => i < 0 || i >= limits[axis])) return false;
    const [i, j, k] = cell;
    const across = (planes[2][k] + planes[2][k + 1]) / 2;
    const inRange = ([low, high]) => low < across && across < high;
    if (j === 0 || j === limits[1] - 1) return i === web || !joints.some(inRange);
    return i === web && !(drain && j === 2 && inRange(accessZ));
  };
  const faces = [];
  // Shared grid planes make the web, both flanges and the drain cutout one solid boundary.
  for (let i = 0; i < limits[0]; i++) for (let j = 0; j < limits[1]; j++) for (let k = 0; k < limits[2]; k++) {
    const cell = [i, j, k];
    if (!occupied(cell)) continue;
    for (const axis of [0, 1, 2]) for (const side of [-1, 1]) {
      const neighbor = [...cell];
      neighbor[axis] += side;
      if (occupied(neighbor)) continue;
      const corner = (u, v) => {
        const indices = [...cell];
        indices[axis] += side === 1 ? 1 : 0;
        indices[(axis + 1) % 3] += u;
        indices[(axis + 2) % 3] += v;
        return indices.map((index, d) => planes[d][index]);
      };
      const normal = [0, 0, 0];
      normal[axis] = side;
      const corners = [corner(0, 0), corner(1, 0), corner(1, 1), corner(0, 1)];
      if (side < 0) corners.reverse();
      for (const triangle of [[0, 1, 2], [0, 2, 3]]) faces.push(triangle.map(n => [corners[n], normal]));
    }
  }
  return faces;
}

function shiftAcross(node, z) {
  const transform = [...node.transform];
  // The saved SolidWorks profiles have already been turned into a Y-up viewer frame.
  transform[11] -= z;
  return { ...node, transform };
}

function multiply(a, b) {
  return a.map((_, i) => [0, 1, 2, 3].reduce((sum, k) => sum + a[(i & 12) + k] * b[4 * k + (i & 3)], 0));
}

function inventorSupport() {
  const unit = data.models.find(model => model.id === comparison.target);
  const original = unit.nodes.find(node => node.id === swap.node);
  assert.equal(unit.assemblySha256, swap.unitSha256);
  assert.equal(original.sha256, swap.baseplateSha256);
  const foot = unit.nodes.find(node => /^Z_Support Foot /.test(node.name));
  assert(foot?.name.includes('4-204 903 208') && unit.bearingFrame === 'Z7-LK2-QWL');
  const support = [
    { occurrence: '7.12', name: 'Inventor 轴承架顶板', file: '泵中底脚板.ipt', revision: 'f5802100ab86f9ceae93a84f6d4badd7425b07464cb6c27a73e95be74e29c179' },
    { occurrence: '7.13', name: 'Inventor 轴承架支撑板:1', file: '泵支撑板5.ipt', revision: '51117e4bc9c48ddbf3d55454a4fab251d73eeaf9a97294bc198a6ca29c8269f5' },
    { occurrence: '7.14', name: 'Inventor 轴承架支撑板:2', file: '泵支撑板5.ipt', revision: '51117e4bc9c48ddbf3d55454a4fab251d73eeaf9a97294bc198a6ca29c8269f5' }
  ];
  const m = swap.transform;
  const inverse = [m[0],m[4],m[8],0, m[1],m[5],m[9],0, m[2],m[6],m[10],0, 0,0,0,1];
  for (const i of [0, 4, 8]) inverse[i + 3] = -(inverse[i] * m[3] + inverse[i + 1] * m[7] + inverse[i + 2] * m[11]);
  const frame = multiply(inverse, original.transform);
  return support.map(({ occurrence, name, file, revision }) => {
    const node = original.children.find(child => child.id === occurrence);
    assert(node?.asset, occurrence);
    const asset = data.assets[node.asset];
    assert(asset.source.endsWith('\\' + file) && asset.sha256 === revision, name);
    // The P5400 mating face stays fixed relative to the original bearing foot above the baseplate.
    return { id: 'iv-bearing-' + occurrence.split('.').at(-1), asset: node.asset, name,
      transform: multiply(frame, node.transform), originalOccurrence: occurrence };
  });
}

const activeProfiles = new Set();
function profile(node, axis, low, high, drop = 0) {
  const asset = data.assets[node.asset];
  const { faces, min, max } = readMesh(asset);
  const bump = (mesh, move, edge, drop) => move ? extend(mesh, axis, edge, move, node.id + ': ' + node.name, drop) : mesh;
  activeProfiles.add(node.id);
  return saveMesh(node, bump(bump(faces, low, min[axis], drop), high, max[axis]));
}

const railIds = ['sw-001', 'sw-035'];
const removedSupport = ['sw-009', 'sw-026', 'sw-027', 'sw-030'];
assert.deepEqual(mza.nodes.filter(node => /^(立板[34]\^|轴承架支脚-)/.test(node.name)).map(node => node.id), removedSupport);
const widthProfiles = new Set(['sw-023', 'sw-031', 'sw-034', 'sw-065']);
const oneSided = new Set(['sw-054', 'sw-056', 'sw-058', 'sw-059', 'sw-060', 'sw-063']);
const rearId = 'sw-028';
const innerWall = 'sw-037', tray = 'sw-052', drainId = 'sw-036';
const trayChannels = ['sw-008', 'sw-062'];
const frontMembers = [...trayChannels, tray];
const thickness = 0.008;
const innerFront = -front + thickness;
const nativeMesh = id => readMesh(data.assets[mza.nodes.find(node => node.id === id).asset]);
const trayMesh = nativeMesh(tray);
const topAt = x => Math.min(...trayMesh.faces.flatMap(face => face
  .filter(([p]) => Math.abs(p[0] - x) < capTolerance).map(([p]) => p[1])));
const start = trayMesh.min[0], end = trayMesh.max[0];
const drop = (topAt(start) - topAt(end)) * (start - innerFront) / (end - start);
assert(drop > 0.012 && drop < 0.013);
const joints = trayChannels.map(id => {
  const { min, max } = nativeMesh(id);
  return [min[2], max[2]];
});
const nativeDrain = nativeMesh(drainId);
const frontDrain = { min: [nativeDrain.min[0], nativeDrain.min[1] + drop, nativeDrain.min[2]],
  max: [nativeDrain.max[0], nativeDrain.max[1] + drop, nativeDrain.max[2]] };
delete data.assets[outlineAssetId(innerWall)];
const nodes = mza.nodes.filter(node => node.id !== rearId && node.id !== innerWall && !removedSupport.includes(node.id)).map(node => {
  const rail = railIds.indexOf(node.id);
  if (rail >= 0) {
    const { faces, min, max } = readMesh(data.assets[node.asset]);
    assert(Math.abs(max[1] - min[1] - channelHeight / 1000) < capTolerance);
    // The saved rail's last 50 mm taper to a bare web. At 60 mm the flanges are full and the mounting holes have not begun.
    const full = continueRail(continueRail(faces, 0.060, -front), nativeLength - 0.060, nativeLength + rear);
    activeProfiles.add(node.id);
    return shiftAcross(saveMesh(node, full), widening * (rail ? -1 : 1));
  }
  if (widthProfiles.has(node.id)) {
    return profile(node, 2, -widening, widening);
  }
  if (frontMembers.includes(node.id)) {
    const { min } = readMesh(data.assets[node.asset]);
    // Continue the original tray slope to the web; the reinforcing channels stay level.
    return profile(node, 0, innerFront - min[0], 0, node.id === tray ? drop : 0);
  }
  if (node.id === drainId) {
    const transform = [...node.transform];
    transform[3] -= front;
    transform[7] -= drop;
    return { ...node, transform };
  }
  if (oneSided.has(node.id)) {
    const { min, max } = readMesh(data.assets[node.asset]);
    return profile(node, 2, min[2] < 0 ? -widening : 0, max[2] > 0 ? widening : 0);
  }
  if (/^(槽钢垫块|槽钢筋板|侧吊耳|接地端子)/.test(node.name)) {
    const { min, max } = readMesh(data.assets[node.asset]);
    return shiftAcross(node, widening * Math.sign(min[2] + max[2]));
  }
  return node;
});
assert.equal(activeProfiles.size, railIds.length + widthProfiles.size + oneSided.size + frontMembers.length);
const endChannelIds = ['sw-frame-front', rearId];
const referenceChannel = mza.nodes.find(node => node.id === 'sw-023');
const crossSection = readMesh(data.assets[referenceChannel.asset]);
const depth = 0.060;
const channel = { span: width / 1000 - 2 * depth, rise: channelHeight / 1000, depth, thickness };
assert(Math.abs(crossSection.max[0] - crossSection.min[0] - channel.depth) < capTolerance);
assert(Math.abs(crossSection.max[1] - crossSection.min[1] - channel.rise) < capTolerance);
assert(Math.abs(crossSection.max[2] - crossSection.min[2] + 2 * widening - channel.span) < capTolerance);
nodes.push(
  saveMesh({ ...referenceChannel, id: endChannelIds[0], name: '外框前端 U 型槽钢' }, channelFaces(-front, 1, channel, frontDrain, joints)),
  saveMesh({ ...referenceChannel, id: endChannelIds[1], name: '外框后端 U 型槽钢' }, channelFaces(nativeLength + rear, -1, channel))
);
const support = inventorSupport();
nodes.splice(nodes.findIndex(node => node.id === 'sw-031'), 0, ...support);
swap.outline = { ...outline, railIds, endChannelIds, nodes, frontTray: { innerWall, members: frontMembers, tray, drain: drainId }, bearingSupport: {
  removedSupport, importedSupport: support.map(node => node.id),
  plateThicknessCell: 'inventor-fx!B44', webThicknessCell: 'inventor-fx!B42'
} };
swap.remark = 'MZA 半集液底座（原型图号 3-071 2037G）：外框 ' + length + ' × ' + width +
  ' mm；两侧主槽钢各长 ' + length + ' mm、高 ' + channelHeight + ' mm，上下翼缘均延伸到两端。集液板和两条加强槽钢延伸至前端，已移除内侧挡板，排液接头移至前横梁。LK2 底座支撑采用 P5400 Inventor 的 80 × 80 × 25 mm 顶板和双 15 mm 支撑板。保留 P5400 Plan 23 + M 原管路。仅作装配预览，不作为制造依据。';
swap.status = '已采用 P5400 LK2 支座尺寸；原轴承架支脚及管路位置不变。与 MZA 横梁的连接和间隙仍需校核。';
json(catalogFile, data);
console.log('Built the MZA P5400 outline with ' + activeProfiles.size + ' extended CAD profiles, two U-section end channels and 3 archived Inventor support parts.');
