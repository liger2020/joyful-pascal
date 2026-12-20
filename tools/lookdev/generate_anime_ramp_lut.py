"""Deterministic 256x32 Multi-Row Day/Sunset/Night Anime Shadow Ramp LUT generator.

Row layout in Unity texture coordinates (v = (row + 0.5) / 32.0, where row 0 is bottom):
  Band 0 (Rows  0.. 7): Day (Morning / Noon)
  Band 1 (Rows  8..15): Sunset (Golden Hour)
  Band 2 (Rows 16..23): Night (Moonlight / Indigo)
  Band 3 (Rows 24..31): Day copy (clean top-edge padding)

Material rows within each 8-row band:
  Row 0: Skin / Face (peach-coral SSS Day, golden-rose Sunset, cool-rose Night)
  Row 1: Hair / Bangs (cool indigo/violet Day, warm plum Sunset, midnight blue Night)
  Row 2: White / Light Fabric (lavender-blue Day, warm rose-lavender Sunset, moonlit blue Night)
  Row 3: Emerald / Teal Uniform (deep teal Day, warm sunset-teal Sunset, moonlit teal Night)
  Row 4: Gold / Metal / Crystal Trim (crisp metallic cel step)
  Row 5: Sheer / Silk / Soft Knit (wider soft edge with warm/cool velvet bounce)
  Row 6: Dark Leather / Boots / Tech Accessories (tight slate-navy shadow)
  Row 7: Crystal Idol / Iridescent Fabric (sapphire-cyan shadow with pearl terminator)
"""

from __future__ import annotations

import argparse
import hashlib
import math
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
DEFAULT_OUTPUT = (
    REPO_ROOT
    / "packages-shared"
    / "com.joyfulpascal.miyuki.core"
    / "Resources"
    / "Textures"
    / "MiyukiAnimeRampLut.png"
)

LUT_WIDTH = 256
LUT_HEIGHT = 32
MATERIAL_ROW_COUNT = 8

ROW_SKIN_FACE = 0
ROW_HAIR_BANGS = 1
ROW_WHITE_FABRIC = 2
ROW_EMERALD_UNIFORM = 3
ROW_GOLD_METAL = 4
ROW_SHEER_KNIT = 5
ROW_DARK_LEATHER = 6
ROW_CRYSTAL_IDOL = 7

# Each entry maps material row -> list of (u, (r, g, b)) control points in perceptual sRGB [0..1].
Stop = Tuple[float, Tuple[float, float, float]]

