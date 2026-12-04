#!/usr/bin/env python3
"""Build versioned Quasar geography anchor packs from archived survey products."""
from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import math
import shutil
import tempfile
import urllib.request
from dataclasses import dataclass
from pathlib import Path

import numpy as np

TILE_SIZE = 256
NO_DATA = np.iinfo(np.int32).min
PDS = "https://pds-geosciences.wustl.edu/mgs/urn-nasa-pds-mgs_mola_topography_derived/meg016/"
USGS = "https://planetarymaps.usgs.gov/mosaic/"
NOAA = "https://www.ngdc.noaa.gov/mgg/global/relief/ETOPO2022/data/60s/"
NATURAL_EARTH = "https://naturalearth.s3.amazonaws.com/10m_physical/"
EARTH_RIVERS = "ne_10m_rivers_lake_centerlines.zip"


@dataclass(frozen=True)
class Survey:
    pack: str
    dimension: tuple[int, int]
    resolution_km: float
    source: str
    source_url: str
    datum: str
    inputs: tuple[str, ...]


MOLA_INPUTS = ("megt90n000eb.img", "mega90n000eb.img", "megc90n000eb.img")
EARTH_HYDROGRAPHY = (
    "ne_10m_ocean.zip",
    "ne_10m_lakes.zip",
    "ne_10m_glaciated_areas.zip",
    "ne_10m_antarctic_ice_shelves_polys.zip",
)
SURVEYS = {
    "mars": Survey(
        "mars-mola16-v1", (5760, 2880), 3.70446,
        "NASA PDS Mars Global Surveyor MOLA MEGDR v2.0, MEG016",
        "https://pds-geosciences.wustl.edu/missions/mgs/megdr.html",
        "Mars GMM3 areoid",
        tuple(PDS + name for name in MOLA_INPUTS),
    ),
    "earth": Survey(
        "earth-etopo60-v1", (4320, 2160), 9.2766,
        "NOAA ETOPO 2022 v1 (60 arc-second surface, bedrock and geoid), averaged to 5 arc minutes; Natural Earth 1:10m",
        "https://www.ncei.noaa.gov/products/etopo-global-relief-model",
        "EGM2008 geoid",
        tuple(NOAA + f"60s_{folder}_gtif/ETOPO_2022_v1_60s_N90W180_{layer}.tif" for folder, layer in (
            ("surface_elev", "surface"), ("bed_elev", "bed"), ("geoid", "geoid"),
        )) + tuple(NATURAL_EARTH + name for name in (*EARTH_HYDROGRAPHY, EARTH_RIVERS)),
    ),
    "mercury": Survey(
        "mercury-messenger-v1", (5760, 2880), 2.66097,
        "USGS MESSENGER MDIS Global DEM v2, averaged to 16 samples per degree",
        "https://astrogeology.usgs.gov/search/map/mercury_messenger_global_dem_665m",
        "Mercury 2,439.4 km reference sphere",
        (USGS + "Mercury_Messenger_USGS_DEM_Global_665m_v2.tif",),
    ),
    "venus": Survey(
        "venus-magellan-v1", (4096, 2048), 30.0,
        "USGS Magellan Global Topographic Data Record v2, averaged to about 9.3 km posts",
        "https://astrogeology.usgs.gov/search/map/venus_magellan_global_topography_4641m",
        "Venus 6,051 km reference sphere",
        (USGS + "Venus_Magellan_Topography_Global_4641m_v02.tif",),
    ),
}
# The authoring release pins the actual published bytes. Update the associated
# pack ID if a source or the normalization changes.
INPUT_SHA256 = {
    "megt90n000eb.img": "d18d9b9ab8c5516d02e157dd2cde0f1d0d160c21940e953ba22391269a545e7b",
    "mega90n000eb.img": "e80333b01489e66ebf20ac83ec7e130bd5a03f0c3f98f8f7b8d5c054cd6ad239",
    "megc90n000eb.img": "9a300c6cd9f5a282ae31299be228ea2e75993049e88c9f6ab69a84f4db5f01d7",
    "ETOPO_2022_v1_60s_N90W180_surface.tif": "9d27d4b8ea8e76977e2988bca667d7c8fa68b927355feffcddd6b4875a7fd08e",
    "ETOPO_2022_v1_60s_N90W180_bed.tif": "a2cc72f8a4292dee928f439069457cdefc1fba319876807c626edce40258ba7a",
    "ETOPO_2022_v1_60s_N90W180_geoid.tif": "7e93f8f14a0030207228af68be37b27d7f8cdfb5ab71fe1393e121fc45adfa3f",
    "Mercury_Messenger_USGS_DEM_Global_665m_v2.tif": "defce776241dcaf44cb0f081ee508c17dbea28aa5a22880bf7a5e8c25f96cbea",
    "Venus_Magellan_Topography_Global_4641m_v02.tif": "92dd2c8850b128f9dcceb400f1367e3df96229f5309840fee4275b74f192ea11",
    "ne_10m_ocean.zip": "db626fcd5d50b096b156c78a2cc95011b39f32a61b4e47d147e3f7a77b8b2719",
    "ne_10m_lakes.zip": "0803a06f9c3cb4671d89b68c48b142aad9366ba40f665245e12a913fbc61722a",
    "ne_10m_rivers_lake_centerlines.zip": "ded71b01870855ccfe19b51f2ec14c9bb48fae23c0e9f3c11974d426433b5c38",
    "ne_10m_glaciated_areas.zip": "de6ff396ab7eee8cbe2146030cc29278ef67c468e5675c748b1372e241ecbbff",
    "ne_10m_antarctic_ice_shelves_polys.zip": "1d421d2487e2721a6e0aee8187e008c9bd8f0adbf4a5297b8503f7bf3c30b04d",
}


