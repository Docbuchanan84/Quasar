#!/usr/bin/env python3
"""Prepare the shipped surface imagery from NASA and USGS source mosaics."""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import runpy
from urllib.error import HTTPError
from urllib.request import urlopen

import numpy as np
from PIL import Image
import rasterio
from rasterio.enums import Resampling

WIDTH, HEIGHT = 4096, 2048
TILE = 512
MOSAICS = {
    "earth": "https://assets.science.nasa.gov/content/dam/science/esd/eo/images/bmng/bmng-base/january/world.200401.3x5400x2700.jpg",
    "luna": "https://pds.lroc.im-ldi.com/data/LRO-L-LROC-5-RDR-V1.0/LROLRC_2001/EXTRAS/BROWSE/WAC_GLOBAL/WAC_GLOBAL_E000N0000_016P.TIF",
    "venus": "https://planetarymaps.usgs.gov/mosaic/Venus_Magellan_C3-MDIR_Global_Mosaic_2025m.tif",
}
TREK = {
    "mars": "Mars/EQ/Mars_Viking_MDIM21_ClrMosaic_global_232m",
    "mercury": "Mercury/EQ/Mercury_MESSENGER_MDIS_Basemap_EnhancedColor_Mosaic_Global_665m",
}


def fetch(url: str, destination: Path, download: bool):
    if destination.is_file():
        return destination
    if not download:
        raise FileNotFoundError(destination)
    destination.parent.mkdir(parents=True, exist_ok=True)
    partial = destination.with_suffix(".partial")
    for attempt in range(3):
        try:
            with urlopen(url, timeout=45) as source, partial.open("wb") as target:
                while chunk := source.read(1_048_576):
                    target.write(chunk)
            partial.replace(destination)
            return destination
        except HTTPError as error:
            if error.code == 404 or attempt == 2:
                raise
        except TimeoutError:
            if attempt == 2:
                raise


def trek_mosaic(body: str, inputs: Path, download: bool):
    def get_tile(position):
        x, y = position
        uri = f"https://trek.nasa.gov/tiles/{TREK[body]}/1.0.0/default/default028mm/3/{y}/{x}.jpg"
        try:
            path = fetch(uri, inputs / body / f"{x}-{y}.jpg", download)
        except HTTPError as error:
            if error.code != 404:
                raise
            # The selected global NASA Trek levels have complete tile coverage.
            raise ValueError(f"Missing source tile {body} {x}, {y}") from error
        with Image.open(path) as tile:
            if tile.size != (256, 256):
                raise ValueError(f"Unexpected NASA Trek tile size at {path}")
            return x, y, tile.convert("RGB")

    image = Image.new("RGB", (WIDTH, HEIGHT), (21, 45, 61))
    with ThreadPoolExecutor(max_workers=8) as workers:
        for x, y, tile in workers.map(get_tile, [(x, y) for y in range(8) for x in range(16)]):
            image.paste(tile, (x * 256, y * 256))
    return image


def normalize_latitude(image, equatorial, polar, rotation):
    # WMTS rasters are planetocentric. Sample them at the renderer's
    # ellipsoid geodetic pixel centres, wrapping the longitude exactly.
    lat = np.deg2rad(90 - (np.arange(HEIGHT) + 0.5) * 180 / HEIGHT)
    lon = np.deg2rad(-180 + (np.arange(WIDTH) + 0.5) * 360 / WIDTH)
    centric = np.arctan((polar / equatorial) ** 2 * np.tan(lat))
    x = np.cos(centric)[:, None] * np.cos(lon)
    y = np.cos(centric)[:, None] * np.sin(lon)
    z = np.broadcast_to(np.sin(centric)[:, None], x.shape)
    x, y, z = np.einsum("ij,jkl->ikl", rotation, np.stack((x, y, z)))
    source_x = (0.5 + np.arctan2(y, x) / (2 * np.pi)) * WIDTH - 0.5
    source_y = np.clip((0.5 - np.arctan2(z, np.hypot(x, y)) / np.pi) * HEIGHT - 0.5, 0, HEIGHT - 1)
    west = np.floor(source_x).astype(np.int32)
    north = np.floor(source_y).astype(np.int32)
    u, v = source_x - west, source_y - north
    pixels = np.asarray(image)
    result = np.zeros(pixels.shape, dtype=np.float32)
    for dy, wy in ((0, 1 - v), (1, v)):
        for dx, wx in ((0, 1 - u), (1, u)):
            result += pixels[np.minimum(HEIGHT - 1, north + dy), (west + dx) % WIDTH] * (wy * wx)[..., None]
    return Image.fromarray(np.rint(result).astype(np.uint8))


def prepare(body: str, inputs: Path, download: bool):
    if body in TREK:
        image = trek_mosaic(body, inputs, download)
        if body == "mercury":
            return normalize_latitude(image, 2440.53, 2438.26, np.eye(3))
        frame = runpy.run_path(str(Path(__file__).with_name("Build-PlanetaryPacks.py")))["mars_body_frame"]()
        return normalize_latitude(image, 3396.19, 3376.2, frame)

    uri = MOSAICS[body]
    path = fetch(uri, inputs / (body + Path(uri).suffix.lower()), download)
    if body == "venus":
        with rasterio.open(path) as source:
            # The USGS mosaic spans -180 to +180 in the equidistant cylindrical frame.
            # Read at output size and expose absent radar coverage as the map background.
            pixels = source.read(1, out_shape=(HEIGHT, WIDTH), masked=True, resampling=Resampling.average)
            rgb = np.repeat(pixels.filled(0)[:, :, None], 3, axis=2)
            rgb[pixels.mask] = [21, 45, 61]
            return Image.fromarray(rgb)
    with Image.open(path) as image:
        if image.width < WIDTH or image.height < HEIGHT or image.width != image.height * 2:
            raise ValueError(f"Unexpected equirectangular source dimensions at {path}")
        return image.convert("RGB").resize((WIDTH, HEIGHT), Image.Resampling.LANCZOS)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("body", choices=[*MOSAICS, *TREK, "all"])
    parser.add_argument("--inputs", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--download", action="store_true")
    args = parser.parse_args()
    for body in ([*MOSAICS, *TREK] if args.body == "all" else [args.body]):
        image = prepare(body, args.inputs, args.download)
        destination = args.output / body
        destination.mkdir(parents=True, exist_ok=True)
        image.resize((2048, 1024), Image.Resampling.LANCZOS).save(destination / "overview.webp", quality=72, method=6)
        for y in range(HEIGHT // TILE):
            for x in range(WIDTH // TILE):
                image.crop((x * TILE, y * TILE, (x + 1) * TILE, (y + 1) * TILE)).save(
                    destination / f"{x}-{y}.webp", quality=76, method=6)
        print(f"{body}: {sum(f.stat().st_size for f in destination.glob('*.webp')):,} bytes", flush=True)


if __name__ == "__main__":
    main()
