# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Splits a 4-view blueprint or prepares a single photo for Hunyuan3D-2mv.
import json
import os
import sys

import numpy as np
from PIL import Image, ImageOps


def argv_after_dash():
    if "--" not in sys.argv:
        return sys.argv[1:]
    return sys.argv[sys.argv.index("--") + 1 :]


def arg(args, name, default=""):
    if name in args:
        i = args.index(name)
        if i + 1 < len(args):
            return args[i + 1]
    return default


def load_rgba(path):
    return Image.open(path).convert("RGBA")


def remove_watermarks(image):
    arr = np.asarray(image).astype(np.float32)
    rgb = arr[..., :3]
    gray = rgb.mean(axis=2)
    light = gray > 168
    if light.mean() > 0.35:
        stroke = (gray > 90) & (gray < 175)
        if stroke.any():
            fill = np.median(rgb[light], axis=0) if light.any() else np.array([245, 245, 245], dtype=np.float32)
            rgb[stroke] = fill
    arr[..., :3] = rgb
    return Image.fromarray(arr.astype(np.uint8), "RGBA")


def remove_background(image):
    try:
        from rembg import remove
        cut = remove(image.convert("RGBA"))
        if isinstance(cut, Image.Image):
            return cut.convert("RGBA")
    except Exception:
        pass
    arr = np.asarray(image).astype(np.float32)
    rgb = arr[..., :3]
    corners = np.concatenate([
        rgb[:8, :8].reshape(-1, 3),
        rgb[:8, -8:].reshape(-1, 3),
        rgb[-8:, :8].reshape(-1, 3),
        rgb[-8:, -8:].reshape(-1, 3),
    ], axis=0)
    bg = np.median(corners, axis=0)
    dist = np.linalg.norm(rgb - bg, axis=2)
    alpha = np.clip((dist - 18.0) * 8.0, 0, 255).astype(np.uint8)
    arr[..., 3] = alpha
    return Image.fromarray(arr.astype(np.uint8), "RGBA")


def upscale(image, target=896):
    w, h = image.size
    long_side = max(w, h)
    if long_side >= 768:
        if long_side > 1024:
            scale = 1024 / long_side
            image = image.resize((max(1, int(w * scale)), max(1, int(h * scale))), Image.Resampling.LANCZOS)
        return image
    scale = target / max(long_side, 1)
    return image.resize((max(1, int(w * scale)), max(1, int(h * scale))), Image.Resampling.LANCZOS)


def content_mask(image):
    arr = np.asarray(image.convert("RGBA"))
    alpha = arr[..., 3]
    rgb = arr[..., :3].astype(np.float32)
    gray = rgb.mean(axis=2)
    return (alpha > 24) & (gray < 245)


def dilate_mask(mask, radius=2):
    height, width = mask.shape
    out = mask.copy()
    for dy in range(-radius, radius + 1):
        for dx in range(-radius, radius + 1):
            if dy == 0 and dx == 0:
                continue
            shifted = np.zeros_like(mask)
            y0 = max(0, dy)
            y1 = height + min(0, dy)
            x0 = max(0, dx)
            x1 = width + min(0, dx)
            shifted[y0:y1, x0:x1] = mask[y0 - dy:y1 - dy, x0 - dx:x1 - dx]
            out |= shifted
    return out


def flood_exterior(blocked):
    height, width = blocked.shape
    exterior = np.zeros((height, width), dtype=bool)
    stack = []
    for x in range(width):
        stack.append((0, x))
        stack.append((height - 1, x))
    for y in range(height):
        stack.append((y, 0))
        stack.append((y, width - 1))
    while stack:
        y, x = stack.pop()
        if y < 0 or y >= height or x < 0 or x >= width or exterior[y, x] or blocked[y, x]:
            continue
        exterior[y, x] = True
        stack.append((y - 1, x))
        stack.append((y + 1, x))
        stack.append((y, x - 1))
        stack.append((y, x + 1))
    return exterior


def solid_silhouette(image):
    """Turn thin blueprint line art into a closed, solid car silhouette for Hunyuan3D."""
    arr = np.asarray(image.convert("RGBA")).copy()
    rgb = arr[..., :3].astype(np.float32)
    gray = rgb.mean(axis=2)
    alpha = arr[..., 3]
    ink = ((gray < 208) & (alpha > 16)) | ((alpha > 40) & (gray < 230))
    closed = dilate_mask(ink, 2)
    exterior = flood_exterior(closed)
    interior = ~exterior
    if interior.mean() < 0.01 or interior.mean() > 0.92:
        interior = content_mask(image)
    fill = np.array([112.0, 128.0, 154.0], dtype=np.float32)
    shade = np.clip(gray / 255.0, 0.40, 0.88)
    for channel in range(3):
        shaded = fill[channel] * (0.74 + 0.26 * shade)
        rgb[..., channel] = np.where(interior, np.where(ink, np.minimum(rgb[..., channel], 64.0), shaded), 245.0)
    arr[..., :3] = np.clip(rgb, 0, 255).astype(np.uint8)
    arr[..., 3] = np.where(interior, 255, 0).astype(np.uint8)
    return Image.fromarray(arr, "RGBA")