def load_inputs(folder: Path, survey: Survey, download: bool) -> tuple[list[Path], list[dict]]:
    paths = []
    provenance = []
    for url in survey.inputs:
        path = folder / url.rsplit("/", 1)[1]
        if download and not path.exists():
            path.parent.mkdir(parents=True, exist_ok=True)
            print(f"Fetching {url}", flush=True)
            with tempfile.NamedTemporaryFile(dir=folder, suffix=".partial", delete=False) as tmp:
                temporary_path = Path(tmp.name)
                try:
                    with urllib.request.urlopen(url, timeout=120) as response:
                        shutil.copyfileobj(response, tmp, length=1024 * 1024)
                except Exception:
                    tmp.close()
                    temporary_path.unlink()
                    raise
            if path.exists():
                temporary_path.unlink()
            else:
                temporary_path.rename(path)
        if not path.is_file():
            raise ValueError(f"Missing {path}. Obtain {url} or rerun with --download.")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        pinned = INPUT_SHA256.get(path.name)
        if pinned and digest != pinned:
            raise ValueError(f"Source checksum mismatch for {path}: received {digest}, expected {pinned}.")
        paths.append(path)
        provenance.append({"file": path.name, "url": url, "sha256": digest})
    return paths, provenance


def matrix_from_pole(ra: float, dec: float, meridian: float) -> np.ndarray:
    ra, dec, meridian = np.deg2rad([ra, dec, meridian])
    pole = np.array([np.cos(dec) * np.cos(ra), np.cos(dec) * np.sin(ra), np.sin(dec)])
    node = np.array([-np.sin(ra), np.cos(ra), 0.0])
    prime = np.cos(meridian) * node + np.sin(meridian) * np.cross(pole, node)
    return np.stack((prime, np.cross(pole, prime), pole), axis=1)


