#!/usr/bin/env python3
"""Make the temperature test samples.

Usage:
    python make-temperature-samples.py                 # NOAA GFS 2 m temperature -> tests/Samples/gfs_t2m.grib2 + .csv
    python make-temperature-samples.py --climate       # NASA GISTEMP samples -> tests/Samples/gistemp_*

Climate (verified on 2026-12-15):
    gistemp_sample.nc.gz   The months of 1880, 1881, 2025 and January-November 2026 cut out of NASA's
                           gistemp1200_GHCNv4_ERSSTv5.nc.gz and rewritten as NetCDF classic with the same layout.
    gistemp_years.csv      200 yearly values as year,lat,lon,celsius (empty = no value), made by netCDF4 (not by the
                           C# reader) with the rule "a year's value needs at least 9 of its 12 months", and
                           the same for 2026 (11 months, three quarters rounded up = 9).
    gistemp_global.csv     NASA's own global table (GLB.Ts+dSST.csv), unchanged.
    Use --nc-gz FILE to use a copy of the full file instead of downloading it (about 26 MB).

Requires: pip install eccodes numpy netCDF4 (the climate mode needs only numpy and netCDF4)   (into a scratch folder, not the repository; run with PYTHONPATH set to it)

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
    import eccodes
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


NC_URL = "https://data.giss.nasa.gov/pub/gistemp/gistemp1200_GHCNv4_ERSSTv5.nc.gz"
TABLE_URL = "https://data.giss.nasa.gov/gistemp/tabledata_v4/GLB.Ts%2BdSST.csv"
KEEP_YEARS = (1880, 1881, 2025, 2026)


def make_climate(nc_gz=None):
    import datetime
    import gzip
    import netCDF4

    if nc_gz:
        with open(nc_gz, "rb") as f:
            raw = f.read()
    else:
        raw = get(NC_URL)
    src = netCDF4.Dataset("full", memory=gzip.decompress(raw))
    days = src["time"][:]
    epoch = datetime.date(1800, 1, 1)
    years = np.array([(epoch + datetime.timedelta(days=int(d))).year for d in days])
    keep = np.nonzero(np.isin(years, KEEP_YEARS))[0]

    tmp = os.path.join(SAMPLES, "gistemp_sample.tmp.nc")
    dst = netCDF4.Dataset(tmp, "w", format="NETCDF3_CLASSIC")
    for k, n in (("lat", 90), ("lon", 180), ("time", len(keep)), ("nv", 2)):
        dst.createDimension(k, n)
    dst.setncatts({a: src.getncattr(a) for a in src.ncattrs()})
    for name, v in src.variables.items():
        fill = getattr(v, "_FillValue", None)
        out = dst.createVariable(name, v.dtype, v.dimensions, fill_value=fill)
        out.setncatts({a: getattr(v, a) for a in v.ncattrs() if a != "_FillValue"})
        out.set_auto_maskandscale(False)
        v.set_auto_maskandscale(False)
        out[:] = v[keep] if "time" in v.dimensions else v[:]
    dst.close()
    with open(tmp, "rb") as f:
        data = f.read()
    os.remove(tmp)
    with open(os.path.join(SAMPLES, "gistemp_sample.nc.gz"), "wb") as f:
        f.write(gzip.compress(data, 9, mtime=0))

    # 200 yearly values, read back from the sample we just made, with the 9-month rule.
    chk = netCDF4.Dataset("sample", memory=data)
    chk.set_auto_maskandscale(False)
    raw16 = chk["tempanomaly"][:].astype(np.int32)
    ok = raw16 != 32767
    cdays = chk["time"][:]
    cyears = np.array([(epoch + datetime.timedelta(days=int(d))).year for d in cdays])
    lats, lons = chk["lat"][:], chk["lon"][:]
    cells = len(lats) * len(lons)
    pool = []
    for y in KEEP_YEARS:
        m = cyears == y
        count = ok[m].sum(axis=0)
        total = np.where(ok[m], raw16[m], 0).sum(axis=0)
        need = max(1, -(-3 * int(m.sum()) // 4)) if m.sum() < 12 else 9
        with np.errstate(invalid="ignore", divide="ignore"):
            mean = np.where(count >= need, total / np.maximum(count, 1) * 0.01, np.nan)
        pool.extend((y, r, c, mean[r, c]) for r in range(mean.shape[0]) for c in range(mean.shape[1]))
    with open(os.path.join(SAMPLES, "gistemp_years.csv"), "w", newline="\n") as f:
        f.write("year,lat,lon,celsius\n")
        for k in range(POINTS):
            y, r, c, v = pool[round(k * (len(pool) - 1) / (POINTS - 1))]
            f.write("%d,%s,%s,%s\n" % (y, float(lats[r]), float(lons[c]), "" if np.isnan(v) else repr(float(v))))

    with open(os.path.join(SAMPLES, "gistemp_global.csv"), "wb") as f:
        f.write(get(TABLE_URL))
    print("sample %d bytes unpacked, %d months, %d cells per map" % (len(data), len(keep), cells))


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--climate", action="store_true", help="NASA GISTEMP samples")
    ap.add_argument("--nc-gz", help="with --climate: a local copy of the full gistemp .nc.gz")
    a = ap.parse_args()
    make_climate(a.nc_gz) if a.climate else make_now()
