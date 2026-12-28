"""The target for Earth's rainy days (weather rules 10, EA-0094): the share of each month's days with 0.1 mm or more of
precipitation, 1991-2020, from CRU TS 4.08's wet-day frequency ("wet", Climatic Research Unit, University of East Anglia;
Harris et al. 2020, doi:10.1038/s41597-020-0453-3; Open Government Licence v3), averaged onto a coarse land grid.

Writes a plain table (lat, lon, month, share, the share of 0.5° land cells in the coarse cell) that WeatherTests wetbake
reads to fit the rain field's shower share cell by cell and month by month, so that the model's rainy days come out as
CRU's; WeatherTests writes the shipped file (earthdata/weatherwetdays.bin). Also prints CRU's share at the GHCN-Daily
stations of tools/ghcnd_daytotals.py beside theirs, to check the source.

Usage: python -I tools/bake_wetdays.py --cru <folder with cru_ts4.08.*.wet.dat.nc.gz> --step 2 --out <wetdays.tsv>
  [--ghcnd-daytotals <ghcnd-daytotals.tsv> --ghcnd <ghcnd-dryspells.tsv>]
"""
import argparse
import csv
import gzip
import math
import os
import sys
import tempfile

import numpy as np
from scipy.io import netcdf_file

DAYS = np.array([31, 28.25, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31])


def climatology(folder):
    """Mean wet days per month (12, 360, 720), 1991-2020, NaN over the sea."""
    total = np.zeros((12, 360, 720))
    count = np.zeros((12, 360, 720))
    for decade in ('1991.2000', '2001.2010', '2011.2020'):
        path = os.path.join(folder, f'cru_ts4.08.{decade}.wet.dat.nc.gz')
        with tempfile.NamedTemporaryFile(suffix='.nc', delete=False) as tmp:
            with gzip.open(path, 'rb') as g:
                while True:
                    b = g.read(1 << 24)
                    if not b:
                        break
                    tmp.write(b)
            name = tmp.name
        try:
            with netcdf_file(name, 'r', mmap=False) as nc:
                v = nc.variables['wet']
                data = np.array(v.data, dtype=np.float64)
                fill = getattr(v, '_FillValue', None) or getattr(v, 'missing_value', None)
                lat = np.array(nc.variables['lat'].data)
        finally:
            os.remove(name)
        if fill is not None:
            data[data == fill] = np.nan
        data[data > 40] = np.nan
        if lat[0] < lat[-1]:          # north at the top
            data = data[:, ::-1, :]
        for t in range(data.shape[0]):
            m = t % 12
            ok = ~np.isnan(data[t])
            total[m][ok] += data[t][ok]
            count[m][ok] += 1
        print('read', decade, data.shape)
    with np.errstate(invalid='ignore'):
        return np.where(count > 0, total / count, np.nan)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--cru', required=True)
    ap.add_argument('--step', type=float, default=2.0)
    ap.add_argument('--out', required=True)
    ap.add_argument('--ghcnd-daytotals')
    ap.add_argument('--ghcnd')
    a = ap.parse_args()
    clim = climatology(a.cru)
    share = clim / DAYS[:, None, None]
    k = int(round(a.step / 0.5))
    rows = []
    for r0 in range(0, 360, k):
        for c0 in range(0, 720, k):
            block = share[:, r0:r0 + k, c0:c0 + k]
            land = ~np.isnan(block[0])
            if land.sum() == 0:
                continue
            lat = 90 - (r0 + k / 2) * 0.5
            lon = -180 + (c0 + k / 2) * 0.5
            for m in range(12):
                v = np.nanmean(block[m])
                rows.append((lat, lon, m + 1, v, land.sum() / (k * k)))
    with open(a.out, 'w', encoding='utf8', newline='') as f:
        w = csv.writer(f, delimiter='\t')
        w.writerow(['lat', 'lon', 'month', 'share', 'land'])
        for row in rows:
            w.writerow([f'{row[0]:.2f}', f'{row[1]:.2f}', row[2], f'{row[3]:.4f}', f'{row[4]:.3f}'])
    print('wrote', a.out, len(rows) // 12, 'land cells of', a.step, 'degrees')
    if a.ghcnd_daytotals and a.ghcnd:
        place = {}
        with open(a.ghcnd, encoding='utf8') as f:
            for r in csv.DictReader(f, delimiter='\t'):
                place[r['name']] = (float(r['lat']), float(r['lon']))
        diffs = []
        with open(a.ghcnd_daytotals, encoding='utf8') as f:
            for r in csv.DictReader(f, delimiter='\t'):
                if r['name'] not in place:
                    continue
                la, lo = place[r['name']]
                i, j = int((90 - la) / 0.5), int((lo + 180) / 0.5)
                cru = share[int(r['month']) - 1, min(359, i), min(719, j)]
                if not math.isnan(cru):
                    diffs.append((r['name'], int(r['month']), float(r['rain01']), cru))
        d = np.array([x[3] - x[2] for x in diffs])
        print(f'CRU against GHCN-Daily 0.1 mm days at {len(diffs)} station-months: bias {100 * d.mean():+.1f} points, rms {100 * math.sqrt((d * d).mean()):.1f}')
        for name in ('Kansas City', 'Tokyo', 'Perth', 'Cape Town', 'Santiago', 'London', 'Oklahoma City', 'Singapore'):
            s = [x for x in diffs if x[0] == name]
            if s:
                print(f'  {name:14} GHCN ' + ' '.join(f'{100 * x[2]:3.0f}' for x in s) + '\n  ' + ' ' * 14 + ' CRU ' + ' '.join(f'{100 * x[3]:3.0f}' for x in s))


if __name__ == '__main__':
    sys.exit(main())
