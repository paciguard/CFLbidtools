const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { hash } = require('./Build-Pilot.cjs');

const folder = process.argv[2] ?? 'wwwroot/pump-models';
const { schema, units, assets, models } = JSON.parse(fs.readFileSync(path.join(folder, 'catalog.json'), 'utf8'));
assert.equal(schema, 1);
assert.equal(units, 'm');
assert.equal(new Set(models.map(model => model.id)).size, models.length);
const used = new Set();
for (const model of models) {
  const ids = new Set();
  function inspect(nodes) {
    let count = 0;
    for (const node of nodes) {
      assert.ok(!ids.has(node.id), model.id + ':' + node.id);
      ids.add(node.id);
      const m = node.transform;
      assert.equal(m.length, 16);
      assert.ok(m.every(Number.isFinite));
      assert.ok(Math.hypot(m[12], m[13], m[14], m[15] - 1) < 1e-8);
      const det = m[0] * (m[5] * m[10] - m[6] * m[9]) - m[1] * (m[4] * m[10] - m[6] * m[8]) +
        m[2] * (m[4] * m[9] - m[5] * m[8]);
      assert.ok(Math.abs(det - 1) < 1e-6, model.id + ':' + node.id + ' determinant ' + det);
      if (node.asset) {
        assert.ok(assets[node.asset], node.asset);
        assert.ok(!node.children);
        used.add(node.asset);
        count++;
      } else {
        assert.match(node.sha256, /^[0-9a-f]{64}$/);
        assert.ok(node.children.length);
        count += inspect(node.children);
      }
    }
    return count;
  }
  assert.equal(inspect(model.nodes), model.count);
  if (model.kind === 'part') {
    assert.equal(model.count, 1);
    assert.match(model.bomCell, /^(?:B|AB|AD|AF)\d+$/);
    assert.match(model.drawing, /^\d+$/);
    assert.equal(assets[model.nodes[0].asset].sha256, model.sourceSha256);
  } else assert.match(model.assemblySha256, /^[0-9a-f]{64}$/);
  if ((model.kind ?? 'pump') !== 'pump') assert.ok(!model.selection, 'standalone preview must not be offered as a complete pump');
}
assert.equal(used.size, Object.keys(assets).length);
for (const asset of Object.values(assets)) {
  assert.match(asset.sha256, /^[0-9a-f]{64}$/);
  assert.match(asset.file, /^part-[0-9a-f]{12}-[0-9a-f]{12}\.glb$/);
  const glb = fs.readFileSync(path.join(folder, 'parts', asset.file));
  assert.equal(glb.toString('ascii', 0, 4), 'glTF');
  assert.equal(glb.readUInt32LE(4), 2);
  assert.equal(glb.readUInt32LE(8), glb.length);
  assert.ok(asset.file.endsWith(hash(glb).slice(0, 12) + '.glb'));
  const jsonEnd = 20 + glb.readUInt32LE(12);
  const gltf = JSON.parse(glb.toString('utf8', 20, jsonEnd));
  const [positions, normals, indices] = gltf.accessors;
  assert.ok(positions.count > 2 && normals.count === positions.count && indices.count >= 3 && indices.count % 3 === 0);
  assert.ok(positions.max.every((value, i) => Number.isFinite(value) && value >= positions.min[i]));
  const view = gltf.bufferViews[indices.bufferView];
  for (let i = 0; i < indices.count; i++) {
    const offset = jsonEnd + 8 + view.byteOffset + i * (indices.componentType === 5123 ? 2 : 4);
    const index = indices.componentType === 5123 ? glb.readUInt16LE(offset) : glb.readUInt32LE(offset);
    assert.ok(index < positions.count, asset.file);
  }
}
console.log('Verified ' + models.length + ' entries and ' + used.size + ' GLB assets.');
