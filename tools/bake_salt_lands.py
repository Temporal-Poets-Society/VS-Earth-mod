"""Bake data/salt-lands-1.bin (EA-0449, decision 0157): where salt pans and salt lakes lie, so that no green belt grows round water there.

Source: Global Lakes and Wetlands Database version 2 (Lehner et al. 2025, CC BY 4.0; assets/earth/config/wetland-attribution.txt),
"combined classes" GeoTIFFs: GLWD_v2_0_main_class, the dominant of 33 classes in each 15" pixel, 84 N to 56 S. Classes 2 "Saline lake" and
32 "Salt pan, saline/brackish wetland" are salt.

A cell of 0.1 degree is salt where it, or one of the eight round it, has more than PIXELS such pixels (6 are about 1 km2 at 40 degrees): the
salt lakes too small for the map lie among those it has.

File (little-endian): "EMSL", int32 version 1, int32 cells a degree, int32 columns, int32 rows, int32 north edge (degrees), then a brotli block
of one bit a cell, row by row from the north-west corner, the first cell in the highest bit.

    .venv\\Scripts\\python.exe -I tools\\bake_salt_lands.py <combined_classes_tif.zip> <folder for the raster> data\\salt-lands-1.bin
"""
import os, struct, sys, zipfile

import brotli
import numpy as np
import tifffile
from scipy import ndimage

VERSION, PER_DEGREE, NORTH = 1, 10, 84
SALT, PIXELS = (2, 32), 5
MAIN = 'GLWD_v2_0_combined_classes/GLWD_v2_0_main_class.tif'
SUB = 240 // PER_DEGREE              # 15" pixels to a cell

if len(sys.argv) != 4:
    sys.exit(__doc__)
raster = os.path.join(sys.argv[2], 'GLWD_v2_0_main_class.tif')
if not os.path.exists(raster):
    with zipfile.ZipFile(sys.argv[1]) as z, z.open(MAIN) as src, open(raster, 'wb') as out:
        while block := src.read(1 << 24):
            out.write(block)
with tifffile.TiffFile(raster) as tif:
    page = tif.pages[0]
    assert page.shape == (33600, 86400), page.shape
    rows, cols = page.shape[0] // SUB, page.shape[1] // SUB
    count = np.zeros((rows, cols), np.int32)
    for data, at, shape in page.segments():
        if data is None:
            continue
        y, x = np.nonzero(np.isin(data[0, :, :, 0], SALT))
        y, x = y + at[2], x + at[3]
        inside = (y < page.shape[0]) & (x < page.shape[1])
        np.add.at(count, (y[inside] // SUB, x[inside] // SUB), 1)
salt = count > PIXELS
near = ndimage.maximum_filter(salt, size=3, mode=('nearest', 'wrap'))
body = brotli.compress(np.packbits(near).tobytes(), quality=11, lgwin=22)
with open(sys.argv[3], 'wb') as out:
    out.write(b'EMSL' + struct.pack('<5i', VERSION, PER_DEGREE, cols, rows, NORTH) + body)
print(f'{int(salt.sum())} cells with salt, {int(near.sum())} with those round them, {rows} rows of {cols}; {24 + len(body)} bytes')
