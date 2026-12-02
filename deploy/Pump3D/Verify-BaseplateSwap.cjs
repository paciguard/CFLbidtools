const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require(path.join(process.env.CFL_BROWSER_MODULES, 'playwright'));
const { PNG } = require(path.join(process.env.CFL_BROWSER_MODULES, 'pngjs'));
const catalog = require('../../wwwroot/pump-models/catalog.json');

const [url, output] = process.argv.slice(2);
const unit = catalog.models.find(model => model.id === 'ore-unit-za100-2200-23-m');
const mza = catalog.models.find(model => model.id === 'baseplate-sw-mza-100-2200-200l');
const unitAssets = new Set(unit.nodes.flatMap(function leaves(node) {
  return node.asset ? [node.asset] : node.children.flatMap(leaves);
}));
const mzaFiles = new Set(mza.baseplateComparison.swap.outline.nodes.filter(node => !unitAssets.has(node.asset))
  .map(node => catalog.assets[node.asset].file));

function framed(png) {
  const { width, height, data } = PNG.sync.read(png);
  let count = 0;
  let left = width, right = 0, top = height, bottom = 0;
  for (let i = 0; i < width * height; i++) {
    if (data[i * 4] >= 150 || data[i * 4 + 1] >= 175 || data[i * 4 + 2] >= 183) continue;
    count++;
    left = Math.min(left, i % width);
    right = Math.max(right, i % width);
    top = Math.min(top, Math.floor(i / width));
    bottom = Math.max(bottom, Math.floor(i / width));
  }
  assert(count > width * height * 0.015 && left > 0 && right < width - 1 && top > 0 && bottom < height - 1,
    JSON.stringify({ width, height, count, left, right, top, bottom }));
}

