"""How the rain is spread over the rainy days at the GHCN-Daily stations of tools/ghcnd_dryspells.py, month by month,
1991-2020: the share of the days with 0.1 mm or more (measurable rain), with 1 mm or more, the share of the rainy days
under 1 mm, and the rainy days' totals at the 10th, 25th, 50th, 75th and 90th percentile over their mean. WeatherTests
daytotals prints the model's against it (EA-0094). Only these monthly numbers are used; the records are not shipped.

Usage: python -I tools/ghcnd_daytotals.py --ghcnd <ghcnd-dryspells.tsv> [--data rawdata/ghcnd] [--out tests/out/weather/ghcnd-daytotals.tsv]
"""
import argparse
import csv
import os
import sys

Y0, Y1 = 1991, 2020


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--ghcnd', required=True)
    ap.add_argument('--data', default='rawdata/ghcnd')
    ap.add_argument('--out', default='tests/out/weather/ghcnd-daytotals.tsv')
    a = ap.parse_args()
    names = {}
    with open(a.ghcnd, encoding='utf8') as f:
        for r in csv.DictReader(f, delimiter='\t'):
            names[r['id']] = r['name']
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    with open(a.out, 'w', encoding='utf8', newline='') as fo:
        w = csv.writer(fo, delimiter='\t')
        w.writerow(['name', 'id', 'month', 'days', 'rain01', 'rain1', 'under1', 'p10', 'p25', 'p50', 'p75', 'p90', 'mean'])
        for sid, name in names.items():
            path = os.path.join(a.data, 'access', sid + '.csv')
            if not os.path.exists(path):
                continue
            days = [0] * 12
            totals = [[] for _ in range(12)]
            with open(path, encoding='utf8', errors='replace', newline='') as f:
                r = csv.reader(f)
                head = next(r)
                ip, ia, idate = head.index('PRCP'), head.index('PRCP_ATTRIBUTES'), head.index('DATE')
                for rec in r:
                    if len(rec) <= max(ip, ia):
                        continue
                    y = int(rec[idate][:4])
                    if y < Y0 or y > Y1 or not rec[ip].strip():
                        continue
                    attrs = rec[ia].split(',')
                    if len(attrs) > 1 and attrs[1].strip():   # failed a quality check
                        continue
                    m = int(rec[idate][5:7]) - 1
                    days[m] += 1
                    v = int(rec[ip]) / 10
                    if v >= 0.1:
                        totals[m].append(v)
            for m in range(12):
                if days[m] < 200:
                    continue
                t = sorted(totals[m])
                n = len(t)
                mean = sum(t) / n if n else 0
                P = (lambda q: t[min(n - 1, int(q * n))] / mean if n and mean else 0)
                w.writerow([name, sid, m + 1, days[m], f'{n / days[m]:.4f}', f'{sum(1 for v in t if v >= 1) / days[m]:.4f}',
                            f'{sum(1 for v in t if v < 1) / n if n else 0:.4f}'] + [f'{P(q):.3f}' for q in (0.1, 0.25, 0.5, 0.75, 0.9)] + [f'{mean:.2f}'])
            print('done', name)
    print('wrote', a.out)


if __name__ == '__main__':
    sys.exit(main())
