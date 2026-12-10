import fs from "node:fs/promises";
import path from "node:path";

const [indexFile, reviewDirectory, outputFile] = process.argv.slice(2);
if (!outputFile) throw new Error("Usage: node import-xo-traces.mjs <ZoCurves.json> <review directory> <XoCurves.json>");
const read = async file => JSON.parse(await fs.readFile(file, "utf8"));
const index = (await read(indexFile)).sort((a, b) => a.frequency - b.frequency || a.page - b.page);
const review = async file => read(path.join(reviewDirectory, file));
const anchors = await review("review-anchors.json");
const edges = await review("review-edges.json");
const scans = {};
for (const file of await fs.readdir(reviewDirectory)) {
  if (!/^followup-traces(?:-[0-9]+)?\.json$/.test(file)) continue;
  for (const [number, chart] of Object.entries(await review(file))) {
    if (anchors[number] || scans[number]) throw new Error("Duplicate trace: " + number);
    scans[number] = chart;
  }
}
const ids = new Map(index.map((chart, i) => [chart.curveNumber, "XO-" + String(i + 1).padStart(3, "0")]));
const round = value => +value.toFixed(7);
const pixels = ([x, y], [zero, qScale], [base, value, yScale]) =>
  [round((x - zero) / qScale), round(value + (base - y) * yScale)];
const flatAxis = ([zero, scale]) => [zero, 0, scale];
function withEdges(points, x, axis, start, end) {
  const first = start ? pixels(start, x, axis) : points[0];
  const last = pixels(end, x, axis);
  return [first, ...points.filter(([q]) => q > first[0] + 6 / x[1] && q < last[0] - 6 / x[1]), last];
}
function decode([start, step, ...y], [zero, scale]) {
  return y.map((v, i) => [round(start + i * step), round((zero - v) * scale)]);
}

const rows = index.map(chart => {
  const { curveNumber, originalNumber, impellers, sharedNpshr, verification, notes, counterpartCurveNumber, ...source } = chart;
  const scan = scans[originalNumber], draft = anchors[originalNumber], edge = edges[originalNumber];
  if (!scan && !draft) throw new Error("Missing trace: " + originalNumber);
  const [x, h, contours] = scan ? [scan.x, scan.h, { ...scan.eta }] :
    [draft.map.slice(0, 2), flatAxis(draft.map.slice(2)), draft.contours];
  // Page 20, 50 Hz: the separately printed 66% return branch was missed in the first trace.
  if (originalNumber === "1701.17.01/1")
    contours["66"] ??= [[593,434], [608,418], [626,398], [643,381]];
  const head = {}, npshr = {}, sourceLabelNotes = [];
  if (scan) {
    for (const [target, data, y] of [[head, scan.head, h], [npshr, scan.npshr, scan.n]])
      for (const [label, points] of Object.entries(data)) target[label] = points.map(p => pixels(p, x, y));
  } else {
    const headAxis = draft.h ?? draft.map.slice(2), npshAxis = draft.n ?? edge.nScale;
    const setHead = (d, points) => { head[d] = withEdges(points, x, flatAxis(headAxis), null, edge.head[d]); };
    const setNpsh = (d, points) => { npshr[d] = withEdges(points, x, flatAxis(npshAxis), ...edge.npshr[d]); };
    if (draft.head) {
      for (const [d, values] of Object.entries(draft.head)) setHead(d, decode(values, headAxis));
      for (const [d, values] of Object.entries(draft.npshr)) setNpsh(d, decode(values, npshAxis));
    } else {
      for (const trace of impellers) {
        setHead(trace.diameterMm, trace.head);
        if (trace.npshr.length) setNpsh(trace.diameterMm, trace.npshr);
      }
      if (sharedNpshr.length) setNpsh("shared", sharedNpshr);
    }
  }
  const labels = new Set([...Object.keys(head), ...Object.keys(npshr)].filter(label => label.includes("/")));
  if (labels.size) sourceLabelNotes.push("Combined diameter labels (" + [...labels].join(", ") +
    " mm) retained as drawn. No interpolation across unresolved trim labels.");
  const hold = ({
    "1701.33.02/1": "Printed size is 100-500, but the drawing lists a DN150 discharge.",
    "1701.56.02/1": "Printed flow rulers disagree; confirm the scale before using this sheet."
  })[originalNumber];
  if (["1701.42.01/01", "1701.42.04/1"].includes(originalNumber))
    sourceLabelNotes.push("Upper auxiliary flow ruler disagrees with the lower m3/h ruler; traces use the lower metric ruler.");
  const allInputs = [...Object.values(head), ...Object.values(npshr)];
  if (allInputs.some(points => points.length < 2 || points.some(([q,v], i) =>
    !Number.isFinite(q) || !Number.isFinite(v) || q < 0 || v < 0 || (i > 0 && q <= points[i - 1][0]))))
    throw new Error("Invalid hydraulic trace: " + originalNumber);
  const efficiencyContours = Object.entries(contours).map(([label, points]) => ({
    label, percent: Number(label.split("-")[0]), points: points.map(p => pixels(p, x, h))
  }));
  if (!efficiencyContours.length || efficiencyContours.some(c => !(c.percent > 0 && c.percent <= 100) ||
    c.points.length < 2 || c.points.some(p => p.some(v => !Number.isFinite(v) || v < 0))))
    throw new Error("Invalid efficiency contours: " + originalNumber);
  return {
    ...source, originalNumber, curveNumber: ids.get(curveNumber), legacyCurveNumber: curveNumber,
    counterpartCurveNumber: ids.get(counterpartCurveNumber), selectionHold: hold,
    impellers: Object.entries(head).filter(([d]) => Number.isFinite(Number(d))).map(([d, points]) => ({
      diameterMm: Number(d), head: points, npshr: npshr[d] ?? [], power: []
    })).sort((a, b) => a.diameterMm - b.diameterMm),
    sharedNpshr: npshr.shared ?? [],
    labeledTrims: [...labels].map(label => ({ label, head: head[label] ?? [], npshr: npshr[label] ?? [] })),
    efficiencyContours,
    notes: ["Digitized for verification at the published RPM and Standard clearance, with water hydraulics only.",
      "Efficiency estimated from the plotted contours; shaft power is calculated. NPSHr is read from this sheet.", ...sourceLabelNotes]
  };
});