DAY_RAMPS: Dict[int, List[Stop]] = {
    ROW_SKIN_FACE: [
        (0.00, (0.87, 0.74, 0.76)),
        (0.32, (0.91, 0.77, 0.77)),
        (0.49, (1.00, 0.81, 0.74)),  # Genshin/HSR coral-peach SSS terminator (calibrated for linear decode)
        (0.64, (1.00, 0.94, 0.91)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_HAIR_BANGS: [
        (0.00, (0.56, 0.60, 0.80)),
        (0.36, (0.64, 0.68, 0.86)),
        (0.50, (0.78, 0.81, 0.94)),  # cool indigo-violet hair terminator (preserves sapphire depth)
        (0.62, (0.95, 0.96, 1.00)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_WHITE_FABRIC: [
        (0.00, (0.71, 0.75, 0.89)),  # clean lavender-blue fabric shadow
        (0.35, (0.76, 0.80, 0.93)),
        (0.50, (0.87, 0.89, 0.97)),
        (0.64, (0.97, 0.98, 1.00)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_EMERALD_UNIFORM: [
        (0.00, (0.48, 0.67, 0.75)),  # deep saturated teal shadow
        (0.36, (0.56, 0.75, 0.81)),
        (0.50, (0.76, 0.88, 0.88)),
        (0.63, (0.95, 0.98, 0.97)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_GOLD_METAL: [
        (0.00, (0.50, 0.44, 0.40)),
        (0.42, (0.58, 0.51, 0.44)),
        (0.50, (0.86, 0.79, 0.67)),  # crisp metallic cel step
        (0.57, (0.98, 0.96, 0.92)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_SHEER_KNIT: [
        (0.00, (0.70, 0.68, 0.79)),
        (0.30, (0.78, 0.75, 0.84)),
        (0.50, (0.91, 0.86, 0.88)),  # wider warm-mauve velvet terminator
        (0.70, (0.98, 0.97, 0.98)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_DARK_LEATHER: [
        (0.00, (0.45, 0.49, 0.62)),
        (0.38, (0.53, 0.57, 0.70)),
        (0.50, (0.74, 0.77, 0.86)),
        (0.60, (0.95, 0.96, 0.99)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
    ROW_CRYSTAL_IDOL: [
        (0.00, (0.55, 0.65, 0.87)),
        (0.35, (0.64, 0.73, 0.92)),
        (0.50, (0.85, 0.87, 0.99)),  # luminous pearl-lavender edge
        (0.64, (0.97, 0.98, 1.00)),
        (1.00, (1.00, 1.00, 1.00)),
    ],
}

SUNSET_RAMPS: Dict[int, List[Stop]] = {
    ROW_SKIN_FACE: [
        (0.00, (0.86, 0.69, 0.72)),
        (0.32, (0.91, 0.73, 0.73)),
        (0.49, (1.00, 0.77, 0.66)),  # luminous golden-rose sunset terminator (zero linear green crush)
        (0.64, (1.00, 0.92, 0.86)),
        (1.00, (1.00, 0.98, 0.94)),
    ],
    ROW_HAIR_BANGS: [
        (0.00, (0.61, 0.51, 0.71)),
        (0.36, (0.69, 0.58, 0.77)),
        (0.50, (0.86, 0.71, 0.79)),  # warm plum-violet sunset hair shift
        (0.62, (0.97, 0.93, 0.92)),
        (1.00, (1.00, 0.97, 0.94)),
    ],
    ROW_WHITE_FABRIC: [
        (0.00, (0.78, 0.70, 0.82)),  # warm rose-lavender sunset fabric shadow
        (0.35, (0.84, 0.76, 0.84)),
        (0.50, (0.96, 0.86, 0.83)),
        (0.64, (0.99, 0.96, 0.92)),
        (1.00, (1.00, 0.98, 0.94)),
    ],
    ROW_EMERALD_UNIFORM: [
        (0.00, (0.53, 0.65, 0.72)),
        (0.36, (0.62, 0.73, 0.76)),
        (0.50, (0.86, 0.84, 0.75)),  # golden-hour emerald bounce edge
        (0.63, (0.98, 0.95, 0.90)),
        (1.00, (1.00, 0.97, 0.92)),
    ],
    ROW_GOLD_METAL: [
        (0.00, (0.50, 0.37, 0.35)),
        (0.42, (0.60, 0.45, 0.39)),
        (0.50, (0.94, 0.75, 0.56)),  # glowing sunset gold step
        (0.57, (1.00, 0.93, 0.85)),
        (1.00, (1.00, 0.97, 0.91)),
    ],
    ROW_SHEER_KNIT: [
        (0.00, (0.71, 0.58, 0.69)),
        (0.30, (0.80, 0.67, 0.74)),
        (0.50, (0.96, 0.81, 0.76)),
        (0.70, (0.99, 0.94, 0.90)),
        (1.00, (1.00, 0.98, 0.94)),
    ],
    ROW_DARK_LEATHER: [
        (0.00, (0.48, 0.40, 0.54)),
        (0.38, (0.57, 0.48, 0.60)),
        (0.50, (0.80, 0.67, 0.72)),
        (0.60, (0.96, 0.91, 0.88)),
        (1.00, (1.00, 0.96, 0.92)),
    ],
    ROW_CRYSTAL_IDOL: [
        (0.00, (0.60, 0.55, 0.79)),
        (0.35, (0.70, 0.63, 0.84)),
        (0.50, (0.95, 0.81, 0.88)),
        (0.64, (0.99, 0.94, 0.94)),
        (1.00, (1.00, 0.97, 0.95)),
    ],
}

NIGHT_RAMPS: Dict[int, List[Stop]] = {
    ROW_SKIN_FACE: [
        (0.00, (0.76, 0.72, 0.87)),  # cool twilight-indigo face shadow
        (0.32, (0.82, 0.76, 0.89)),
        (0.49, (0.91, 0.80, 0.88)),  # delicate cool-rose night terminator
        (0.64, (0.96, 0.94, 0.98)),
        (1.00, (0.98, 0.98, 1.00)),
    ],
    ROW_HAIR_BANGS: [
        (0.00, (0.48, 0.56, 0.80)),
        (0.36, (0.56, 0.64, 0.86)),
        (0.50, (0.70, 0.78, 0.95)),  # moonlight-indigo hair rim
        (0.62, (0.92, 0.95, 1.00)),
        (1.00, (0.97, 0.98, 1.00)),
    ],
    ROW_WHITE_FABRIC: [
        (0.00, (0.61, 0.67, 0.86)),  # moonlit slate-indigo fabric shadow
        (0.35, (0.68, 0.74, 0.91)),
        (0.50, (0.81, 0.86, 0.97)),
        (0.64, (0.94, 0.97, 1.00)),
        (1.00, (0.97, 0.99, 1.00)),
    ],
    ROW_EMERALD_UNIFORM: [
        (0.00, (0.40, 0.57, 0.73)),
        (0.36, (0.49, 0.66, 0.80)),
        (0.50, (0.67, 0.80, 0.90)),
        (0.63, (0.91, 0.96, 0.99)),
        (1.00, (0.96, 0.99, 1.00)),
    ],
    ROW_GOLD_METAL: [
        (0.00, (0.41, 0.45, 0.61)),
        (0.42, (0.49, 0.54, 0.70)),
        (0.50, (0.75, 0.81, 0.94)),
        (0.57, (0.94, 0.96, 1.00)),
        (1.00, (0.97, 0.99, 1.00)),
    ],
    ROW_SHEER_KNIT: [
        (0.00, (0.57, 0.61, 0.80)),
        (0.30, (0.66, 0.70, 0.86)),
        (0.50, (0.81, 0.83, 0.95)),
        (0.70, (0.94, 0.96, 0.99)),
        (1.00, (0.96, 0.98, 1.00)),
    ],
    ROW_DARK_LEATHER: [
        (0.00, (0.37, 0.43, 0.62)),
        (0.38, (0.45, 0.52, 0.71)),
        (0.50, (0.65, 0.73, 0.88)),
        (0.60, (0.91, 0.95, 1.00)),
        (1.00, (0.96, 0.98, 1.00)),
    ],
    ROW_CRYSTAL_IDOL: [
        (0.00, (0.45, 0.57, 0.86)),
        (0.35, (0.55, 0.68, 0.93)),
        (0.50, (0.77, 0.87, 1.00)),  # crystalline ice-cyan night glow
        (0.64, (0.93, 0.97, 1.00)),
        (1.00, (0.96, 0.99, 1.00)),
    ],
}


def evaluate_ramp_row(stops: Sequence[Stop], width: int = LUT_WIDTH) -> np.ndarray:
    """Evaluates a single 1D color ramp with cosine easing between control points."""
    xs = np.linspace(0.0, 1.0, width, dtype=np.float32)
    row = np.zeros((width, 3), dtype=np.float32)
    for i, u in enumerate(xs):
        if u <= stops[0][0]:
            row[i] = stops[0][1]
            continue
        if u >= stops[-1][0]:
            row[i] = stops[-1][1]
            continue
        for k in range(len(stops) - 1):
            u0, c0 = stops[k]
            u1, c1 = stops[k + 1]
            if u0 <= u <= u1:
                t = (u - u0) / max(1e-6, u1 - u0)
                s = 0.5 - 0.5 * math.cos(math.pi * t)
                row[i] = (
                    c0[0] + (c1[0] - c0[0]) * s,
                    c0[1] + (c1[1] - c0[1]) * s,
                    c0[2] + (c1[2] - c0[2]) * s,
                )
                break
    return np.clip(row, 0.0, 1.0)


def build_ramp_lut_array() -> np.ndarray:
    """Returns uint8 RGB image array (32, 256, 3) with Unity row r stored at PIL row (31 - r)."""
    img = np.zeros((LUT_HEIGHT, LUT_WIDTH, 3), dtype=np.float32)
    bands = (
        (0, DAY_RAMPS),
        (8, SUNSET_RAMPS),
        (16, NIGHT_RAMPS),
        (24, DAY_RAMPS),
    )
    for base_row, ramp_map in bands:
        for mat_row in range(MATERIAL_ROW_COUNT):
            unity_row = base_row + mat_row
            pil_y = (LUT_HEIGHT - 1) - unity_row
            img[pil_y, :, :] = evaluate_ramp_row(ramp_map[mat_row], LUT_WIDTH)
    return np.clip(np.round(img * 255.0), 0, 255).astype(np.uint8)


def _deterministic_guid(seed: str) -> str:
    return hashlib.md5(seed.encode("utf-8")).hexdigest()


def _write_folder_meta_if_missing(folder: Path, seed: str) -> None:
    meta_path = folder.with_name(folder.name + ".meta")
    if meta_path.exists():
        return
    guid = _deterministic_guid(seed)
    meta_path.write_text(
        f"fileFormatVersion: 2\n"
        f"guid: {guid}\n"
        f"folderAsset: yes\n"
        f"DefaultImporter:\n"
        f"  externalObjects: {{}}\n"
        f"  userData: \n"
        f"  assetBundleName: \n"
        f"  assetBundleVariant: \n",
        encoding="utf-8",
    )


def _write_lut_texture_meta(png_path: Path) -> None:
    meta_path = png_path.with_name(png_path.name + ".meta")
    guid = _deterministic_guid("joyfulpascal.miyuki.core.MiyukiAnimeRampLut.png")
    if meta_path.exists():
        for line in meta_path.read_text(encoding="utf-8").splitlines():
            if line.startswith("guid:"):
                guid = line.split(":", 1)[1].strip()
                break
    meta_text = f"""fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 1
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 1
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 512
  textureSettings:
    serializedVersion: 2
    filterMode: 1
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: 100
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 0
  spriteTessellationMethod: 0
  spriteTessellationDetail: -1
  spriteGeometrySubdivision: -1
  textureType: 0
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 512
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Standalone
    maxTextureSize: 512
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  - serializedVersion: 4
    buildTarget: Android
    maxTextureSize: 512
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    customData: 
    physicsShape: []
    bones: []
    spriteID: 
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    spriteCustomMetadata:
      entries: []
    nameFileIdTable: {{}}
  mipmapLimitGroupName: 
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
    meta_path.write_text(meta_text, encoding="utf-8")


def generate_ramp_lut(output_path: Path = DEFAULT_OUTPUT, write_unity_metas: bool = True) -> Path:
    output_path.parent.mkdir(parents=True, exist_ok=True)
    arr = build_ramp_lut_array()
    im = Image.fromarray(arr, mode="RGB")
    im.save(output_path, format="PNG", compress_level=9)

    if write_unity_metas:
        tex_dir = output_path.parent
        res_dir = tex_dir.parent
        if res_dir.name == "Resources":
            _write_folder_meta_if_missing(res_dir, "joyfulpascal.miyuki.core.Resources")
        if tex_dir.name == "Textures":
            _write_folder_meta_if_missing(tex_dir, "joyfulpascal.miyuki.core.Resources.Textures")
        _write_lut_texture_meta(output_path)

    return output_path


def main(argv: Sequence[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Generate 256x32 Miyuki Anime Shadow Ramp LUT.")
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    parser.add_argument("--no-meta", action="store_true", help="Skip generating Unity .meta files.")
    args = parser.parse_args(argv)
    out = generate_ramp_lut(args.output, write_unity_metas=not args.no_meta)
    print(f"[LookDev] Generated {out} ({LUT_WIDTH}x{LUT_HEIGHT}, 8 materials x 3 time-of-day bands)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
