#!/usr/bin/env python3
"""Make the temperature test samples.

Usage:
    python make-temperature-samples.py                 # NOAA GFS 2 m temperature -> tests/Samples/gfs_t2m.grib2 + .csv
    python make-temperature-samples.py --climate       # NASA GISTEMP samples (added in Task 7; not written yet)

Requires: pip install eccodes numpy   (into a scratch folder, not the repository; run with PYTHONPATH set to it)

Now (verified on 2026-12-15):
    One GRIB2 message is cut out of the GFS 0.25 degree file with an HTTP Range request. Public, no key.
    Run 2026-12-15 12Z, forecast hour 7 (valid 19:00 UTC), record "TMP:2 m above ground" (about 0.88 MB).
    The .idx file next to the data file lists the byte offset of every record.
    The csv holds 200 evenly spaced grid points as lat,lon,celsius, read by ECMWF's eccodes (not by
    the C# decoder), so the test compares two independent readers. Longitude is 0..359.75, as in the file.
    Scan mode 0: row 0 is 90N, columns run east from 0E.
"""
import argparse
import os
import urllib.request

import eccodes
import numpy as np

BASE = "https://noaa-gfs-bdp-pds.s3.amazonaws.com/gfs.20261215/12/atmos/gfs.t12z.pgrb2.0p25.f007"
HEADERS = {"User-Agent": "EarthWatch3D/1.0.4"}
WIDTH, HEIGHT, POINTS = 1440, 721, 200
SAMPLES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "tests", "Samples")


def get(url, byte_range=None):
    h = dict(HEADERS)
    if byte_range:
        h["Range"] = "bytes=%d-%d" % byte_range
    with urllib.request.urlopen(urllib.request.Request(url, headers=h), timeout=90) as r:
        return r.read()


def make_now():
    idx = get(BASE + ".idx").decode().splitlines()
    i = next(k for k, line in enumerate(idx) if ":TMP:2 m above ground:" in line)
    start, end = int(idx[i].split(":")[1]), int(idx[i + 1].split(":")[1]) - 1
    message = get(BASE, (start, end))
    with open(os.path.join(SAMPLES, "gfs_t2m.grib2"), "wb") as f:
        f.write(message)

    handle = eccodes.codes_new_from_message(message)
    celsius = eccodes.codes_get_values(handle).reshape(HEIGHT, WIDTH) - 273.15
    total = WIDTH * HEIGHT
    with open(os.path.join(SAMPLES, "gfs_t2m.csv"), "w", newline="\n") as f:
        f.write("lat,lon,celsius\n")
        for k in range(POINTS):
            n = round(k * (total - 1) / (POINTS - 1))
            row, col = divmod(n, WIDTH)
            f.write("%s,%s,%s\n" % (90 - row * 0.25, col * 0.25, repr(float(celsius[row, col]))))
    print("%d bytes, min %.2f max %.2f C" % (len(message), celsius.min(), celsius.max()))


def make_climate():
    # Task 7 adds the NASA GISTEMP samples here.
    raise SystemExit("--climate is not written yet (Task 7).")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--climate", action="store_true", help="NASA GISTEMP samples (Task 7)")
    a = ap.parse_args()
    make_climate() if a.climate else make_now()