function at(points, q) {
  if (!points.length || q < points[0][0] || q > points.at(-1)[0]) return null;
  const i = points.findIndex(p => p[0] >= q);
  if (i === 0) return points[0][1];
  const [a, b] = [points[i - 1], points[i]];
  return a[1] + (b[1] - a[1]) * (q - a[0]) / (b[0] - a[0]);
}
function compare(a, b, speed, deviations) {
  if (!a.length || !b.length) return;
  const lo = Math.max(a[0][0], b[0][0] / speed), hi = Math.min(a.at(-1)[0], b.at(-1)[0] / speed);
  if (lo >= hi) return;
  for (let i = 1; i <= 10; i++) {
    const q = lo + (hi - lo) * i / 11, va = at(a, q), vb = at(b, q * speed) / speed ** 2;
    if (va > 0 && vb > 0) deviations.push(200 * Math.abs(va - vb) / (va + vb));
  }
}
function median(deviations) {
  deviations.sort((a,b) => a - b);
  const n = deviations.length;
  return n ? round((deviations[(n - 1) >> 1] + deviations[n >> 1]) / 2) : null;
}

const byId = new Map(rows.map(row => [row.curveNumber, row]));
for (const row of rows.filter(row => row.frequency === 50 && row.counterpartCurveNumber)) {
  const peer = byId.get(row.counterpartCurveNumber);
  if (!peer || peer.frequency !== 60 || peer.counterpartCurveNumber !== row.curveNumber ||
      peer.poles !== row.poles || peer.size !== row.size) throw new Error("Invalid frequency pairing: " + row.curveNumber);
  if (row.selectionHold || peer.selectionHold) continue;
  const head = [], npsh = [], speed = peer.rpm / row.rpm;
  compare(row.sharedNpshr, peer.sharedNpshr, speed, npsh);
  for (const a of row.impellers) {
    const b = peer.impellers.find(trace => trace.diameterMm === a.diameterMm);
    if (!b) continue;
    compare(a.head, b.head, speed, head);
    compare(a.npshr, b.npshr, speed, npsh);
  }
  if (!head.length) continue;
  const comparison = { headDeviationPercent: median(head), headPoints: head.length,
    npshrDeviationPercent: median(npsh), npshrPoints: npsh.length };
  row.verification = { pairedCurveNumber: peer.curveNumber, ...comparison };
  peer.verification = { pairedCurveNumber: row.curveNumber, ...comparison };
}
if (rows.length !== 110 || byId.size !== rows.length || rows.filter(row => row.frequency === 50).length !== 63 ||
    new Set(rows.map(row => row.originalNumber)).size !== rows.length ||
    Object.keys(anchors).length + Object.keys(scans).length !== rows.length)
  throw new Error("Incomplete catalog or duplicate XO records.");
await fs.writeFile(outputFile, "[\n" + rows.map(row => JSON.stringify(row)).join(",\n") + "\n]\n");
