"""Build the ZO catalog from checked 50/60 Hz page headers and digitized chart points."""

import argparse
import hashlib
import json
import math
import re
from collections import Counter
from pathlib import Path
from statistics import median

import numpy as np
import pdfplumber


FILES = {hz: f"PerformanceCurve_ZO_{hz}HZ_20070328.pdf" for hz in (50, 60)}
SOURCE_SHA256 = {
    50: "6074224febdde2cc4915d255bf4481f76b245c95c432295f98e675907acdac00",
    60: "390ebe67a3356cd02a1da5131651598bc02b79ad33fea6096b91ac36b27c1a73",
}
SPEEDS = {50: {2950: 2, 1475: 4}, 60: {3550: 2, 1775: 4, 1150: 6}}
CURVE = r"(?:K\s*)?(?:1701|1101)\.\d+\.\d+/\d+"
SIZE = r"ZAO\s+ZEO\s+(\d+[-–]\d+)"


def number(value):
    return re.sub(r"^K\s*", "K ", value.strip())


def catalog_pages(directory):
    for hz, file in FILES.items():
        source = directory / file
        with source.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        if digest != SOURCE_SHA256[hz]:
            raise ValueError(f"Source PDF does not match the scan used to calibrate these traces: {file}")
        with pdfplumber.open(source) as doc:
            listing = {}
            for line in doc.pages[0].extract_text().splitlines():
                match = re.match(SIZE + r"\s+(.*)", line)
                if not match:
                    continue
                for rpm, item in zip(SPEEDS[hz], re.finditer(CURVE + "|---", match[2])):
                    if item[0] != "---":
                        listing[number(item[0])] = (match[1].replace("–", "-"), rpm)
            seen = set()
            for page in doc.pages[1:]:
                text = page.extract_text() or ""
                label = re.search(SIZE, text)
                if not label:
                    if text.strip():
                        raise ValueError(f"Unrecognized chart header: {file}, page {page.page_number}")
                    continue
                size = label[1].replace("–", "-")
                original = number(re.search(r"Curve No\.\s+(" + CURVE + ")", text)[1])
                speed_box = page.crop((page.width * .85, page.height * .080, page.width * .959, page.height * .132))
                rpms = {int(v) for v in re.findall(r"\b\d{3,4}\b", speed_box.extract_text() or text) if int(v) in SPEEDS[hz]}
                if len(rpms) != 1:
                    rpms = {int(v) for v in re.findall(r"\b\d{3,4}\b", text) if int(v) in SPEEDS[hz]}
                if len(rpms) != 1 or original in seen or f"Series 1700 / {hz}HZ" not in text:
                    raise ValueError(f"Contradictory chart metadata: {file}, page {page.page_number}.")
                rpm = rpms.pop()
                if listing.get(original) != (size, rpm):
                    raise ValueError(f"Chart / index disagreement: {file}, page {page.page_number}.")
                seen.add(original)
                nq = re.search(r"\bnq\s+(\d+(?:\.\d+)?)", text)
                solid = re.search(r"Max Solid\s+(\d+(?:\.\d+)?)\b", text)
                nozzle_text = page.crop((page.width * .51, page.height * .061, page.width * .725,
                                         page.height * .080)).extract_text() or ""
                nozzles = [int(v) for v in re.findall(r"\b\d+\b", nozzle_text)]
                discharge, suction = nozzles if len(nozzles) == 2 and nozzles[0] == int(size.split("-")[0]) else (None,None)
                yield dict(size=size, frequency=hz, rpm=rpm, poles=SPEEDS[hz][rpm],
                           curveNumber="ZO_" + original.replace(" ", "").replace("/", "-"),
                           originalNumber=original, sourceFile=file, sourceSha256=digest, page=page.page_number,
                           specificSpeed=float(nq[1]) if nq else None,
                           maxSolidMm=float(solid[1]) if solid else None,
                           dischargeMm=discharge, suctionMm=suction,
                           clearance="Standard", pumpTypes=["ZAO", "ZEO"], impellers=[],
                           sharedNpshr=[], verification=None,
                           notes=["Indexed from chart and contents page. Hydraulic traces not verified for selection."])
            if missing := listing.keys() - seen:
                raise ValueError(f"Curve numbers listed without a chart: {hz} Hz, {sorted(missing)}")


def trace(raw, scale):
    if not raw:
        return []
    start, interval, *values = raw
    offset, multiplier = scale
    points = [[round(start + interval*i, 6), round((offset-y)*multiplier, 6)] for i,y in enumerate(values)]
    if len(points) < 4 or any(q < 0 or not math.isfinite(v) or v <= 0 for q,v in points):
        raise ValueError(f"Trace does not contain positive calibrated points: {points}")
    return points


def at(points, flow):
    if not points or not points[0][0] <= flow <= points[-1][0]:
        return None
    return float(np.interp(flow, [p[0] for p in points], [p[1] for p in points]))


def bounds(*paths):
    return max(path[0][0] for path in paths), min(path[-1][0] for path in paths)