def split_sheet(image):
    mask = content_mask(image)
    rows = mask.any(axis=1)
    cols = mask.any(axis=0)
    if not rows.any() or not cols.any():
        return {"front": image}
    bands = []
    start = None
    for i, filled in enumerate(rows):
        if filled and start is None:
            start = i
        elif not filled and start is not None:
            if i - start > 24:
                bands.append((start, i))
            start = None
    if start is not None and len(rows) - start > 24:
        bands.append((start, len(rows)))
    panels = []
    for y0, y1 in bands or [(0, image.size[1])]:
        band = mask[y0:y1]
        col = band.any(axis=0)
        x0 = None
        for i, filled in enumerate(col):
            if filled and x0 is None:
                x0 = i
            elif not filled and x0 is not None:
                if i - x0 > 24:
                    panels.append((x0, y0, i, y1))
                x0 = None
        if x0 is not None and len(col) - x0 > 24:
            panels.append((x0, y0, len(col), y1))
    if len(panels) < 3:
        return {"front": image}
    crops = []
    for x0, y0, x1, y1 in panels:
        pad = 8
        crop = image.crop((max(0, x0 - pad), max(0, y0 - pad), min(image.size[0], x1 + pad), min(image.size[1], y1 + pad)))
        crops.append((crop, (x1 - x0) * (y1 - y0), x0, y0, x1 - x0, y1 - y0))
    views = {}
    remaining = crops[:]
    side = max(remaining, key=lambda item: item[4] / max(item[5], 1))
    remaining.remove(side)
    views["left"] = side[0]
    if remaining:
        top = min(remaining, key=lambda item: item[5] / max(item[4], 1))
        if top[5] < top[4] * 0.72:
            views["top"] = top[0]
            remaining.remove(top)
    remaining.sort(key=lambda item: item[2])
    if remaining:
        views["front"] = remaining[0][0]
    if len(remaining) > 1:
        views["back"] = remaining[-1][0]
    if "front" not in views:
        views["front"] = views["left"]
    if "back" not in views:
        views["back"] = ImageOps.mirror(views["front"])
    views["right"] = ImageOps.mirror(views["left"])
    return views


def paint_rgb(image):
    arr = np.asarray(image.convert("RGBA")).astype(np.float32)
    mask = arr[..., 3] > 40
    if not mask.any():
        return [27, 59, 111]
    rgb = arr[..., :3][mask]
    mx = rgb.max(axis=1)
    mn = rgb.min(axis=1)
    sat = np.where(mx > 1.0, (mx - mn) / np.maximum(mx, 1.0), 0.0)
    lum = rgb.mean(axis=1)
    # Blueprints are cream line drawings. Never sample paper, watermark gray, or black outlines.
    keep = (sat >= 0.18) & (lum >= 28.0) & (lum <= 190.0) & (mx < 235.0)
    if not keep.any():
        return [27, 59, 111]
    color = np.median(rgb[keep], axis=0)
    # Warm cream, beige, and gold samples are paper, not Metallic Racing Blue paint.
    if color[0] > color[2] + 16 and color[1] > color[2] + 8:
        return [27, 59, 111]
    return [int(color[0]), int(color[1]), int(color[2])]


def wheel_centers(image):
    mask = content_mask(image)
    if not mask.any():
        return []
    cols = mask.any(axis=0)
    xs = np.where(cols)[0]
    if len(xs) < 8:
        return []
    x0, x1 = int(xs[0]), int(xs[-1])
    width = max(1, x1 - x0)
    rows = np.where(mask.any(axis=1))[0]
    y1 = int(rows[-1]) if len(rows) else image.size[1] - 1
    return [
        {"u": 0.22, "x": x0 + int(width * 0.22), "y": y1},
        {"u": 0.78, "x": x0 + int(width * 0.78), "y": y1},
    ]


def main():
    args = argv_after_dash()
    src = arg(args, "--input")
    out = arg(args, "--out")
    mode = arg(args, "--mode", "auto")
    if not src or not out:
        raise RuntimeError("preprocess_views.py needs --input and --out")
    os.makedirs(out, exist_ok=True)
    image = remove_watermarks(load_rgba(src))
    image = remove_background(image)
    four = mode == "blueprint" or (mode == "auto" and image.size[0] > image.size[1] * 1.15)
    print("BMS_PREPROCESS_INPUT %s resolution=%dx%d mode=%s four_view=%s" % (src, image.size[0], image.size[1], mode, four))
    views = split_sheet(image) if four else {"front": image}
    written = {}
    for name, view in views.items():
        cleaned = upscale(solid_silhouette(remove_background(view)) if four else remove_background(view))
        filename = {
            "front": "front.png",
            "left": "left.png",
            "back": "back.png",
            "right": "right.png",
            "top": "top.png",
        }.get(name, name + ".png")
        path = os.path.join(out, filename)
        cleaned.save(path)
        written[name] = path
    side = views.get("left") or views.get("front") or image
    meta = {
        "mode": "blueprint" if four else "photo",
        "paintRgb": [27, 59, 111] if four else paint_rgb(side),
        "lengthMm": float(arg(args, "--length-mm", "4600") or 4600),
        "widthMm": float(arg(args, "--width-mm", "1820") or 1820),
        "heightMm": float(arg(args, "--height-mm", "1460") or 1460),
        "wheelbaseMm": float(arg(args, "--wheelbase-mm", "2700") or 2700),
        "wheelRadiusMm": float(arg(args, "--wheel-radius-mm", "330") or 330),
        "wheelWidthMm": float(arg(args, "--wheel-width-mm", "245") or 245),
        "wheelCenters": wheel_centers(side),
        "views": written,
    }
    with open(os.path.join(out, "views_meta.json"), "w", encoding="utf-8") as handle:
        json.dump(meta, handle, indent=2)
    print("BMS_PREPROCESS_OK " + os.path.join(out, "views_meta.json"))


if __name__ == "__main__":
    main()
