const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const { read } = require('./Build-Pilot.cjs');

const [work, catalogFile] = process.argv.slice(2);
if (!catalogFile) throw new Error('Usage: Report-OriginalAssemblies.cjs <work> <catalog.json>');
const load = name => JSON.parse(read(path.join(work, name + '.json')));
const { models, originalMatches } = JSON.parse(read(catalogFile));
const wet = models.filter(m => m.id.startsWith('original-wet-end-'));
const shaft = models.filter(m => m.scope === 'bare-shaft');
const rejected = load('rejected-mates');
const checked = load('native-wet-end-results');
const trials = load('native-wet-end-plan');
const id = (model, edition, line, col) => model + '-api' + edition + '-' + line +
  (col === 'AB' ? '' : '-' + col.toLowerCase());
const results = new Map(checked.map(r => [r.id, r]));
const coverColumns = new Set(['AB', 'AD', 'AF', 'AH', 'AJ']);
const cell = value => String(value ?? '-').replaceAll('|', ' / ').replace(/[\r\n]/g, ' ');
const table = row => '| ' + row.map(cell).join(' | ') + ' |';
assert.equal(results.size, trials.length, 'Not every planned assembly was tested.');
const lines = [
  '# Pumps0 assembly verification', '',
  'Source: original Inventor parts, the pump BOM, and the ZA/ZE/ZF bare-shaft dimension workbooks.',
  'This is a source-CAD fit check for previews, not a manufacturing or installation approval.', '',
  table(['Family / API', 'Casing and cover', 'Saved IAM', 'Web only', 'Bare-shaft exteriors']),
  '| --- | ---: | ---: | ---: | ---: |'
];
for (const [series, edition] of [['ZA', 7], ['ZE', 8], ['ZE', 10], ['ZF', 10]]) {
  const group = a => a.filter(m => m.series === series && m.apiEdition === edition);
  const cases = group(wet), saved = cases.filter(m => m.fitBasis.nativeFileVerified).length;
  lines.push(table([series + ' / ' + edition, cases.length, saved, cases.length - saved, group(shaft).length]));
}
lines.push('', '## Bare-shaft configurations', '',
  table(['Pump / API', 'Bearing', 'Cover drawing', 'Excel row', 'Checked shaft extension f (mm)']),
  '| --- | --- | --- | --- | ---: |');
for (const model of shaft) lines.push(table([model.model + ' / ' + model.apiEdition, model.bearingFrame,
  model.coverDrawing, model.checkBasis.worksheet.sheet + '!' + model.checkBasis.worksheet.row,
  Number(model.checkBasis.f.toFixed(2))]));
lines.push('', '## BOM cover-by-cover status', '',
  table(['Pump / API', 'BOM row', 'Casing drawing', 'Cover drawing', 'Casing/cover check', 'Bare-shaft exterior']),
  '| --- | ---: | --- | --- | --- | --- |');
for (const m of originalMatches) for (const row of m.rows) {
  const casing = row.parts.find(p => p.column === 'B');
  const covers = row.parts.filter(p => coverColumns.has(p.column));
  for (const cover of covers.length ? covers : [null]) {
    const result = cover && results.get(id(m.model, m.edition, row.line, cover.column));
    const failure = rejected.find(r => r.model === m.model && r.edition === m.edition &&
      r.row === row.line && r.coverColumn === cover?.column);
    const preview = cover && models.find(p => p.scope === 'wet-end' && p.model === m.model &&
      p.apiEdition === m.edition && p.casingDrawing === casing?.drawing && p.coverDrawing === cover.drawing);
    const unit = (row.bareShaft ?? []).filter(v => shaft.find(p => p.id === v.preview)?.coverDrawing === cover?.drawing)
      .map(v => v.code).join(', ');
    const status = !casing ? 'No casing listed' : !cover ? 'No cover listed'
      : !casing.preview ? 'Casing source unavailable' : !cover.preview ? 'Cover source unavailable'
      : preview ? (preview.fitBasis?.nativeFileVerified === false ? 'Verified web placement; no IAM' : 'Verified native placement')
      : failure ? failure.reason : result?.error ? 'Native fit check did not complete'
      : result?.overlap > 0.01 ? 'Solid overlap: ' + result.overlap.toFixed(2) + ' mm³'
      : !m.dimensions?.values.e || !m.dimensions?.values.h2 ? 'Workbook flange datums unavailable'
      : 'No verified placement';
    lines.push(table([m.model + ' / ' + m.edition, row.line, casing?.drawing, cover?.drawing, status,
      unit || (preview ? 'No verified bearing placement' : '-')]));
  }
}
const output = path.join(work, 'Assembly-Verification.md');
fs.writeFileSync(output, lines.join('\n') + '\n');
console.log(JSON.stringify({ casingCover: wet.length, native: wet.filter(m => m.fitBasis.nativeFileVerified).length,
  bareShaft: shaft.length, checked: checked.length, rejected: rejected.length }));