def mars_body_frame() -> np.ndarray:
    # The archive uses IAU 2000. Compare axes at Quasar's Sol epoch, J2000 + TDB
    # 9808.5 days, after bringing the source J2000 basis into Quasar's ecliptic.
    days = 2461353.5 - 2451545.0
    centuries = days / 36525.0
    source = matrix_from_pole(
        317.68143 - 0.1061 * centuries, 52.88650 - 0.0609 * centuries,
        (176.630 + 350.89198226 * days) % 360.0,
    )
    obliquity = np.deg2rad(84381.448 / 3600.0)
    obliquity_sine = np.sin(obliquity)
    obliquity_cosine = np.cos(obliquity)
    equatorial_to_ecliptic = np.array(
        [[1.0, 0.0, 0.0], [0.0, obliquity_cosine, obliquity_sine], [0.0, -obliquity_sine, obliquity_cosine]],
    )
    source = equatorial_to_ecliptic @ source

    # The canonical axes come from Quasar.Simulation/SolarSystem.Physical.cs.
    prime = np.array([0.850285022910338, -0.284938801630324, -0.442521478732774])
    pole = np.array([0.446122983923873, -0.055935579519091, 0.893221973620624])
    target = np.stack((prime, np.cross(pole, prime), pole), axis=1)
    return source.T @ target


@dataclass(frozen=True)
class RadialSurface:
    named: np.ndarray
    radius: np.ndarray
    evidence: np.ndarray
    centre_longitude: float
    a_metres: float
    b_metres: float
    target_to_source: np.ndarray

    def source_samples(self, points: np.ndarray):
        """Bilinear sample native radial data with explicit modulo longitude."""
        src_x, src_y, src_z = np.einsum("ij,jkl->ikl", self.target_to_source, points)
        latitude = np.rad2deg(np.arctan2(src_z, np.hypot(src_x, src_y)))
        longitude = np.rad2deg(np.arctan2(src_y, src_x))

        height, width = self.named.shape
        x = ((longitude - self.centre_longitude + 180.0) % 360.0) / 360.0 * width - 0.5
        y = np.clip((90.0 - latitude) / 180.0 * height - 0.5, 0.0, height - 1.0)

        left = np.floor(x).astype(np.int32)
        north = np.floor(y).astype(np.int32)
        fx = x - left
        fy = y - north
        right = (left + 1) % width
        left %= width
        south = np.minimum(north + 1, height - 1)
        interpolated = np.zeros(latitude.shape, dtype=bool)
        missing = np.zeros(latitude.shape, dtype=bool)
        sampled_radius = np.zeros(latitude.shape, dtype=np.float64)
        sampled_height = np.zeros(latitude.shape, dtype=np.float64)
        for row, column, weight in (
            (north, left, (1.0 - fx) * (1.0 - fy)),
            (north, right, fx * (1.0 - fy)),
            (south, left, (1.0 - fx) * fy),
            (south, right, fx * fy),
        ):
            evidence = self.evidence[row, column]
            missing |= (weight > 1e-10) & (evidence == 0)
            interpolated |= (weight > 1e-10) & (evidence == 2)
            sampled_radius += weight * self.radius[row, column]
            sampled_height += weight * self.named[row, column]
        evidence = np.where(missing, 0, np.where(interpolated, 2, 1)).astype(np.uint8)
        return sampled_radius, sampled_height, evidence

    def at(self, _: slice, __: slice, latitude: np.ndarray, longitude: np.ndarray) -> dict:
        """Intersect geodetic up with the source's radial surface."""
        phi, lam = np.meshgrid(np.deg2rad(latitude), np.deg2rad(longitude), indexing="ij")
        cosine = np.cos(phi)
        sine = np.sin(phi)
        e2 = 1.0 - (self.b_metres / self.a_metres) ** 2
        n = self.a_metres / np.sqrt(1.0 - e2 * sine ** 2)
        up = np.stack((cosine * np.cos(lam), cosine * np.sin(lam), sine))
        base = up * n
        base[2] *= 1.0 - e2
        height = np.zeros(phi.shape, dtype=np.float64)
        for _ in range(3):
            point = base + up * height
            radius, _, evidence = self.source_samples(point)
            length = np.linalg.norm(point, axis=0)
            derivative = np.sum(point * up, axis=0) / length
            height += np.where(evidence == 0, 0.0, (radius - length) / derivative)

        point = base + up * height
        radius, named, evidence = self.source_samples(point)
        if np.any((evidence != 0) & (np.abs(radius - np.linalg.norm(point, axis=0)) > 0.1)):
            raise ValueError("Radial to geodetic conversion did not converge to one decimetre.")
        return {"named": named, "ellipsoid": height, "evidence": evidence}


