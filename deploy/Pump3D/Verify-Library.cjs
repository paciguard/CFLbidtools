const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { hash } = require('./Build-Pilot.cjs');
const { shaftDimension, matchesShaft } = require('./BareShaftDimensions.cjs');

const folder = process.argv[2] ?? 'wwwroot/pump-models';
const { schema, units, assets, models, originalMatches = [] } = JSON.parse(fs.readFileSync(path.join(folder, 'catalog.json'), 'utf8'));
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
  const outline = model.baseplateComparison?.swap?.outline;
  if (outline) {
    ids.clear();
    const { removedSupport, importedSupport } = outline.bearingSupport;
    assert.equal(inspect(outline.nodes), model.count - removedSupport.length + importedSupport.length);
  }
  if (['part', 'inventory-part'].includes(model.kind)) {
    assert.equal(model.count, 1);
    if (model.kind === 'part') {
      assert.match(model.bomCell, /^[A-Z]{1,2}\d+$/);
      assert.match(model.drawing, /^\d+$/);
    }
    assert.equal(assets[model.nodes[0].asset].sha256, model.sourceSha256);
  } else assert.match(model.assemblySha256, /^[0-9a-f]{64}$/);
  if (model.editionBasis) {
    assert.equal(model.kind, 'pump');
    assert.ok(Number.isInteger(model.editionBasis.bomRow));
    if (model.series === 'ZA') {
      assert.equal(model.apiEdition, 7);
      assert.equal(model.editionBasis.bearing, model.bearingFrame);
    } else {
      assert.equal(model.series, 'ZF');
      assert.equal(model.apiEdition, 10);
      assert.ok(Number.isInteger(model.editionBasis.casingCoverChainRow));
      assert.match(model.bearingFrame, /^NEP/);
    }
  }
  if (model.scope === 'unit') {
    assert.equal(model.kind, 'subassembly');
    assert.ok(model.source.startsWith('ORE\\') && model.standardPlan && model.projectCooling);
    assert.ok(model.nodes.some(node => /Baseplate/i.test(node.name)));
    const nodes = model.nodes.flatMap(function descend(node) {
      return [node, ...(node.children ?? []).flatMap(descend)];
    });
    assert.equal(nodes.filter(node => node.asset && /^管段/.test(node.name)).length, 4);
    assert.ok(nodes.some(node => node.asset && /Exchanger_WDK9045/.test(node.name)));
    if (model.id === 'ore-unit-za100-2200-23-m') {
      assert.deepEqual(model.missing, ['impeller']);
      const plates = nodes.filter(node => node.asset && /^电机支撑板[123]:/.test(node.name));
      assert.equal(plates.length, 6);
      assert.equal(model.archivedOmissions.filter(item => item.reason === 'construction-surface').length, 2);
      const deck = nodes.find(node => node.asset && /^集液板:/.test(node.name));
      assert.deepEqual(assets[deck.asset].finishedDeck.grout, { count: 12, deckCutDiameterMm: 77 });
      assert.deepEqual(assets[deck.asset].finishedDeck.vent, { count: 24, deckCutDiameterMm: 15 });
    }
  }
  if (model.scope === 'wet-end') {
    assert.equal(model.kind, 'subassembly');
    assert.equal(model.count, 2);
    assert.ok(model.missing.includes('bearing'));
    if (model.fitBasis) {
      assert.ok(Number.isFinite(model.fitBasis.overlap) && model.fitBasis.overlap <= 0.01);
      assert.match(model.fitBasis.verifiedPlacement, /^[a-f0-9]{64}$/);
      assert.equal(model.source.endsWith('.iam'), model.fitBasis.nativeFileVerified);
    }
  }
  if (model.scope === 'bare-shaft') {
    assert.equal(model.kind, 'subassembly');
    assert.equal(model.missing.length, 0);
    assert.ok(Number.isFinite(model.checkBasis.overlap) && model.checkBasis.overlap <= 0.01);
    const expected = shaftDimension(model.series, model.apiEdition, model.bearingFrame, model.checkBasis.worksheet.values);
    assert.ok(matchesShaft(expected, model.checkBasis.f));
    assert.deepEqual(model.checkBasis.shaftDimension, expected);
    assert.equal(model.nodes[2].name, model.bearingFrame);
  }
  if (model.fitBasis?.registerFit) {
    const { diameterMm, engagementMm, axialOffsetMm, basis } = model.fitBasis.registerFit;
    assert.equal(basis, 'workbook-shaft-datum');
    assert.ok([diameterMm, engagementMm, axialOffsetMm].every(Number.isFinite));
    assert.ok(diameterMm > 0 && engagementMm > 0.02 && axialOffsetMm > 0.02 && axialOffsetMm <= 3.02);
    assert.ok(Number.isFinite(model.fitBasis.overlap) && model.fitBasis.overlap <= 0.01);
  }
  if ((model.kind ?? 'pump') !== 'pump') assert.ok(!model.selection, 'standalone preview must not be offered as a complete pump');
}
const lookup = new Map(models.map(m => [m.id, m]));
for (const baseplate of models.filter(model => model.scope === 'baseplate')) {
  assert.match(baseplate.workbook.sha256, /^[a-f0-9]{64}$/);
  const entry = baseplate.baseplateComparison;
  assert.equal(lookup.get(entry.target)?.scope, 'unit');
  assert.notEqual(entry.worksheet.bearingSize, entry.targetMount.bearingSize);
  assert.notEqual(entry.worksheet.shaftHeightMm, entry.targetMount.shaftHeightMm);
  assert(baseplate.nodes.every(node => assets[node.asset].sha256 === baseplate.assemblySha256));
  if (entry.nominalMatch) {
    assert.equal(entry.drawingNumber, '3-071 2037G');
    assert.equal(baseplate.count, 84);
    assert.deepEqual(baseplate.unresolvedOccurrences, []);
    const matching = (pattern, configuration) => baseplate.nodes.filter(node =>
      pattern.test(node.name) && configuration.test(assets[node.asset].configuration)).length;
    assert.equal(matching(/泵体座板/, /^100-2200$/), 2);
    assert.equal(matching(/电机座板/, /-200$/), 2);
    const unit = lookup.get(entry.target);
    const swap = entry.swap;
    assert.equal(swap.unitSha256, unit.assemblySha256);
    const original = unit.nodes.find(node => node.id === swap.node);
    assert.match(original.name, /Baseplate/i);
    assert.equal(original.sha256, swap.baseplateSha256);

    function transformedBounds(parts, parent) {
      assert(parts.length);
      const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
      const apply = (t, point) => [0, 4, 8].map(i =>
        t[i] * point[0] + t[i + 1] * point[1] + t[i + 2] * point[2] + t[i + 3]);
      for (const node of parts) {
        const mesh = fs.readFileSync(path.join(folder, 'parts', assets[node.asset].file));
        const bounds = JSON.parse(mesh.toString('utf8', 20, 20 + mesh.readUInt32LE(12))).accessors[0];
        for (const x of [bounds.min[0], bounds.max[0]]) for (const y of [bounds.min[1], bounds.max[1]])
          for (const z of [bounds.min[2], bounds.max[2]]) {
            const point = apply(parent, apply(node.transform, [x, y, z]));
            point.forEach((value, i) => {
              min[i] = Math.min(min[i], value);
              max[i] = Math.max(max[i], value);
            });
          }
      }
      return { min, max };
    }
    function padDatum(pads, parent) {
      assert.equal(pads.length, 2);
      const { min, max } = transformedBounds(pads, parent);
      return [(min[0] + max[0]) / 2, max[1], (min[2] + max[2]) / 2];
    }
    const mounted = padDatum(baseplate.nodes.filter(node => /^泵体座板-/.test(node.name)), swap.transform);
    const saved = padDatum(original.children.filter(node => /^泵侧底脚板:/.test(node.name)), original.transform);
    assert(mounted.every((value, i) => Math.abs(value - saved[i]) < 0.001), 'Baseplate pump pad datum does not align');

    const { outline } = swap;
    assert.match(outline.sha256, /^[a-f0-9]{64}$/);
    assert.deepEqual(outline.cells, { length: 'GA!D9', width: 'GA!D15', channelHeight: 'GA!D20' });
    assert.deepEqual(outline.dimensionsMm, { length: 2100, width: 1065, channelHeight: 140 });
    const rails = outline.nodes.filter(node => outline.railIds.includes(node.id));
    assert.equal(rails.length, 2);
    const { min, max } = transformedBounds(rails, swap.transform);
    const mm = max.map((value, i) => Math.round((value - min[i]) * 1000));
    assert.deepEqual(mm, [1065, 140, 2100], 'Visual frame must match the three Inventor GA dimensions');
    const ends = ({ min, max }) => [min[2], max[2]].map(value => Math.round(value * 1000) || 0);
    for (const rail of rails) assert.deepEqual(ends(transformedBounds([rail], swap.transform)), [-2100, 0], rail.name);
    const mounts = /^(泵体座板|电机支撑组件|轴承架支脚|立板[1-467]|顶丝座板|灌浆孔|排液接头)\D/;
    const byId = new Map(outline.nodes.map(node => [node.id, node]));
    assert.deepEqual(outline.endChannelIds, ['sw-frame-front', 'sw-028']);
    // Sample along the channel depth to distinguish the two long flanges from the thinner web.
    function channelSection(node, uMm, vMm, axis = 0) {
      const mesh = fs.readFileSync(path.join(folder, 'parts', assets[node.asset].file));
      const end = 20 + mesh.readUInt32LE(12);
      const doc = JSON.parse(mesh.toString('utf8', 20, end));
      const [positions, , indices] = doc.accessors;
      const offset = accessor => end + 8 + doc.bufferViews[accessor.bufferView].byteOffset;
      const short = indices.componentType === 5123;
      const depths = new Set();
      for (let i = 0; i < indices.count; i += 3) {
        const triangle = [i, i + 1, i + 2].map(j => {
          const index = short ? mesh.readUInt16LE(offset(indices) + j * 2) : mesh.readUInt32LE(offset(indices) + j * 4);
          return [0, 4, 8].map(k => mesh.readFloatLE(offset(positions) + index * 12 + k) * 1000);
        });
        const u = (axis + 1) % 3, v = (axis + 2) % 3;
        const [a, b, c] = triangle;
        const du = uMm - a[u], dv = vMm - a[v];
        const area = (b[u] - a[u]) * (c[v] - a[v]) - (b[v] - a[v]) * (c[u] - a[u]);
        if (Math.abs(area) < 1e-7) continue;
        const bWeight = (du * (c[v] - a[v]) - dv * (c[u] - a[u])) / area;
        const cWeight = ((b[u] - a[u]) * dv - (b[v] - a[v]) * du) / area;
        const aWeight = 1 - bWeight - cWeight;
        if (Math.min(aWeight, bWeight, cWeight) >= -1e-7) {
          depths.add(Math.round(aWeight * a[axis] + bWeight * b[axis] + cWeight * c[axis]));
        }
      }
      return [...depths].sort((a, b) => a - b);
    }
    for (const [index, id] of outline.endChannelIds.entries()) {
      const node = byId.get(id);
      const bounds = transformedBounds([node], swap.transform);
      assert.deepEqual(bounds.max.map((value, i) => Math.round((value - bounds.min[i]) * 1000)), [945, 140, 60]);
      assert.deepEqual(ends(bounds), index === 0 ? [-60, 0] : [-2100, -2040]);
      assert.deepEqual(channelSection(node, 70, 200), index === 0 ? [-190, -182] : [1902, 1910]);
      for (const y of [4, 136]) assert.deepEqual(channelSection(node, y, 200),
        index === 0 ? [-190, -130] : [1850, 1910]);
    }
    const frontChannel = byId.get(outline.endChannelIds[0]);
    const { innerWall, members, tray, drain } = outline.frontTray;
    assert.equal(innerWall, 'sw-037');
    assert(!byId.has(innerWall), 'The old internal bulkhead must be removed');
    assert.deepEqual(members, ['sw-008', 'sw-062', 'sw-052']);
    assert.equal(tray, 'sw-052');
    assert.equal(drain, 'sw-036');
    for (const id of members) {
      const native = baseplate.nodes.find(node => node.id === id);
      const added = byId.get(id);
      assert.equal(assets[added.asset].outline.sourceAsset, native.asset);
      const old = transformedBounds([native], swap.transform);
      const extended = transformedBounds([added], swap.transform);
      assert.equal(Math.round(extended.max[2] * 1000), -8, added.name + ': must meet the inner face of the front web');
      assert(Math.abs(extended.min[2] - old.min[2]) < 1e-8, added.name + ': rear mating point moved');
      assert.deepEqual(channelSection(added, -180, 70, 2), id === tray ? [] :
        channelSection(native, 25, 70, 2), added.name + ': native channel web must reach the front');
    }
    for (const z of [-120, 120]) for (const y of [4, 136]) {
      assert.deepEqual(channelSection(frontChannel, y, z), [-190, -182], 'Front flange must clear the extended channel');
    }
    const nativeDrain = baseplate.nodes.find(node => node.id === drain);
    const fitted = byId.get(drain);
    assert.equal(fitted.asset, nativeDrain.asset);
    const drainBounds = transformedBounds([fitted], swap.transform);
    const trayBounds = transformedBounds([byId.get(tray)], swap.transform);
    assert.equal(Math.round(drainBounds.min[2] * 1000), 0, 'Drain seats at the front web');
    assert.equal(Math.round(drainBounds.max[2] * 1000), 50, 'Drain outlet must project out of the frame');
    for (const station of [-9, -100]) {
      const [topMm, bottomMm] = channelSection(byId.get(tray), 0, station, 1);
      assert(Number.isFinite(topMm) && bottomMm - topMm === 3, 'Tray keeps its sheet thickness');
    }
    assert.equal(Math.round(trayBounds.min[1] * 1000), 61, 'Tray still slopes toward the new front edge');
    const centerY = 120 - (drainBounds.min[1] + drainBounds.max[1]) * 500;
    assert.deepEqual(channelSection(frontChannel, centerY, 0), [], 'Front drain opening must follow the relocated fitting');
    for (const rail of rails) {
      const nativeRail = baseplate.nodes.find(node => node.id === rail.id);
      for (const [atEnd, atBody] of [[-189.5, 61], [1909.5, 1779]]) {
        for (const y of [4, 70, 136]) {
          const section = channelSection(rail, atEnd, y, 2);
          const native = channelSection(nativeRail, atBody, y, 2);
          assert.deepEqual(section, native, rail.name + ': native U-section must reach both ends');
          assert.equal(section.length, 2);
          assert(section[1] - section[0] >= (y === 70 ? 7 : 55),
            rail.name + ': full upper and lower flanges required');
        }
      }
    }
    const fixed = baseplate.nodes.filter(node => mounts.test(node.name));
    assert(fixed.length >= 28);
    const { removedSupport, importedSupport, plateThicknessCell, webThicknessCell } = outline.bearingSupport;
    assert.deepEqual(removedSupport, ['sw-009', 'sw-026', 'sw-027', 'sw-030']);
    assert.equal(plateThicknessCell, 'inventor-fx!B44');
    assert.equal(webThicknessCell, 'inventor-fx!B42');
    for (const node of fixed) {
      if (removedSupport.includes(node.id)) assert(!byId.has(node.id), 'Overlapping MZA support left in the preview');
      else if (node.id !== drain) assert.deepEqual(byId.get(node.id), node, 'Internal placement or mesh changed: ' + node.name);
    }
    const support = importedSupport.map(id => byId.get(id));
    assert.deepEqual(support.map(node => node.originalOccurrence), ['7.12', '7.13', '7.14']);
    for (const node of support) {
      const archived = original.children.find(child => child.id === node.originalOccurrence);
      assert.equal(node.asset, archived.asset);
      const composed = node.transform.map((_, i) => [0, 1, 2, 3].reduce((sum, k) =>
        sum + swap.transform[(i & 12) + k] * node.transform[4 * k + (i & 3)], 0));
      assert(composed.every((value, i) => Math.abs(value - [0, 1, 2, 3].reduce((sum, k) =>
        sum + original.transform[(i & 12) + k] * archived.transform[4 * k + (i & 3)], 0)) < 1e-9),
        'Bearing support must have the original Inventor placement');
    }
    const pad = transformedBounds([support[0]], swap.transform);
    const dimensions = ({ min, max }) => max.map((value, i) => Math.round((value - min[i]) * 1000));
    assert.deepEqual(dimensions(pad), [80, 25, 80]);
    const foot = unit.nodes.find(node => node.id === '8');
    const footBounds = transformedBounds([foot], [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1]);
    assert.equal(Math.round(pad.max[1] * 1000), 240);
    assert(Math.abs(footBounds.min[1] - pad.max[1]) < 1e-6, 'Bearing-foot seating plane');
    for (const axis of [0, 2]) assert(footBounds.min[axis] > pad.min[axis] && footBounds.max[axis] < pad.max[axis]);
    for (const web of support.slice(1)) {
      const bounds = transformedBounds([web], swap.transform);
      assert.equal(dimensions(bounds)[0], 15);
      assert(Math.abs(pad.min[1] - bounds.max[1]) < 1e-6, 'Web meets top plate');
    }
    for (const node of outline.nodes.filter(node => assets[node.asset].outline)) {
      const provenance = assets[node.asset].outline;
      assert.equal(provenance.workbookSha256, outline.sha256);
      assert(baseplate.nodes.some(source => source.asset === provenance.sourceAsset));
    }
  } else {
    assert(!entry.swap, 'Unmatched reference must not be offered as a unit baseplate');
  }
}
const editions = { ZA: [7], ZE: [8, 10], ZF: [10] };
assert.equal(new Set(originalMatches.map(m => m.model + ':' + m.edition)).size, originalMatches.length);
for (const match of originalMatches) {
  assert.ok(editions[match.series].includes(match.edition));
  const [dn, impeller] = match.size.split('-');
  assert.equal(match.model, match.series + dn + '-' + match.frame + impeller);
  if (match.dimensions) assert.ok(match.dimensions.row > 0 && Object.values(match.dimensions.values).every(n => Number.isFinite(n) && n > 0));
  assert.ok(match.rows.length);
  for (const row of match.rows) {
    for (const item of [...(row.wetEnds ?? []), ...(row.bareShaft ?? [])]) {
      const assembly = lookup.get(item.preview);
      assert.equal(assembly.model, match.model);
      assert.equal(assembly.apiEdition, match.edition);
      assert.equal(assembly.fitBasis.worksheet.row, match.dimensions.row);
      assert.ok(row.parts.some(p => p.column === 'B' && p.drawing === assembly.casingDrawing));
      assert.ok(row.parts.some(p => p.column !== 'B' && p.drawing === assembly.coverDrawing));
    }
    for (const item of row.bareShaft ?? []) {
      const assembly = lookup.get(item.preview);
      const wetEnd = lookup.get(assembly.checkBasis.wetEnd);
      assert.equal(wetEnd.scope, 'wet-end');
      assert.deepEqual(assembly.nodes.slice(0, 2), wetEnd.nodes);
      assert.deepEqual(assembly.fitBasis, wetEnd.fitBasis);
    }
    for (const part of row.parts) {
      assert.match(part.drawing, /^\d{10}$/);
      if (!part.preview) continue;
      const preview = lookup.get(part.preview);
      assert.equal(preview.model, match.model);
      assert.equal(preview.apiEdition, match.edition);
      assert.equal(preview.bomCell, part.column + row.line);
      assert.equal(preview.drawing, part.drawing);
      assert.ok(preview.source.startsWith('Pumps0\\Z\\'));
      assert.equal(assets[part.asset][part.member ? 'factorySha256' : 'sha256'], part.revision);
    }
  }
}
assert.equal(used.size, Object.keys(assets).length);
for (const asset of Object.values(assets)) {
  assert.match(asset.sha256, /^[0-9a-f]{64}$/);
  if (asset.nativeKind) {
    assert.equal(asset.nativeKind, 'calculated-solid');
    assert.ok(asset.factoryMember && asset.source.startsWith('Pumps0\\Z\\'));
  }
  if (asset.factoryMember) {
    assert.match(asset.factorySha256, /^[0-9a-f]{64}$/);
    assert.ok(asset.factoryMember.name && asset.factoryMember.file.endsWith('.ipt') && asset.factoryMember.tableRow > 1);
  }
  assert.match(asset.file, /^(?:part-[0-9a-f]{12}|ore-part-[0-9a-f]{16})-[0-9a-f]{12}\.glb$/);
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
