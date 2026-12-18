#!/usr/bin/env python3
"""Rebuilds src/EarthWatch3D.Core/Volcanoes/holocene-volcanoes.csv from the Smithsonian
Global Volcanism Program web service (Holocene volcanoes). Python standard library only.

    python tools/make-volcano-list.py --version 5.4.1 --released 2026-11-15

Check the current version, release date and DOI on https://volcano.si.edu/gvp_cite.cfm first;
pass --doi when the DOI differs from the usual pattern. Smithsonian data is under its terms of
use (non-commercial) and is not covered by the app's MIT license.
"""
import argparse
import csv
import datetime
import json
import pathlib
import urllib.request

URL = ("https://webservices.volcano.si.edu/geoserver/GVP-VOTW/ows?service=WFS&version=1.0.0"
       "&request=GetFeature&typeName=GVP-VOTW:Smithsonian_VOTW_Holocene_Volcanoes"
       "&outputFormat=application/json")
DEFAULT_OUT = pathlib.Path(__file__).resolve().parent.parent / "src/EarthWatch3D.Core/Volcanoes/holocene-volcanoes.csv"


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--version", required=True, help="database version, e.g. 5.4.1")
    ap.add_argument("--released", required=True, help="release date, yyyy-mm-dd")
    ap.add_argument("--doi", help="DOI URL; default is derived from the version, e.g. 5.4.1 -> VOTW5-2026.5.4")
    ap.add_argument("--out", type=pathlib.Path, default=DEFAULT_OUT)
    args = ap.parse_args()

    released = datetime.date.fromisoformat(args.released)
    doi = args.doi
    if not doi:
        major, minor, _ = args.version.split(".")
        doi = f"https://doi.org/10.5479/si.GVP.VOTW{major}-{released.year}.{major}.{minor}"
    when = f"{released.day} {released:%b %Y}"
    citation = (f"Global Volcanism Program, {released.year}. Volcanoes of the World (v. {args.version}; {when}). "
                f"Distributed by Smithsonian Institution, compiled by Venzke, E. {doi}")

    with urllib.request.urlopen(URL, timeout=120) as r:
        features = json.load(r)["features"]

    rows = {}
    for f in features:
        p = f["properties"]
        rows[int(p["Volcano_Number"])] = (p["Volcano_Name"], p["Country"], p["Latitude"], p["Longitude"])

    args.out.parent.mkdir(parents=True, exist_ok=True)
    with open(args.out, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(f"# {citation}\n")
        fh.write(f"# Downloaded {datetime.date.today():%Y-%m-%d}\n")
        fh.write("# Smithsonian data under its terms of use (non-commercial); not covered by the app's MIT license\n")
        w = csv.writer(fh, lineterminator="\n")
        w.writerow(["vnum", "name", "country", "lat", "lon"])
        for vnum in sorted(rows):
            name, country, lat, lon = rows[vnum]
            w.writerow([vnum, name, country, lat, lon])
    print(f"Wrote {len(rows)} volcanoes to {args.out.name}")


if __name__ == "__main__":
    main()
