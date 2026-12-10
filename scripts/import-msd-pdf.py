"""Extract MSD chart vectors from the 50 Hz book. Reject unrecognized layouts."""
import argparse
import gzip
import hashlib
import json
import re
from pathlib import Path

import pdfplumber


def check(test, message):
    if not test:
        raise ValueError(message)


def axis(words, grid, center):
    anchors = []
    for w in words:
        if re.fullmatch(r"\d+(?:\.\d+)?", w["text"]):
            t = min(grid, key=lambda g: abs(g-center(w)))
            check(abs(t-center(w)) < 2, "tick off grid")
            anchors.append((float(w["text"]), t))
    anchors.sort()
    check(len(anchors) >= 2 and anchors[0][0] == 0, "uncalibrated axis")
    zero = anchors[0][1]
    slope = anchors[-1][0] / (anchors[-1][1]-zero)
    check(all(abs(zero+v/slope-t) < .5 for v,t in anchors), "nonlinear scale")
    return lambda p: round((p-zero)*slope, 6)


def vertices(path):
    points = []
    for command, *coords in path:
        if command == "m":
            check(not points, "disconnected trace")
            points.append(coords[0])
        elif command == "l":
            points.append(coords[0])
        elif command == "c":
            a, (b,c,d) = points[-1], coords
            for t in (.125,.25,.375,.5,.625,.75,.875,1):
                points.append(tuple((1-t)**3*a[k]+3*(1-t)**2*t*b[k]+3*(1-t)*t*t*c[k]+t**3*d[k] for k in (0,1)))
        else:
            raise ValueError("unknown path " + command)
    return points


def extract(page):
    words = page.extract_words()
    def region(l,t,r,b):
        return [w for w in words if w["upright"] and l <= w["x0"] < r and t <= w["top"] < b]
    def label(ws):
        return " ".join(w["text"] for w in sorted(ws,key=lambda w:w["x0"]))
    title = re.search(r"(\d+\s*x\s*\d+\s*x\s*[\d.]+[A-Z]*)\s+(MSD2?(?:-DD?)?)\b",label(region(130,30,445,67)),re.I)
    number = re.search(r"MSD2?-\d{3}\.\d{3}-\d{2}-\d{2}-\d{2}",label(region(120,75,300,95)))
    speed = re.search(r"\b(\d{4})\b",label(region(485,82,566,115)))
    check(title and number and speed, "header")
    check("50Hz" in "".join(w["text"] for w in words), "frequency")
    check("[m3/h]" in label(region(240,697,365,716)), "flow unit")
    gridx = {o["x0"] for o in page.lines if o["width"]<.1 and o["height"]>200 and 158<o["top"]<169}
    flow = axis(region(90,689,530,700),gridx,lambda w:(w["x0"]+w["x1"])/2)
    bands = ((160,397),(399,544),(547,689))
    axes = []
    for (lo,hi),unit in zip(bands,("m","m","kW")):
        check(any(w["text"][::-1]=="["+unit+"]" and w["x0"]<100 and lo<w["top"]<hi for w in words if not w["upright"]), "axis unit")
        grid = {o["top"] for o in page.lines if o["height"]<.1 and o["width"]>390 and 103<o["x0"]<108 and lo<o["top"]<hi}
        axes.append(axis([w for w in region(60,lo-2,105,hi) if 100<w["x1"]<104],grid,lambda w:(w["top"]+w["bottom"])/2))
    labels = region(105,153,185,392)
    dims = []
    for mm in (w for w in labels if w["text"]=="mm"):
        nums = [w for w in labels if re.fullmatch(r"\d+(?:\.\d+)?",w["text"]) and abs(w["top"]-mm["top"])<2 and w["x1"]<=mm["x0"]]
        check(len(nums)==1,"unresolved diameter")
        dims.append((mm["top"],float(nums[0]["text"])))
    ds = [d for _,d in sorted(dims)]
    check(len(ds)>=2 and len(set(ds))==len(ds),"diameter labels")
    holds = []
    if ds != sorted(ds,reverse=True):
        holds.append("Printed trim labels are not in hydraulic diameter order; verify the drawing.")
    if "weighted averages" in page.extract_text():
        holds.append("Diameters are weighted averages; first-stage and series impeller diameters are unresolved.")
    groups = [[],[],[]]
    for c in page.curves:
        if c["linewidth"]<1 or c["x0"]<104 or c["x1"]>507 or c["width"]<20:
            continue
        band = next((i for i,(lo,hi) in enumerate(bands) if lo<=c["top"] and c["bottom"]<=hi),None)
        if band is None:
            continue
        data = []
        for x,y in vertices(c["path"]):
            q,v = flow(x),axes[band](y)
            if abs(q)<.0001:
                q = 0
            if data and [q,v]==data[-1]:
                continue
            check(q>=0 and v>=0 and (not data or q>data[-1][0]),f"nonmonotone {band}")
            data.append([q,v])
        groups[band].append(data)
    hs,ns,ps = groups
    check(len(hs)==len(ps)==len(ds),f"head/power diameters {len(hs)}/{len(ps)}/{ds}")
    check(1<=len(ns)<=len(ds),f"NPSHr diameters {len(ns)}/{ds}")
    for group in (hs,ps):
        check(all(a[0][1]>b[0][1] for a,b in zip(group,group[1:])),"trim ordering")
    if len(ns)>1:
        check(all(abs(n[-1][0]-h[-1][0])<max(.007*h[-1][0],.05) for n,h in zip(ns,hs)),"NPSHr trim pairing")
    contours = [[[flow(x),axes[0](y)] for x,y in vertices(c["path"])] for c in page.curves
                if .7<c["linewidth"]<1 and 160<=c["top"] and c["bottom"]<=397 and 104<=c["x0"] and c["x1"]<=507]
    levels = [dict(percent=float(w["text"]),flow=flow((w["x0"]+w["x1"])/2),head=axes[0]((w["top"]+w["bottom"])/2))
              for w in region(105,161,508,391) if re.fullmatch(r"\d+(?:\.\d+)?",w["text"]) and 0<float(w["text"])<100]
    return dict(size=re.sub(r"\s+","",title[1]),family=title[2],originalNumber=number[0],rpm=int(speed[0]),page=page.page_number,
                holds=holds,contourPaths=contours,contourLabels=levels,
                impellers=[dict(diameterMm=d,head=h,power=p,npshr=ns[i] if len(ns)>1 and i<len(ns) else []) for i,(d,h,p) in enumerate(zip(ds,hs,ps))],
                sharedNpshr=ns[0] if len(ns)==1 else [])


