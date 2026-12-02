const fs = require('node:fs');
const path = require('node:path');
const { hash, json, read } = require('./Build-Pilot.cjs');

const [catalogPath, dimensionsPath, workbooksPath, library, output] = process.argv.slice(2);
if (!output) throw new Error('Usage: Match-SavedEditions.cjs <catalog> <dimension-references> <workbook-audit> <library> <staging-dir>');
const load = file => JSON.parse(read(file));
const catalog = load(catalogPath);
const dimensions = load(dimensionsPath);
const sheets = load(workbooksPath).flatMap(workbook => workbook.Sheets);
const bom = sheets.find(sheet => sheet.Name === '泵部件').Rows;
const chain = sheets.find(sheet => sheet.Name === 'ZF').Rows;
const drawing = value => String(value ?? '').replace(/[-\s]/g, '');
const exactPair = (row, model, casing, cover) => drawing(row[casing]?.Value) === model.casingDrawing &&
  drawing(row[cover]?.Value) === model.coverDrawing;
const matches = [];
for (const model of catalog.models) {
  if (model.kind !== 'pump' || model.apiEdition != null || !model.casingDrawing || !model.coverDrawing) continue;
  const za = model.series === 'ZA' && /^Z7-LK\d+-Q(?:WL|FL|SL)$/.test(model.bearingFrame);
  const zf = model.series === 'ZF' && /^NEP \d+(?: · 无风扇)?$/.test(model.bearingFrame);
  if (!za && !zf) continue;
  const label = model.model + (zf ? '第10版' : '');
  const rows = Object.entries(bom).filter(([, row]) => row.A?.Value === label && exactPair(row, model, 'B', 'AB'));
  const geometry = Object.entries(chain).filter(([, row]) => row.B?.Value === label && exactPair(row, model, 'C', 'D'));
  if (rows.length !== 1 || (zf && geometry.length !== 1)) continue;
  if (hash(fs.readFileSync(path.join(library, model.source))) !== model.assemblySha256)
    throw new Error('Assembly revision changed: ' + model.source);
  const ref = dimensions.references[model.id];
  const frame = /(?:-LK|NEP )(\d+)/.exec(model.bearingFrame)[1];
  if (!ref?.key || ref.key !== [model.series, model.size, frame].join('/') ||
      ref.bearingFrame !== model.bearingFrame || ref.apiEdition !== null) continue;
  const bomRow = Number(rows[0][0]);
  model.apiEdition = za ? 7 : 10;
  model.editionBasis = { bomRow, ...(za ? { bearing: model.bearingFrame } : { casingCoverChainRow: Number(geometry[0][0]) }) };
  const evidence = za
    ? '泵体、泵盖与配套表第 ' + bomRow + ' 行一致，原装配使用 Z7 轴承单元。'
    : '泵体、泵盖与第 10 版配套表第 ' + bomRow + ' 行和尺寸链表一致；原 NEP 轴承架保留为项目外形，不等同于 QWL / QFL / QSL。';
  model.configLabel = za ? 'API 7 · ' + model.configLabel :
    model.configLabel.replace('API 版次未核实', 'API 10 泵体/泵盖 · 项目轴承架');
  model.sourceRemark = [model.sourceRemark, evidence].filter(Boolean).join(' ');
  ref.apiEdition = model.apiEdition;
  matches.push({ id: model.id, model: model.model, apiEdition: model.apiEdition, ...model.editionBasis });
}
fs.mkdirSync(output, { recursive: true });
json(path.join(output, 'catalog.json'), catalog);
json(path.join(output, 'dimension-references.json'), dimensions);
json(path.join(output, 'edition-matches.json'), matches);
console.log(JSON.stringify(matches));
