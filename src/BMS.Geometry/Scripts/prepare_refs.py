# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Isolate Wikimedia reference photos onto a clean white background for Hunyuan3D-2mv.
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


def find_ref(folder, angle):
    for ext in (".jpg", ".jpeg", ".png", ".webp"):
        path = os.path.join(folder, angle + ext)
        if os.path.isfile(path):
            return path
    return None


def remove_background(image):
    try:
        from rembg import remove
        cut = remove(image.convert("RGBA"))
        if isinstance(cut, Image.Image):
            return cut.convert("RGBA")
    except Exception:
        pass
    arr = np.asarray(image.convert("RGBA")).astype(np.float32)
    rgb = arr[..., :3]
    corners = np.concatenate([
        rgb[:8, :8].reshape(-1, 3),
        rgb[:8, -8:].reshape(-1, 3),
        rgb[-8:, :8].reshape(-1, 3),
        rgb[-8:, -8:].reshape(-1, 3),
    ], axis=0)
    bg = np.median(corners, axis=0)
    dist = np.linalg.norm(rgb - bg, axis=2)
    arr[..., 3] = np.clip((dist - 18.0) * 8.0, 0, 255)
    return Image.fromarray(arr.astype(np.uint8), "RGBA")


def isolate_on_white(image):
    cut = remove_background(image)
    arr = np.asarray(cut)
    alpha = arr[..., 3]
    if (alpha > 24).mean() < 0.04:
        return None
    white = Image.new("RGBA", cut.size, (255, 255, 255, 255))
    white.alpha_composite(cut)
    return white.convert("RGB")


def save_view(image, path):
    image.save(path, "PNG")


def main():
    args = argv_after_dash()
    refs = arg(args, "--refs")
    views = arg(args, "--views")
    if not refs or not views:
        raise RuntimeError("prepare_refs.py needs --refs and --views")
    os.makedirs(views, exist_ok=True)
    isolated = {}
    for angle in ("front", "side", "rear"):
        path = find_ref(refs, angle)
        if not path:
            continue
        try:
            clean = isolate_on_white(Image.open(path))
        except Exception:
            clean = None
        if clean is not None:
            isolated[angle] = clean
    if len(isolated) < 2:
        print("BMS_REFS_FALLBACK")
        raise SystemExit(2)

    # Overwrite only the angles we isolated. Missing angles keep the blueprint crops already in views/.
    if "front" in isolated:
        save_view(isolated["front"], os.path.join(views, "front.png"))
    if "rear" in isolated:
        save_view(isolated["rear"], os.path.join(views, "back.png"))
    if "side" in isolated:
        save_view(isolated["side"], os.path.join(views, "left.png"))
        save_view(ImageOps.mirror(isolated["side"]), os.path.join(views, "right.png"))

    written = [name for name in ("front", "left", "back", "right") if os.path.isfile(os.path.join(views, name + ".png"))]
    if len(written) < 3:
        print("BMS_REFS_FALLBACK")
        raise SystemExit(2)
    print("BMS_REFS_REMOVED %d" % len(isolated))
    print("BMS_REFS_OK " + ",".join(sorted(isolated)))


if __name__ == "__main__":
    main()
