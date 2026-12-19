"""Build the optimized Windows application icon from app-icon-source.png.

The supplied artwork is 1254 x 1254 with a lot of transparent padding around
the mark. This script trims that padding, resamples the mark in premultiplied
alpha (no dark fringes around the rounded edges), writes the 128 px master
that is embedded into the EXEs for the in-app logo, and packs app.ico with all
sizes Windows asks for.

Every ICO frame is a PNG: for this artwork it is both smaller and sharper than
32-bit DIB frames at the small sizes too. The shadow/alpha gradient is kept.
"""

from __future__ import annotations

import io
import struct
from pathlib import Path

import numpy as np
from PIL import Image

HERE = Path(__file__).resolve().parent
SOURCE = HERE / "app-icon-source.png"
ICO = HERE / "app.ico"
MASTER = HERE / "app-icon.png"
MASTER_SIZE = 128
SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)


def resize_premultiplied(image: Image.Image, size: int) -> Image.Image:
    """Lanczos resize with premultiplied RGB (clean semi-transparent edges)."""
    rgba = np.asarray(image.convert("RGBA"), dtype=np.float32) / 255.0
    alpha = rgba[..., 3]
    channels = []
    for channel in range(3):
        plane = Image.fromarray((rgba[..., channel] * alpha).astype(np.float32))
        channels.append(np.asarray(plane.resize((size, size), Image.Resampling.LANCZOS), dtype=np.float32))
    alpha_plane = Image.fromarray(alpha.astype(np.float32))
    new_alpha = np.clip(np.asarray(alpha_plane.resize((size, size), Image.Resampling.LANCZOS), dtype=np.float32), 0.0, 1.0)
    result = np.zeros((size, size, 4), dtype=np.uint8)
    safe_alpha = np.maximum(new_alpha, 1e-6)
    for channel in range(3):
        rgb = np.clip(channels[channel] / safe_alpha, 0.0, 1.0)
        rgb[new_alpha < 1e-5] = 0.0
        result[..., channel] = np.rint(rgb * 255.0).astype(np.uint8)
    result[..., 3] = np.rint(new_alpha * 255.0).astype(np.uint8)
    return Image.fromarray(result, "RGBA")


def to_png(image: Image.Image) -> bytes:
    buffer = io.BytesIO()
    image.save(buffer, format="PNG", optimize=True, compress_level=9)
    return buffer.getvalue()


def build_ico(frames: list[tuple[int, bytes]]) -> bytes:
    count = len(frames)
    offset = 6 + 16 * count
    directory = []
    for size, data in frames:
        dimension = size if size < 256 else 0
        # A PNG frame in an ICO directory has planes = bpp = 0.
        directory.append(struct.pack("<BBBBHHII", dimension, dimension, 0, 0, 0, 0, len(data), offset))
        offset += len(data)
    return struct.pack("<HHH", 0, 1, count) + b"".join(directory) + b"".join(data for _, data in frames)


def main() -> None:
    source = Image.open(SOURCE).convert("RGBA")
    alpha = np.asarray(source)[..., 3]

    # Visible pixels: alpha > 1 keeps the whole soft shadow, drops the fully
    # transparent padding (the source is 1254 px, the mark with shadow is
    # about 973 x 979 px).
    ys, xs = np.nonzero(alpha > 1)
    left, top, right, bottom = int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1
    side = max(right - left, bottom - top) + 4  # 2 px of transparent air on every side
    center_x, center_y = (left + right) / 2.0, (top + bottom) / 2.0
    x0 = int(round(center_x - side / 2.0))
    y0 = int(round(center_y - side / 2.0))
    cropped = source.crop((x0, y0, x0 + side, y0 + side))

    frames = []
    master = None
    for size in SIZES:
        picture = resize_premultiplied(cropped, size)
        if size == MASTER_SIZE:
            master = picture
        frames.append((size, to_png(picture)))

    assert master is not None
    master.save(MASTER, format="PNG", optimize=True, compress_level=9)
    ICO.write_bytes(build_ico(frames))

    original = SOURCE.stat().st_size
    print(f"source: {source.width}x{source.height}, {original} bytes")
    print(f"trimmed square: {side}x{side}, crop=({x0},{y0})-({x0 + side},{y0 + side})")
    print(f"master {MASTER_SIZE}px: {MASTER.stat().st_size} bytes")
    print(f"{ICO.name}: {ICO.stat().st_size} bytes, {len(frames)} PNG frames: {', '.join(str(s) for s in SIZES)}")
    print(f"reduction vs source: {100.0 * (1.0 - ICO.stat().st_size / original):.1f}%")


if __name__ == "__main__":
    main()