def mars_surface(paths: list[Path]) -> RadialSurface:
    native_shape = 2880, 5760
    for path in paths:
        if path.stat().st_size != math.prod(native_shape) * 2:
            raise ValueError(f"Unexpected NASA PDS MEG016 file size for {path}.")

    terrain, areoid, count = [np.memmap(p, mode="r", dtype=">i2", shape=native_shape) for p in paths]
    # Topography is the median in each cell. Build its radius with the matching
    # areoid, rather than importing the independent mean-radius statistic.
    if np.count_nonzero(count > 0) < count.size // 2 or int(np.min(terrain)) < -9000 or int(np.max(terrain)) > 24000:
        raise ValueError("NASA PDS MEG016 source thresholds failed. Check units and endianness.")
    radius = np.asarray(terrain, dtype=np.int32) + np.asarray(areoid, dtype=np.int32) + 3_396_000
    return RadialSurface(terrain, radius, np.where(count > 0, 1, 2).astype(np.uint8),
                         180.0, 3_396_190.0, 3_376_200.0, mars_body_frame())


def averaged_tiff(path: Path, native: tuple[int, int], shape: tuple[int, int], *,
                   scale: float | None = None, reference_radius: float | None = None,
                   central_meridian: float | None = None, preserve_gaps: bool = False) -> np.ndarray:
    import rasterio
    from rasterio.enums import Resampling

    with rasterio.open(path) as dataset:
        if (dataset.width, dataset.height) != native or dataset.count != 1:
            raise ValueError(f"{path}: unexpected GeoTIFF dimensions or multiple bands.")
        if scale is not None and not math.isclose(dataset.scales[0], scale):
            raise ValueError(f"{path}: unexpected elevation scale {dataset.scales[0]}.")
        if reference_radius is None:
            is_global_wgs84 = dataset.crs.to_epsg() in (4326, 9518) and np.allclose(dataset.bounds, (-180, -90, 180, 90))
            if not is_global_wgs84:
                raise ValueError(f"{path}: unexpected ETOPO horizontal frame.")
        else:
            projected_half_width = np.pi * reference_radius
            expected_bounds = (-projected_half_width, -projected_half_width / 2.0,
                               projected_half_width, projected_half_width / 2.0)
            crs = dataset.crs.to_dict()
            if (crs.get("proj") != "eqc" or not math.isclose(float(crs.get("lon_0", float("nan"))), central_meridian)
                    or not np.allclose(dataset.bounds, expected_bounds, atol=250, rtol=0)):
                raise ValueError(f"{path}: unexpected geographic extent or equirectangular registration.")
        if preserve_gaps:
            # Every native source cell must contribute. A partially surveyed
            # 2x2 block is not silently presented as having uniform coverage.
            native_values = dataset.read(1, out_dtype=np.float32, masked=True).filled(np.nan)
            height, width = shape
            raw = native_values.reshape(height, dataset.height // height, width, dataset.width // width)
            return raw.mean(axis=(1, 3)) * dataset.scales[0] + dataset.offsets[0]
        raw = dataset.read(1, out_shape=shape, out_dtype=np.float32, masked=True, resampling=Resampling.average)
        return raw.filled(np.nan) * dataset.scales[0] + dataset.offsets[0]


def radial_tiff_surface(path: Path, body: str, dimension: tuple[int, int]) -> RadialSurface:
    if body == "mercury":
        dimensions, source_zero, scale, meridian, a, b = (23040, 11520), 2_439_400.0, 0.5, 180.0, 2_440_530.0, 2_438_260.0
    else:
        dimensions, source_zero, scale, meridian, a, b = (8192, 4096), 6_051_000.0, 1.0, 0.0, 6_051_800.0, 6_051_800.0
    named = averaged_tiff(path, dimensions, dimension[::-1], scale=scale,
                          reference_radius=source_zero, central_meridian=meridian, preserve_gaps=body == "venus")
    # Using each archive's named meridian as aligned to Quasar's declared axes.
    # These are compact planning inputs, with no claim of local geodetic control.
    valid = np.isfinite(named)
    named = np.where(valid, named, 0.0)
    return RadialSurface(named, named.astype(np.float64) + source_zero, valid.astype(np.uint8),
                         meridian, a, b, np.eye(3))


def earth_hydrography(paths: list[Path], dimension: tuple[int, int]) -> np.ndarray:
    import shapefile
    from rasterio.features import rasterize
    from rasterio.transform import from_bounds

    width, height = dimension
    features = []
    for path, classification in zip(paths, (2, 3, 4, 5), strict=True):
        with shapefile.Reader(str(path)) as source:
            if classification == 2:
                for ocean in source.iterShapes():
                    # Natural Earth keeps the Caspian as a disconnected component
                    # of the ocean feature. Preserve its footprint and classify it
                    # as inland water, where the marine geoid level does not apply.
                    geometry = ocean.__geo_interface__
                    polygons = geometry["coordinates"] if geometry["type"] == "MultiPolygon" else [geometry["coordinates"]]
                    for rings in polygons:
                        longitude, latitude = zip(*rings[0])
                        caspian = 46 < min(longitude) < max(longitude) < 55 and 36 < min(latitude) < max(latitude) < 48
                        features.append(({"type": "Polygon", "coordinates": rings}, 3 if caspian else 2))
            elif classification == 3:
                for lake in source.iterShapeRecords():
                    water_class = 8 if lake.record.as_dict().get("name") == "Lake Erie" else classification
                    features.append((lake.shape.__geo_interface__, water_class))
            else:
                features.extend((shape.__geo_interface__, classification) for shape in source.iterShapes())
    # Rasterize explicit masks in increasing display priority. Geometry thinner
    # than one cell is omitted so lines cannot imply a cell-wide liquid surface.
    return rasterize(features, out_shape=(height, width), dtype="uint8",
                     transform=from_bounds(-180, -90, 180, 90, width, height), fill=1)


def major_earth_rivers(path: Path) -> bytes:
    import shapefile

    rivers = []
    with shapefile.Reader(str(path)) as source:
        for feature in source.iterShapeRecords():
            properties = feature.record.as_dict()
            name = properties["name_en"] or properties["name"]
            if (not name or properties["featurecla"] not in ("River", "River (Intermittent)")
                    or properties["scalerank"] > 5):
                continue
            shape = feature.shape
            boundaries = [*shape.parts, len(shape.points)]
            for start, stop in zip(boundaries, boundaries[1:]):
                coordinates = [[round(lon, 4), round(lat, 4)] for lon, lat in shape.points[start:stop]]
                if len(coordinates) >= 2:
                    rivers.append({"name": name, "coordinates": coordinates})
    if not rivers:
        raise ValueError("Natural Earth major river inventory is empty.")
    return json.dumps(rivers, ensure_ascii=True, separators=(",", ":")).encode("utf-8")


def write_gzip(path: Path, data: bytes):
    with path.open("wb") as stream:
        with gzip.GzipFile(filename="", fileobj=stream, mode="wb", compresslevel=5, mtime=0) as encoded:
            encoded.write(data)


def earth_surface(paths: list[Path], dimension: tuple[int, int]):
    planes = [averaged_tiff(path, (21600, 10800), dimension[::-1]) for path in paths[:3]]
    surface, bed, geoid = planes
    hydro = earth_hydrography(paths[3:-1], dimension)
    valid = np.isfinite(surface) & np.isfinite(geoid)
    bed_valid = np.isfinite(bed) & np.isfinite(geoid)
    block = {
        "named": surface,
        "ellipsoid": surface + geoid,
        "evidence": valid.astype(np.uint8),
        "bedrock": np.where(bed_valid, bed + geoid, np.nan),
        "hydrography": hydro,
    }
    return lambda rows, columns, _latitude, _longitude: {name: plane[rows, columns] for name, plane in block.items()}


def decimetres(metres: np.ndarray, valid: np.ndarray):
    scaled = np.rint(np.where(valid, metres, 0.0) * 10.0)
    if np.any((scaled <= NO_DATA) | (scaled > np.iinfo(np.int32).max)):
        raise ValueError("Terrain sample exceeds signed 32-bit decimetres.")
    return np.where(valid, scaled, NO_DATA).astype("<i4")


def write_pack(body: str, survey: Survey, paths: list[Path], source_files: list[dict], staging: Path) -> dict:
    width, height = survey.dimension
    earth = body == "earth"
    if earth:
        sampler = earth_surface(paths, survey.dimension)
    elif body == "mars":
        sampler = mars_surface(paths).at
    else:
        sampler = radial_tiff_surface(paths[0], body, survey.dimension).at

    fields = [("named", "<i4"), ("ellipsoid", "<i4"), ("evidence", "u1")]
    if earth:
        fields.extend([("bedrock", "<i4"), ("hydrography", "u1")])

    manifest = {
        "id": survey.pack,
        "bodyId": f"planet-{body}",
        "source": survey.source,
        "sourceUrl": survey.source_url,
        "datum": survey.datum,
        "width": width,
        "height": height,
        "tileSize": TILE_SIZE,
        "effectiveResolutionKm": survey.resolution_km,
        "hasBedrock": earth,
        "hasHydrology": earth,
        "sourceFiles": source_files,
        "tileHashes": {},
    }
    if body == "mars":
        manifest["verticalUncertaintyMetres"] = 3.0
    for tile_y, start_y in enumerate(range(0, height, TILE_SIZE)):
        stop_y = min(start_y + TILE_SIZE, height)
        latitudes = 90.0 - (np.arange(start_y, stop_y) + 0.5) * 180.0 / height
        for tile_x, start_x in enumerate(range(0, width, TILE_SIZE)):
            stop_x = min(start_x + TILE_SIZE, width)
            longitudes = (np.arange(start_x, stop_x) + 0.5) * 360.0 / width - 180.0
            pixels = sampler(slice(start_y, stop_y), slice(start_x, stop_x), latitudes, longitudes)
            valid = pixels["evidence"] != 0
            tile = np.zeros((TILE_SIZE, TILE_SIZE), dtype=fields)
            for name in ("named", "ellipsoid"):
                tile[name].fill(NO_DATA)
                tile[name][:len(latitudes), :len(longitudes)] = decimetres(pixels[name], valid)
            if earth:
                tile["bedrock"].fill(NO_DATA)
                tile["bedrock"][:len(latitudes), :len(longitudes)] = decimetres(pixels["bedrock"], np.isfinite(pixels["bedrock"]))
                tile["hydrography"][:len(latitudes), :len(longitudes)] = pixels["hydrography"]
            tile["evidence"][:len(latitudes), :len(longitudes)] = pixels["evidence"]

            name = f"{tile_x}-{tile_y}.bin.gz"
            data = tile.tobytes()
            manifest["tileHashes"][name] = hashlib.sha256(data).hexdigest()
            write_gzip(staging / name, data)

    if earth:
        rivers = major_earth_rivers(paths[-1])
        write_gzip(staging / "rivers.json.gz", rivers)
        manifest["riversHash"] = hashlib.sha256(rivers).hexdigest()

    canonical_manifest = json.dumps(manifest, ensure_ascii=True, sort_keys=True, separators=(",", ":"))
    manifest["contentHash"] = hashlib.sha256(canonical_manifest.encode("utf-8")).hexdigest()
    (staging / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    return manifest


def verify_pack(path: Path, survey: Survey) -> None:
    manifest = json.loads((path / "manifest.json").read_text(encoding="utf-8"))
    manifest_hash = manifest.pop("contentHash")
    canonical_manifest = json.dumps(manifest, ensure_ascii=True, sort_keys=True, separators=(",", ":"))
    if hashlib.sha256(canonical_manifest.encode("utf-8")).hexdigest() != manifest_hash:
        raise ValueError(f"{path}: manifest checksum mismatch.")
    width, height = survey.dimension
    expected_names = {f"{x}-{y}.bin.gz" for y in range(math.ceil(height / TILE_SIZE))
                      for x in range(math.ceil(width / TILE_SIZE))}
    if (manifest["id"] != survey.pack or manifest["width"] != width or manifest["height"] != height
            or manifest["tileSize"] != TILE_SIZE or set(manifest["tileHashes"]) != expected_names):
        raise ValueError(f"{path}: incomplete or unexpected tile inventory.")
    pixel_size = 9 + (4 if manifest["hasBedrock"] else 0) + (1 if manifest["hasHydrology"] else 0)
    byte_count = TILE_SIZE * TILE_SIZE * pixel_size
    for name, digest in manifest["tileHashes"].items():
        with gzip.open(path / name, "rb") as stream:
            tile = stream.read(byte_count + 1)
        if len(tile) != byte_count or hashlib.sha256(tile).hexdigest() != digest:
            raise ValueError(f"{path / name}: tile size or checksum mismatch.")
    if "riversHash" in manifest:
        with gzip.open(path / "rivers.json.gz", "rb") as stream:
            rivers_hash = hashlib.file_digest(stream, "sha256").hexdigest()
        if rivers_hash != manifest["riversHash"]:
            raise ValueError(f"{path / 'rivers.json.gz'}: river geometry checksum mismatch.")
    print(f"Verified {path}: {len(expected_names)} tiles, {manifest_hash}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("body", choices=[*SURVEYS, "all"])
    parser.add_argument("--inputs", type=Path, help="Root with source files in one subfolder per body.")
    parser.add_argument("--output", required=True, type=Path, help="Existing or new external directory for built packs.")
    parser.add_argument("--download", action="store_true", help="Fetch any missing pinned upstream inputs.")
    parser.add_argument("--verify", action="store_true", help="Verify an existing pack without changing it.")
    args = parser.parse_args()
    if not args.verify and args.inputs is None:
        parser.error("--inputs is required when building a pack.")

    if not args.verify:
        args.output.mkdir(exist_ok=True, parents=True)
    bodies = SURVEYS if args.body == "all" else [args.body]
    for body in bodies:
        survey = SURVEYS[body]
        destination = args.output / survey.pack
        if args.verify:
            verify_pack(destination, survey)
            continue
        if destination.exists():
            parser.error(f"Pack already exists at {destination}. Build into a fresh output directory.")
        paths, source_files = load_inputs(args.inputs / body, survey, args.download)
        with tempfile.TemporaryDirectory(prefix=f"{survey.pack}-", dir=args.output) as scratch:
            staging = Path(scratch) / survey.pack
            staging.mkdir()
            manifest = write_pack(body, survey, paths, source_files, staging)
            staging.rename(destination)
        size = sum(path.stat().st_size for path in destination.iterdir())
        print(f"{destination}: {len(manifest['tileHashes'])} tiles, {size:,} bytes, {manifest['contentHash']}", flush=True)


if __name__ == "__main__":
    main()
