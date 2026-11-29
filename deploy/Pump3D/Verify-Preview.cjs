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
    const { models, assets } = catalog;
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
    for (const scope of ['parts-ZA', 'parts-ZE', 'parts-ZF', 'bearing', 'drain']) {
      const available = models.filter(item => item.scope === scope);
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
    assert.deepEqual(faults, []);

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
    await mobile.waitForFunction(async () => (await navigator.serviceWorker.getRegistration())?.active?.state === 'activated');
    await mobile.reload();
    await mobile.locator('#models[data-active-model]').waitFor();
    await mobile.context().setOffline(true);
    await mobile.reload();
    await mobile.locator('#models[data-active-model]').waitFor();
    assertFramed(await pixels(mobile.locator('#model-canvas')));
    console.log(JSON.stringify({ assembled, exploded, mobile: mobilePixels, parts: Object.keys(assets).length,
      catalogEntries: models.length, pilotInstances: model.count }));
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
