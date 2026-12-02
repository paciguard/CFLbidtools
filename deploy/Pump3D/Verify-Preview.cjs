const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const modules = process.env.CFL_BROWSER_MODULES;
const { chromium, devices } = require(path.join(modules, 'playwright'));
const { PNG } = require(path.join(modules, 'pngjs'));
const [base = 'http://127.0.0.1:5221', output = 'artifacts/pump-3d'] = process.argv.slice(2);
fs.mkdirSync(output, { recursive: true });

async function pixels(canvas) {
  // A foreground-pixel mask excludes the pale viewer background and floor grid.
  const screenshot = await canvas.screenshot();
  const { width, height, data } = PNG.sync.read(screenshot);
  let count = 0, minX = width, maxX = -1, minY = height, maxY = -1;
  for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) {
    const i = (y * width + x) * 4;
    if (data[i] < 159 && data[i + 1] < 191 && data[i + 2] < 195) {
      count++;
      minX = Math.min(x, minX);
      maxX = Math.max(x, maxX);
      minY = Math.min(y, minY);
      maxY = Math.max(y, maxY);
    }
  }
  return { width, height, count, minX, maxX, minY, maxY, hash: createHash('sha256').update(data).digest('hex') };
}
function assertFramed(image) {
  assert.ok(image.count > image.width * image.height * 0.025, JSON.stringify(image));
  assert.ok(image.minX > 1 && image.maxX < image.width - 2, JSON.stringify(image));
  assert.ok(image.minY > 1 && image.maxY < image.height - 2, JSON.stringify(image));
}