def msd2_tables(filename):
    groups = {}
    with pdfplumber.open(filename) as doc:
        for page in doc.pages:
            text = page.extract_text()
            title = re.search(r"^(\d+x\d+x[\d.]+)\s+(CCW|CW)\s+(Single|Double) Suction",text,re.M)
            check(title and "TYPE MSD2" in text, "MSD2 table header")
            words = page.extract_words()
            header, = [w for w in words if w["text"]=="Stage"]
            x = (header["x0"]+header["x1"])/2
            rows = [int(w["text"]) for w in sorted(words,key=lambda w:w["top"]) if w["top"]>header["top"]
                    and abs((w["x0"]+w["x1"])/2-x)<1.5 and re.fullmatch(r"\d{1,2}",w["text"])]
            check(rows and rows==sorted(set(rows)), "invalid MSD2 stage column")
            key = (title[1],title[3])
            group = groups.setdefault(key,dict(stages=rows,pages=[],rotations=[]))
            check(group["stages"]==rows and title[2] not in group["rotations"], "MSD2 rotation mismatch")
            group["rotations"].append(title[2])
            group["pages"].append(page.page_number)
            page.close()
    check(all(len(g["rotations"])==2 for g in groups.values()),"missing MSD2 rotation")
    return groups


def stage_tables(filename):
    from pypdf import PdfReader
    groups = {}
    for i,page in enumerate(PdfReader(filename).pages,1):
        text = page.extract_text(extraction_mode="layout")
        ident = re.search(r"(\d+x\d+x[\d.]+(?:P-R)?)\s*-\s*(Single|Double|Dual Double)\s+Suction",text)
        rot = re.search(r"Pump and Base\s*-\s*(CCW|CW)\s+Rotation",text)
        check(ident and rot,f"missing dimensional table header on {i}")
        key = ident.groups()
        rows = [int(m[1]) for line in text.splitlines()
                if (m:=re.match(r"^\s*(\d+)\s+\d+\s+\d+\s+\d+\s+\d+\s+",line))]
        check(rows and rows==sorted(set(rows)),f"invalid stage rows on {i}")
        group = groups.setdefault(key,dict(stages=rows,pages=[],rotations=[]))
        check(group["stages"]==rows and rot[1] not in group["rotations"],f"different rotation limits for {key}")
        group["pages"].append(i)
        group["rotations"].append(rot[1])
    check(all(len(g["rotations"])==2 for g in groups.values()),"missing rotation")
    return groups


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pdf",type=Path)
    parser.add_argument("dimensions",type=Path)
    parser.add_argument("msd2",type=Path)
    parser.add_argument("dimensions2",type=Path)
    parser.add_argument("catalog",type=Path,help="Resources/Hydcalc directory")
    args = parser.parse_args()
    root = args.catalog
    native = json.loads((root/"CurveNumbers.json").read_text(encoding="utf-8-sig"))
    registered = json.loads(gzip.decompress((root/"BB34Curves.json.gz").read_bytes()))
    last = max(int(n.split("_")[-1]) for n in [r["Number"] for r in native]+[r["curveNumber"] for r in registered] if n.startswith("BB3_"))
    known = json.loads((root/"BB3_418-PDF.json").read_text(encoding="utf-8-sig"))
    tables = {"MSD":stage_tables(args.dimensions),"MSD2":msd2_tables(args.dimensions2)}
    output = root/"MsdSheets.json.gz"
    previous = {r["originalNumber"]:r["curveNumber"] for r in json.loads(gzip.decompress(output.read_bytes()))["records"]} if output.exists() else {}
    last = max([last]+[int(n[4:]) for n in previous.values() if n.startswith("MSD-")])
    result = dict(sources={p.name:hashlib.sha256(p.read_bytes()).hexdigest()
                           for p in (args.pdf,args.dimensions,args.msd2,args.dimensions2)},records=[])
    errors = []
    def read_book(filename, dedicated):
      nonlocal last
      with pdfplumber.open(filename) as doc:
        for page in doc.pages:
            try:
                row = extract(page)
                msd2 = row["family"].startswith("MSD2")
                check(not dedicated or msd2,"wrong model in dedicated MSD2 book")
                nominal = re.match(r"\d+x\d+x[\d.]+",row["size"])[0]
                if row["size"] in ("8x10x15P","8x10x15R"):
                    nominal = "8x10x15P-R"
                suction = {"MSD":"Single","MSD-D":"Double","MSD-DD":"Dual Double","MSD2":"Single","MSD2-D":"Double"}[row["family"]]
                group = tables["MSD2" if msd2 else "MSD"].get((nominal,suction))
                check(group is not None,"missing stage table")
                row.update(sourceFile=filename.name,stageFile=(args.dimensions2 if msd2 else args.dimensions).name,
                           stages=group["stages"],stagePages=group["pages"])
                if row["originalNumber"]==known["sourceCurveNumber"] and row["rpm"]==known["rpm"]:
                    row["curveNumber"] = known["curveNumber"]
                elif row["originalNumber"] in previous:
                    row["curveNumber"] = previous[row["originalNumber"]]
                else:
                    last += 1
                    row["curveNumber"] = f"MSD-{last}"
                result["records"].append(row)
            except (ValueError,IndexError) as ex:
                errors.append((filename.name,page.page_number,str(ex)))
            finally:
                page.close()
    read_book(args.pdf,False)
    read_book(args.msd2,True)
    check(not errors, f"{len(errors)} unresolved pages: {errors}")
    latest = {(r["family"],r["size"],r["originalNumber"][:-2],r["rpm"]):r
              for r in result["records"] if r["sourceFile"]==args.msd2.name}
    for r in result["records"]:
        other = latest.get((r["family"],r["size"],r["originalNumber"][:-2],r["rpm"]))
        if other and r["sourceFile"]!=args.msd2.name:
            r["holds"].append("Earlier drawing revision; dedicated MSD2 sheet: "+other["curveNumber"]+".")
    check(len(set(r["originalNumber"] for r in result["records"]))==len(result["records"]), "duplicate source number")
    check(set(previous).issubset(r["originalNumber"] for r in result["records"]),"would drop existing sheet")
    check(len(set(r["curveNumber"] for r in result["records"]))==len(result["records"]),"duplicate assigned number")
    output.write_bytes(gzip.compress(json.dumps(result,separators=(",",":")).encode(),mtime=0))
    print(f"{len(result['records'])} sheets; last number MSD-{last}")


if __name__=="__main__":
    main()