def verify_axis(pump):
    for impeller in pump["impellers"]:
        head, power = impeller["head"], impeller["power"]
        lo, hi = bounds(head,power)
        if hi <= lo:
            raise ValueError("No common flow range for head and shaft power.")
        efficiency = [9.81*q*at(head,q)/(36*at(power,q)) for q in np.linspace(lo,hi,21)]
        if max(efficiency) < 15 or max(efficiency) >= 95:
            raise ValueError(f"Efficiency does not reconcile on {pump['originalNumber']} D={impeller['diameterMm']}.")
        for name in ("head", "power", "npshr"):
            if any(b[0] <= a[0] for a,b in zip(impeller[name],impeller[name][1:])):
                raise ValueError(f"Invalid flow order in {name}.")


def compare(first, second):
    ratio = second["rpm"]/first["rpm"]
    by_diameter = {i["diameterMm"]:i for i in second["impellers"]}
    deviations = {key:[] for key in ("head","power","npshr")}
    for a in first["impellers"]:
        b = by_diameter[a["diameterMm"]]
        for key, exponent in (("head",2),("power",3),("npshr",2)):
            x = first["sharedNpshr"] if key=="npshr" and first["sharedNpshr"] else a[key]
            y = second["sharedNpshr"] if key=="npshr" and second["sharedNpshr"] else b[key]
            if not x or not y:
                continue
            low,high = max(x[0][0],y[0][0]/ratio),min(x[-1][0],y[-1][0]/ratio)
            if high<=low:
                continue
            for q in np.linspace(low,high,12)[1:-1]:
                v1,v2=at(x,q),at(y,q*ratio)
                if v1 and v2:
                    deviations[key].append(abs(v2/(v1*ratio**exponent)-1))
    metrics={key:round(100*median(values),2) for key,values in deviations.items() if values}
    if len(metrics)!=3 or metrics["head"]>8 or metrics["power"]>15:
        raise ValueError(f"Speed comparison failed for {first['size']}, {first['poles']} poles: {metrics}")
    return dict(headDeviationPercent=metrics["head"], powerDeviationPercent=metrics["power"],
                npshrDeviationPercent=metrics["npshr"], points={k:len(v) for k,v in deviations.items()})


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("folder",type=Path,help="Folder containing the two original PDFs")
    parser.add_argument("--seeds",type=Path,default=Path(__file__).with_name("zo-verified-traces.json"))
    parser.add_argument("--output",type=Path,required=True)
    args=parser.parse_args()
    rows=list(catalog_pages(args.folder))
    by_number={row["originalNumber"]:row for row in rows}
    if len(by_number)!=len(rows):
        raise ValueError("Original curve numbers are not unique.")
    by_duty={(row["size"],row["poles"],row["frequency"]):row for row in rows}
    if len(by_duty)!=len(rows):
        raise ValueError("Ambiguous chart pairing by size, pole count and frequency.")
    for row in rows:
        peer=by_duty.get((row["size"],row["poles"],110-row["frequency"]))
        row["counterpartCurveNumber"]=peer["curveNumber"] if peer else None
    extracted=json.loads(args.seeds.read_text(encoding="utf-8"))
    for original, chart in extracted.items():
        row=by_number[original]
        scales=chart["axis"]
        def read(key, source):
            return trace(source, scales[key])
        row["impellers"]=[dict(diameterMm=float(d),head=read("head",curves["head"]),
                               power=read("power",curves["power"]),npshr=read("npshr",curves.get("npshr")))
                          for d,curves in sorted(chart["impellers"].items(),key=lambda pair:int(pair[0]))]
        row["sharedNpshr"]=read("npshr",chart.get("sharedNpshr"))
        verify_axis(row)
    groups={(r["size"],r["poles"]) for r in rows if r["impellers"]}
    for key in sorted(groups):
        first,second=sorted((r for r in rows if (r["size"],r["poles"]) == key and r["impellers"]),
                            key=lambda r:r["frequency"])
        if (first["frequency"],second["frequency"]) != (50,60):
            raise ValueError(f"Digitized charts are missing a matching frequency: {key}")
        metrics=compare(first,second)
        print(key,metrics)
        for source, peer in ((first,second),(second,first)):
            source["verification"]=dict(metrics, pairedCurveNumber=peer["curveNumber"])
            source["notes"]=[
                "Digitized manufacturer scan. Water duty at published RPM and Standard clearance only.",
                "Efficiency derived from the source head and shaft power. NPSHr uses this sheet, not speed-scaled data from the paired sheet.",
            ]
            if metrics["npshrDeviationPercent"] > 20:
                source["notes"].append("The paired sheet's NPSHr differs after speed normalization. Confirm suction performance before final sizing.")
    args.output.write_text(json.dumps(rows,indent=2,ensure_ascii=True)+"\n",encoding="utf-8")
    print(f"Chart pages: {dict(Counter(r['frequency'] for r in rows))}; selectable scans: {len(extracted)}.")


if __name__=="__main__":
    main()
