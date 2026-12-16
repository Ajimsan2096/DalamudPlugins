#!/usr/bin/env python3
"""Builds Skin Studio's wet skin patterns (assets/SkinStudio/wet) from the "Drenched - TBSE 7.0" customiser kits.

Drenched (wet skin for TBSE) is by Silentbunny (https://ko-fi.com/silentbunny), used with permission and credit.

    python3 scripts/make_wet_assets.py "Drenched TBSE Retexture Mask kit.psd" "Drenched TBSE Normal kit.psd" assets/SkinStudio/wet

Needs psd-tools, numpy and Pillow. What it writes, all at the kits' full size (4096) unless said:

- mask_v1 … mask_v6.png: how wet each texel of the TBSE body texture is (white = fully wet), grey. In the kit every
  variant is one layer of a single colour (R 255, G 0, B 246) whose alpha is the pattern, painted over the base mask;
  Skin Studio paints the same colour by this coverage. Option V5 of the published mod is V2 (at its layer's 75 %)
  with V5 over it: the two are joined (same colour, so 1 − (1 − a)(1 − b) gives the same result).
- mask_drips.png: the separate drips layer.
- normal_v1.png, normal_v2.png: the relief of the drips (more, less) with their coverage in alpha.
- tile_mask_v1 … v6.png and tile_normal_v1, v2.png: a tall piece of each, cut from the middle of a leg where the
  pattern runs straight down, made seamless so it repeats over any body (female bodies, other UV layouts, the face).
- uniform.png: a small white picture (wet all over, by the layer's opacity).
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image
from psd_tools import PSDImage

SIZE = 4096
# The piece of the texture the tiles are cut from: inside the left leg island of the TBSE layout, where the
# streaks run along the leg (down the texture = down the body). x, y, width, height in texels.
TILE = (1024, 1792, 768, 1536)


def layers(psd):
    return {l.name.strip(): l for l in psd.descendants() if not l.is_group()}


def full(layer):
    """The layer's pixels on the whole canvas (RGBA floats 0–1), with its opacity in the alpha."""
    im = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    im.paste(layer.topil().convert("RGBA"), (layer.left, layer.top))
    a = np.asarray(im).astype(np.float64) / 255.0
    a[..., 3] *= layer.opacity / 255.0
    return a


def save_grey(path, v):
    Image.fromarray(np.clip(np.rint(v * 255), 0, 255).astype(np.uint8), "L").save(path, optimize=True)


def save_rgba(path, v):
    Image.fromarray(np.clip(np.rint(v * 255), 0, 255).astype(np.uint8), "RGBA").save(path, optimize=True)


def seamless(channels, keep_contrast=True):
    """
    Makes a piece repeat without seams: it is blended with a copy shifted by half its size (whose borders meet), the
    copy showing at the borders and the piece in the middle. The blend keeps the contrast (variance preserving), so
    the cross-fade does not leave a washed-out band (keep_contrast; a plain cross-fade otherwise, for premultiplied
    values whose ratio must stay a weighted average). channels: list of 2D arrays; returns them seamless.
    """
    h, w = channels[0].shape
    y = np.abs(np.linspace(-1, 1, h))[:, None]
    x = np.abs(np.linspace(-1, 1, w))[None, :]
    # 1 in the middle, 0 at the edges, smooth.
    k = np.clip((1 - np.maximum(x, y)) / 0.35, 0, 1)
    k = k * k * (3 - 2 * k)
    wa, wb = k, 1 - k
    norm = np.sqrt(wa * wa + wb * wb) if keep_contrast else 1.0
    out = []
    for c in channels:
        s = np.roll(np.roll(c, h // 2, axis=0), w // 2, axis=1)
        m = c.mean() if keep_contrast else 0.0
        out.append(m + (wa * (c - m) + wb * (s - m)) / norm)
    return out


def main(mask_psd, normal_psd, out_dir):
    out = Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)
    m = layers(PSDImage.open(mask_psd))
    cover = {}
    for v in ["V1", "V2", "V3", "V4", "V5", "V6"]:
        cover[v] = full(m[v])[..., 3]
    cover["V5"] = 1 - (1 - cover["V2"]) * (1 - cover["V5"])
    for v, c in cover.items():
        save_grey(out / f"mask_{v.lower()}.png", c)
    save_grey(out / "mask_drips.png", full(m["Drips"])[..., 3])

    x, y, w, h = TILE
    for v, c in cover.items():
        (t,) = seamless([c[y:y + h, x:x + w]])
        save_grey(out / f"tile_mask_{v.lower()}.png", t)

    n = layers(PSDImage.open(normal_psd))
    for v in ["V1", "V2"]:
        a = full(n[v])
        save_rgba(out / f"normal_{v.lower()}.png", a)
        piece = a[y:y + h, x:x + w]
        alpha = piece[..., 3]
        # Relief as a slope (x, y) weighted by coverage, so transparent texels add nothing to the blend.
        nx, ny = (piece[..., 0] * 2 - 1) * alpha, (piece[..., 1] * 2 - 1) * alpha
        nx, ny, alpha = seamless([nx, ny, alpha], keep_contrast=False)
        safe = np.maximum(alpha, 1e-6)
        nx, ny = np.where(alpha > 1e-4, nx / safe, 0), np.where(alpha > 1e-4, ny / safe, 0)
        length = np.maximum(1, np.sqrt(nx * nx + ny * ny))
        nx, ny = nx / length, ny / length
        nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))
        save_rgba(out / f"tile_normal_{v.lower()}.png", np.stack([(nx + 1) / 2, (ny + 1) / 2, (nz + 1) / 2, alpha], -1))

    save_grey(out / "uniform.png", np.ones((16, 16)))


if __name__ == "__main__":
    main(*sys.argv[1:4])