(async () => {
  fs.mkdirSync(output, { recursive: true });
  const browser = await chromium.launch({ executablePath: process.env.CFL_CHROME_PATH,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'] });
  try {
    for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
      const page = await browser.newPage({ viewport, serviceWorkers: 'block' });
      const errors = [], meshRequests = [];
      page.on('pageerror', error => errors.push(error.message));
      page.on('request', request => {
        const name = path.posix.basename(new URL(request.url()).pathname);
        if (name.endsWith('.glb')) meshRequests.push(name);
      });
      const control = name => page.locator('#model-' + name);
      const style = control('baseplate-style');
      const canvas = control('canvas');
      const parts = control('parts');
      const originalToggle = parts.getByRole('checkbox', { name: '显示 ZA 底座', exact: true });
      const mzaToggle = parts.getByRole('checkbox', { name: '显示 MZA100-2200 / 200L 半集液底座', exact: true });
      const pipe = parts.getByText('Plan 23 + M 管路组件', { exact: true });
      const pixels = toggle => toggle.evaluate(async checkbox => {
        const canvas = document.querySelector('#model-canvas');
        const gl = canvas.getContext('webgl2');
        // Read within the render callback's task, before the browser clears the drawing buffer.
        checkbox.dispatchEvent(new Event('change'));
        const data = new Uint8Array(gl.drawingBufferWidth * gl.drawingBufferHeight * 4);
        gl.readPixels(0, 0, gl.drawingBufferWidth, gl.drawingBufferHeight, gl.RGBA, gl.UNSIGNED_BYTE, data);
        if (!data.some((value, i) => i % 4 === 0 && value > 0 && value < 150))
          throw new Error('No model foreground in the WebGL drawing buffer');
        return Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', data))).join(',');
      });
      const mounted = baseplate => page.locator('#models[data-active-model="' + unit.id +
        '"][data-active-baseplate="' + baseplate.id + '"]').waitFor({ timeout: 40000 });
      await page.goto(url + '/#models');
      await page.locator('#models[data-active-model]').waitFor({ timeout: 40000 });
      await control('scope').selectOption('unit');
      await mounted(unit);
      const pipeRow = await pipe.elementHandle();
      const originalPixels = await pixels(originalToggle);
      assert.deepEqual(await style.locator('option').evaluateAll(items => items.map(el => el.value)), [unit.id, mza.id]);
      if (viewport.width === 1440) {
        const fail = '**/parts/' + mzaFiles.values().next().value;
        await page.route(fail, route => route.abort());
        await style.selectOption(mza.id);
        await page.getByText('底座加载失败，已保留当前装配。请重试。', { exact: true }).waitFor();
        assert.equal(await style.inputValue(), unit.id);
        assert.equal(await pixels(originalToggle), originalPixels);
        await page.unroute(fail);
      }

      await originalToggle.uncheck();
      const withoutBaseplate = await pixels(originalToggle);
      await originalToggle.check();
      meshRequests.length = 0;
      await style.selectOption(mza.id);
      await mounted(mza);
      assert.deepEqual(new Set(meshRequests), mzaFiles);
      assert.equal(await control('scope').inputValue(), 'unit');
      assert.equal(await pipe.evaluate((el, before) => el === before, pipeRow), true);
      assert.equal(await originalToggle.count(), 0);
      assert.match(await control('source-remark').textContent(), /3-071 2037G.*Plan 23 \+ M/);
      assert.match(await control('source-remark').textContent(), /2100 × 1065 mm.*各长 2100 mm、高 140 mm.*80 × 80 × 25 mm/);
      assert.match(await control('source-remark').textContent(), /上下翼缘均延伸到两端/);
      assert.match(await control('source-remark').textContent(), /集液板和两条加强槽钢延伸至前端/);
      assert.equal(await parts.getByRole('button', { name: /^前端立板/ }).count(), 0);
      assert.equal(await parts.getByRole('button', { name: /^加强槽钢1\^/ }).count(), 2);
      assert.equal(await parts.getByRole('button', { name: /^集液板1\^/ }).count(), 1);
      assert.equal(await parts.getByRole('checkbox', { name: /^显示 主槽钢/ }).count(), 2);
      assert.match(await control('baseplate-status').textContent(), /LK2.*仍需校核/);
      assert.equal(await parts.getByRole('button', { name: 'Inventor 轴承架顶板', exact: true }).count(), 1);
      assert.equal(await parts.getByRole('button', { name: 'Inventor 轴承架支撑板', exact: true }).count(), 2);
      assert.equal(await parts.getByRole('button', { name: '轴承架支脚-1', exact: true }).count(), 0);
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), viewport.width);
      const switched = await canvas.screenshot({ path: path.join(output, 'mza-unit-' + viewport.width + '.png') });
      assert.notEqual(await pixels(mzaToggle), originalPixels);
      framed(switched);
      for (const end of ['前端', '后端']) {
        const channel = parts.getByRole('checkbox', { name: '显示 外框' + end + ' U 型槽钢', exact: true });
        const shown = await pixels(channel);
        await channel.uncheck();
        assert.notEqual(await pixels(channel), shown);
        await channel.check();
      }
      await mzaToggle.uncheck();
      assert.equal(await pixels(mzaToggle), withoutBaseplate);
      await mzaToggle.check();
      await control('explode').evaluate(el => { el.value = 25; el.dispatchEvent(new Event('input')); });
      assert.notEqual(Buffer.compare(await canvas.screenshot(), switched), 0);
      await control('explode').evaluate(el => { el.value = 0; el.dispatchEvent(new Event('input')); });
      await control('fit').click();
      meshRequests.length = 0;
      await style.selectOption(unit.id);
      await mounted(unit);
      assert.equal(meshRequests.length, 0);
      assert.equal(await pipe.evaluate((el, before) => el === before, pipeRow), true);
      assert.equal(await control('part-count').textContent(), unit.count + ' 件');
      assert.match(await control('source-remark').textContent(), /12 × Ø77.*24 × Ø15/);
      assert.deepEqual(errors, []);
      await page.close();
    }
    console.log('Baseplate swap passed on desktop and phone; the rest of the unit rendered identically.');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