(async () => {
  const browser = await chromium.launch({ channel: 'msedge', args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  try {
    const faults = [];
    const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
    page.on('pageerror', error => faults.push(error.message));
    await page.goto(base + '/#models');
    await page.locator('#models[data-active-model]').waitFor();
    const catalog = await (await page.request.get(base + '/pump-models/catalog.json')).json();
    const { models, assets, originalMatches = [] } = catalog;
    const expectedEditions = { ZA: ['7'], ZE: ['8', '10'], ZF: ['10'] };
    async function verifyOriginalMatch(tab, suffix) {
      const match = originalMatches.find(row => row.model === 'ZF150-4560' && row.edition === 10);
      assert.ok(match?.dimensions);
      const bom = match.rows.find(row => row.parts.some(p => p.drawing === '0204650860' && p.preview));
      assert.ok(bom, 'Exact original ZF cover');
      await tab.locator('#model-scope').selectOption('match');
      await tab.locator('#model-family').selectOption('ZF');
      await tab.locator('#model-edition').selectOption('10');
      await tab.locator('#model-pump').selectOption('ZF150-4560');
      await tab.locator('#model-config').selectOption('match-ZF150-4560-10-' + bom.line);
      await tab.locator('#model-matches').waitFor({ state: 'visible' });
      assert.match(await tab.locator('#model-match-title').textContent(), /ZF150-4560.*API 10.*LK4/);
      assert.match(await tab.locator('#model-match-bom').textContent(), /74/);
      assert.equal(await tab.evaluate(() => document.documentElement.scrollWidth), await tab.evaluate(() => innerWidth));
      await tab.screenshot({ path: path.join(output, 'ZF150-4560-matched-parts-' + suffix + '.png'), fullPage: true });
      await tab.getByRole('button', { name: /0204650860/ }).click();
      await tab.locator('#models[data-active-model="' + bom.parts.find(p => p.drawing === '0204650860').preview + '"]').waitFor();
      await tab.locator('#model-back-match').click();
      await tab.locator('#models[data-active-model="match-ZF150-4560-10-' + bom.line + '"]').waitFor();
    }
    async function choosePumpItem(item) {
      const edition = String(item.apiEdition ?? '');
      const standard = expectedEditions[item.series].includes(edition);
      await page.locator('#model-scope').selectOption(standard ? (item.kind === 'part' ? 'parts' : 'pump') : 'archive');
      await page.locator('#model-family').selectOption(item.series);
      if (standard) await page.locator('#model-edition').selectOption(edition);
      await page.locator('#model-pump').selectOption(item.model);
      await page.locator('#model-config').selectOption(item.id);
      await page.locator('#models[data-active-model="' + item.id + '"]').waitFor();
    }
    const model = models.find(model => model.id.startsWith('ze100-2250-api8'));
    function leafCount(nodes) { return nodes.reduce((sum, node) => sum + (node.asset ? 1 : leafCount(node.children)), 0); }
    assert.equal(leafCount(model.nodes), 22);
    const pilotParts = new Set();
    function collectPilot(nodes) { nodes.forEach(node => node.asset ? pilotParts.add(node.asset) : collectPilot(node.children)); }
    collectPilot(model.nodes);
    assert.equal(pilotParts.size, 18);
    for (const id of pilotParts) {
      const asset = assets[id];
      const response = await page.request.get(base + '/pump-models/parts/' + asset.file);
      assert.equal(response.headers()['content-type'], 'model/gltf-binary');
      const body = await response.body();
      assert.equal(body.toString('ascii', 0, 4), 'glTF');
      assert.equal(body.readUInt32LE(8), body.length);
      assert.ok(asset.file.endsWith(createHash('sha256').update(body).digest('hex').slice(0, 12) + '.glb'));
    }
    assert.equal((await page.locator('#model-part-count').textContent()).trim(), '22 件');
    assert.match(await page.locator('#model-footnote').textContent(), /叶轮/);
    const canvas = page.locator('#model-canvas');
    const assembled = await pixels(canvas);
    assertFramed(assembled);
    await page.screenshot({ path: path.join(output, 'pump-3d-desktop.png') });
    const rect = await canvas.boundingBox();
    await page.mouse.move(rect.x + rect.width / 2, rect.y + rect.height / 2);
    await page.mouse.down();
    await page.mouse.move(rect.x + rect.width / 2 + 135, rect.y + rect.height / 2 + 35, { steps: 15 });
    await page.mouse.up();
    assert.notEqual((await pixels(canvas)).hash, assembled.hash, 'rotation changes the camera');
    await page.locator('#model-fit').click();
    const reset = await pixels(canvas);
    assert.equal(reset.hash, assembled.hash, 'reset restores the original view');
    await page.locator('#model-explode').fill('100');
    const exploded = await pixels(canvas);
    assertFramed(exploded);
    assert.notEqual(exploded.hash, assembled.hash, 'exploded view moves components');
    await page.screenshot({ path: path.join(output, 'pump-3d-exploded.png') });
    await page.locator('#model-explode').fill('0');
    await page.locator('#model-fit').click();
    assert.equal((await pixels(canvas)).hash, reset.hash, 'restoring the assembly restores exact placements');
    await page.getByRole('checkbox', { name: '显示 泵体 0104099297' }).uncheck();
    assert.notEqual((await pixels(canvas)).hash, reset.hash, 'part visibility changes the canvas');
    await page.locator('#model-show-all').click();
    assert.equal((await pixels(canvas)).hash, reset.hash);
    await page.getByRole('button', { name: /^泵体 0104099297$/ }).click();
    assert.match(await page.locator('#model-part-source').textContent(), /0104099297/);
    await page.locator('#open-version-log').click();
    await page.locator('#version-notes').getByText(/Added the Three.js pump assembly previewer/).waitFor();
    await page.getByRole('button', { name: '关闭' }).click();

    const matching = await page.evaluate(async models => {
      const { matchingModel } = await import('/pump-model-link.js');
      return [
        matchingModel(models, { family: 'Z', size: '100-250', xSubtype: 'XE' })?.id,
        matchingModel(models, { family: 'Z', size: '100-250', xSubtype: 'XA' })?.id,
        matchingModel(models, { family: 'Z', size: '100-200', xSubtype: 'XE' })?.id
      ];
    }, catalog.models);
    assert.deepEqual(matching, [model.id, undefined, undefined]);
    await page.locator('[data-view="pumps"]').click();
    await page.locator('[name="flow"]').fill('125');
    await page.locator('[name="head"]').fill('70');
    await page.locator('#duty-form [name="family"]').selectOption('X');
    await page.locator('[name="xSubtype"]').selectOption('XE');
    await page.locator('#search-pumps').click();
    await page.locator('#results tr').filter({ hasText: 'XE 80-250' }).click();
    assert.equal(await page.locator('#open-pump-model').isVisible(), false);
    await page.locator('#results tr').filter({ hasText: 'XE 100-250' }).click();
    await page.locator('#open-pump-model').click();
    await page.locator('#model-selection-context').waitFor();
    assert.match(await page.locator('#model-selection-context').textContent(), /对应 XE 100-250/);
    for (const scope of ['parts', 'bearing', 'drain']) {
      const available = models.filter(item => scope === 'parts' ? item.kind === 'part' : item.scope === scope);
      if (models.length === 1) break;
      assert.ok(available.length > 0, scope);
      await page.locator('#model-scope').selectOption(scope);
      const first = await page.locator('#model-config').inputValue();
      const item = available.find(item => item.id === first);
      assert.ok(item, 'configuration comes from the selected category');
      await page.locator('#models[data-active-model="' + item.id + '"]').waitFor();
      assertFramed(await pixels(canvas));
      assert.equal((await page.locator('#model-part-count').textContent()).trim(), item.count + ' 件');
      if (item.kind === 'part') {
        assert.match(await page.locator('#model-footnote').textContent(), /非整泵装配/);
        assert.equal(await page.locator('#model-drawing').textContent(), item.drawing);
        assert.equal(await page.locator('#model-explode').isDisabled(), true);
      } else {
        assert.match(await page.locator('#model-footnote').textContent(), /独立组件/);
        assert.equal(await page.locator('#model-explode').isDisabled(), false);
      }
    }
    if (models.length > 1) await page.screenshot({ path: path.join(output, 'pump-3d-library.png') });
    const newAssemblies = models.filter(item => item.id.startsWith('pump-native-'));
    if (newAssemblies.length) {
      for (const scope of ['parts', 'pump']) {
        await page.locator('#model-scope').selectOption(scope);
        for (const [series, editions] of Object.entries(expectedEditions)) {
          await page.locator('#model-family').selectOption(series);
          assert.deepEqual(await page.locator('#model-edition option').evaluateAll(options => options.map(option => option.value)), editions);
        }
      }
      if (!models.some(item => item.kind === 'pump' && item.series === 'ZF' && item.apiEdition === 10)) {
        assert.equal(await page.locator('#model-pump').isDisabled(), true);
        assert.equal(await page.locator('#model-config').isDisabled(), true);
        assert.equal(await page.locator('#models').getAttribute('data-active-model'), null);
        assert.match(await page.locator('#model-status').textContent(), /暂无.*整泵装配/);
      }
      const legacyZfPart = models.find(item => item.kind === 'part' && item.series === 'ZF' && item.apiEdition === 7);
      if (legacyZfPart) {
        await choosePumpItem(legacyZfPart);
        assert.equal(await page.locator('#model-scope').inputValue(), 'archive');
        assert.equal(await page.locator('#model-edition-field').isHidden(), true);
        assert.equal(await page.locator('#model-drawing').textContent(), legacyZfPart.drawing);
      }
      const added = models.filter(item => (item.kind === 'pump' && item.source?.includes('OldVersions')) ||
        item.id === 'pump-step-ze80-2315-api8');
      for (const name of ['ZA100-3500', 'ZEG50-2250', 'ZE25-2200', 'ZF150-3400', 'ZF80-2250', ...added.map(item => item.model)]) {
        const item = models.find(model => model.kind === 'pump' && model.model === name);
        assert.ok(item, name + ' has an assembly preview');
        await choosePumpItem(item);
        assertFramed(await pixels(canvas));
        assert.ok((await page.locator('#model-bearing-frame').textContent()).startsWith(item.bearingFrame));
        assert.equal(await page.locator('#model-cover-drawing').textContent(), item.coverDrawing);
        const edition = item.apiEdition ? '第 ' + item.apiEdition + ' 版' : '未标注';
        assert.equal(await page.locator('#model-api-edition').textContent(),
          edition + (item.editionBasis?.casingCoverChainRow ? '（泵体/泵盖）' : ''));
        if (item.unresolvedOccurrences?.length) assert.match(await page.locator('#model-source-remark').textContent(), /未找到/);
        if (name === 'ZEG50-2250' || name === 'ZF150-3400' || added.includes(item))
          await page.screenshot({ path: path.join(output, name + '.png') });
      }
      for (const edition of [8, 10]) {
        await page.locator('#model-scope').selectOption('parts');
        await page.locator('#model-family').selectOption('ZE');
        await page.locator('#model-edition').selectOption(String(edition));
        const options = await page.locator('#model-config option').evaluateAll(options => options.map(option => option.value));
        assert.ok(options.length);
        for (const id of options) {
          const entry = models.find(model => model.id === id);
          assert.equal(entry.apiEdition, edition);
          assert.equal(entry.series, 'ZE');
        }
      }
      await page.locator('#model-edition').selectOption('8');
      await page.locator('#model-pump').selectOption('ZE150-3500');
      assert.equal(await page.locator('#model-pump option:checked').textContent(), '150-3500');
      const qsl = page.locator('#model-bearing option[value="QSL"]');
      assert.equal(await qsl.evaluate(option => option.disabled), true);
      assert.match(await qsl.textContent(), /水套冷却.*暂无模型/);
      for (const [code, meaning] of [['QWL', '无风扇'], ['QFL', '风扇冷却']]) {
        await page.locator('#model-bearing').selectOption(code);
        const frame = models.find(item => item.scope === 'bearing' && item.model === 'Z8-LK3-' + code);
        await page.locator('#models[data-active-model="' + frame.id + '"]').waitFor();
        assert.match(await page.locator('#model-config option:checked').textContent(), new RegExp(meaning));
        assert.match(await page.locator('#model-footnote').textContent(), /独立组件/);
        assertFramed(await pixels(canvas));
      }
      await page.screenshot({ path: path.join(output, 'ZE8-150-3500-bearing.png') });
      await page.locator('#model-bearing').selectOption('');
      const casing = models.find(item => item.kind === 'part' && item.model === 'ZE150-3500' && item.apiEdition === 8);
      await page.locator('#models[data-active-model="' + casing.id + '"]').waitFor();
      await page.locator('#model-scope').selectOption('bearing');
      await page.locator('#model-pump').selectOption('Z7-LK2');
      const waterCooled = await page.locator('#model-config option').filter({ hasText: 'QSL' }).allTextContents();
      assert.ok(waterCooled.length && waterCooled.every(label => /水套冷却/.test(label)));
      const archivedFrame = models.find(item => item.id === 'bearing-zf25-2200-api10-archive');
      if (archivedFrame) {
        assert.equal(archivedFrame.kind, 'subassembly');
        await page.locator('#model-scope').selectOption('bearing');
        await page.locator('#model-pump').selectOption('ZF25-2200');
        await page.locator('#models[data-active-model="' + archivedFrame.id + '"]').waitFor();
        assert.match(await page.locator('#model-footnote').textContent(), /独立组件/);
        assert.match(await page.locator('#model-source-remark').textContent(), /放置相同/);
        assertFramed(await pixels(canvas));
      }
    }
    const wetEnd = models.find(item => item.id === 'wet-end-ze150-3500-api8');
    if (wetEnd) {
      await page.locator('#model-scope').selectOption('wet-end');
      await page.locator('#model-pump').selectOption(wetEnd.model);
      await page.locator('#models[data-active-model="' + wetEnd.id + '"]').waitFor();
      assert.match(await page.locator('#model-source-remark').textContent(), /轴承架未装配/);
      assert.match(await page.locator('#model-part-count').textContent(), /^2 件$/);
      assertFramed(await pixels(canvas));
      await page.screenshot({ path: path.join(output, 'ZE8-150-3500-casing-cover.png') });
    }
    assert.deepEqual(faults, []);

    const refs = await (await page.request.get(base + '/pump-models/dimension-references.json')).json();
    assert.equal(refs.units, 'mm');
    const allPumps = models.filter(item => item.kind === 'pump');
    const links = await page.evaluate(async pumps => {
      const { matchingModel } = await import('/pump-model-link.js');
      return pumps.map(pump => {
        const duty = { family: 'X', size: pump.size, xSubtype: 'X' + pump.series.at(-1) };
        return [matchingModel(pumps, duty)?.series, matchingModel(pumps, { ...duty, xSubtype: 'XZX' })?.series];
      });
    }, allPumps);
    assert.deepEqual(links, allPumps.map(item => [item.series, undefined]));
    for (const item of allPumps) {
      const reference = refs.references[item.id];
      assert.ok(reference, 'Each saved assembly has a dimension review record');
      assert.equal(reference.bearingFrame, item.bearingFrame);
      assert.equal(reference.apiEdition, item.apiEdition ?? null);
      await choosePumpItem(item);
      const dimensions = page.locator('#model-dimensions');
      await dimensions.waitFor();
      if (await dimensions.evaluate(element => !element.open)) await dimensions.locator('summary').click();
      const values = page.locator('#model-dimension-values dd');
      if (!reference.key) {
        assert.equal(await values.count(), 0);
        assert.match(await page.locator('#model-dimension-note').textContent(), /未匹配轴承架/);
      } else {
        assert.equal(await values.count(), reference.values.length);
        assert.match(await values.first().textContent(), / mm$/);
        assert.match(await page.locator('#model-dimension-source').textContent(), new RegExp('第 ' + reference.rows[0] + ' 行'));
      }
    }
    await page.screenshot({ path: path.join(output, 'pump-3d-dimensions.png') });
    assert.deepEqual(faults, []);

    const regenerated = models.filter(item => item.factoryMember);
    if (regenerated.length) {
      for (const series of new Set(regenerated.map(item => item.series))) {
        const item = regenerated.find(model => model.series === series);
        await choosePumpItem(item);
        assert.match(await page.locator('#model-source-remark').textContent(), /Inventor iPart/);
        assert.equal(await page.locator('#model-dimensions').isHidden(), true);
        assertFramed(await pixels(canvas));
      }
      await page.screenshot({ path: path.join(output, 'pump-3d-regenerated-part.png') });
    }

    assert.equal(await page.locator('#model-scope option[value^="layout-"]').count(), 0);
    for (const asset of ['/pump-layout.js', '/pump-models/layouts.json']) {
      assert.equal((await page.request.get(base + asset)).status(), 404);
    }

    const mobile = await browser.newPage({ ...devices['Pixel 7'] });
    await mobile.goto(base + '/#models');
    await mobile.locator('#models[data-active-model]').waitFor();
    const mobilePixels = await pixels(mobile.locator('#model-canvas'));
    assertFramed(mobilePixels);
    assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth), await mobile.evaluate(() => innerWidth));
    await mobile.screenshot({ path: path.join(output, 'pump-3d-mobile.png'), fullPage: true });
    const mobileRect = await mobile.locator('#model-canvas').boundingBox();
    const touch = await mobile.context().newCDPSession(mobile);
    const point = { x: mobileRect.x + mobileRect.width / 2, y: mobileRect.y + mobileRect.height / 2 };
    await touch.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [point] });
    await touch.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: point.x + 60, y: point.y + 24 }] });
    await touch.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
    assert.notEqual((await pixels(mobile.locator('#model-canvas'))).hash, mobilePixels.hash, 'touch rotates the model');
    if (newAssemblies.length) {
      await mobile.locator('#model-scope').selectOption('parts');
      await mobile.locator('#model-family').selectOption('ZE');
      await mobile.locator('#model-edition').selectOption('8');
      await mobile.locator('#model-pump').selectOption('ZE150-3500');
      await mobile.locator('#model-bearing').selectOption('QFL');
      const frame = models.find(item => item.scope === 'bearing' && item.model === 'Z8-LK3-QFL');
      await mobile.locator('#models[data-active-model="' + frame.id + '"]').waitFor();
      assertFramed(await pixels(mobile.locator('#model-canvas')));
      assert.equal(await mobile.evaluate(() => document.documentElement.scrollWidth), await mobile.evaluate(() => innerWidth));
      await mobile.screenshot({ path: path.join(output, 'ZE8-150-3500-bearing-mobile.png'), fullPage: true });
    }
    await mobile.waitForFunction(async () => (await navigator.serviceWorker.getRegistration())?.active?.state === 'activated');
    await mobile.reload();
    await mobile.locator('#models[data-active-model]').waitFor();
    await mobile.context().setOffline(true);
    await mobile.reload();
    await mobile.locator('#models[data-active-model]').waitFor();
    assertFramed(await pixels(mobile.locator('#model-canvas')));
    await mobile.locator('#model-dimensions summary').click();
    assert.match(await mobile.locator('#model-dimension-values dd').first().textContent(), / mm$/);
    await mobile.screenshot({ path: path.join(output, 'pump-3d-dimensions-mobile-offline.png'), fullPage: true });
    if (originalMatches.length) {
      await verifyOriginalMatch(page, 'desktop');
      await mobile.context().setOffline(false);
      await verifyOriginalMatch(mobile, 'mobile');
    }
    const bareShaft = models.find(m => m.scope === 'bare-shaft' && m.bearingFrame.endsWith('-QFL'));
    if (bareShaft) {
      for (const [browserPage, name] of [[page, 'desktop'], [mobile, 'mobile']]) {
        await browserPage.locator('#model-scope').selectOption('bare-shaft');
        await browserPage.locator('#model-family').selectOption(bareShaft.series);
        await browserPage.locator('#model-edition').selectOption(String(bareShaft.apiEdition));
        await browserPage.locator('#model-pump').selectOption(bareShaft.model);
        await browserPage.locator('#model-bearing').selectOption('QFL');
        await browserPage.locator('#model-config').selectOption(bareShaft.id);
        await browserPage.locator('#models[data-active-model="' + bareShaft.id + '"]').waitFor();
        assert.match(await browserPage.locator('#model-bearing-frame').textContent(), /QFL/);
        await browserPage.locator('#model-dimensions summary').click();
        assert.match(await browserPage.locator('#model-dimension-source').textContent(), /第 \d+ 行/);
        assertFramed(await pixels(browserPage.locator('#model-canvas')));
        assert.equal(await browserPage.evaluate(() => document.documentElement.scrollWidth), await browserPage.evaluate(() => innerWidth));
        await browserPage.screenshot({ path: path.join(output, 'verified-bare-shaft-' + name + '.png'), fullPage: true });
      }
    }
    console.log(JSON.stringify({ assembled, exploded, mobile: mobilePixels, parts: Object.keys(assets).length,
      catalogEntries: models.length, pilotInstances: model.count }));
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
