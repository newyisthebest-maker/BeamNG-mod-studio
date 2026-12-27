#!/usr/bin/env python3
# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

"""100% local, free photo-to-3D helper for BeamNG Mod Studio. No API keys."""
from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys
import time
import traceback
import types
import urllib.request
import zipfile


def status(text: str) -> None:
    print("STATUS " + text, flush=True)


def progress(percent: int, text: str) -> None:
    print("PROGRESS " + str(int(percent)), flush=True)
    status(text)


def run(cmd: list[str]) -> None:
    status(" ".join(cmd[:6]))
    proc = subprocess.run(cmd, check=False)
    if proc.returncode != 0:
        raise RuntimeError("Command failed: " + " ".join(cmd))


def pip_install(args: list[str]) -> None:
    run([sys.executable, "-m", "pip", "install", "--upgrade", *args])


def nvidia_gpu() -> tuple[str, str]:
    try:
        out = subprocess.check_output(
            ["nvidia-smi", "--query-gpu=name,memory.total", "--format=csv,noheader"],
            text=True,
            stderr=subprocess.DEVNULL,
        ).strip()
        if out:
            name, vram = [p.strip() for p in out.split(",", 1)]
            return name, vram
    except Exception:
        pass
    return "", ""


def detect() -> None:
    gpu, vram = nvidia_gpu()
    print("GPU " + (gpu or "CPU Mode"), flush=True)
    print("VRAM " + (vram or "0"), flush=True)
    print("PYTHON " + sys.version.split()[0], flush=True)


def download(url: str, dest: str) -> None:
    status("Downloading " + url)
    os.makedirs(os.path.dirname(dest) or ".", exist_ok=True)
    urllib.request.urlretrieve(url, dest)


def ensure_triposr_source(root: str) -> str:
    repo = os.path.join(root, "TripoSR")
    marker = os.path.join(repo, "tsr", "system.py")
    if os.path.isfile(marker):
        return repo
    progress(72, "Downloading open-source TripoSR source...")
    zip_path = os.path.join(root, "TripoSR-main.zip")
    download("https://github.com/VAST-AI-Research/TripoSR/archive/refs/heads/main.zip", zip_path)
    extract = os.path.join(root, "TripoSR-extract")
    if os.path.isdir(extract):
        shutil.rmtree(extract, ignore_errors=True)
    os.makedirs(extract, exist_ok=True)
    with zipfile.ZipFile(zip_path, "r") as zf:
        zf.extractall(extract)
    unpacked = None
    for name in os.listdir(extract):
        candidate = os.path.join(extract, name)
        if os.path.isdir(candidate) and os.path.isfile(os.path.join(candidate, "tsr", "system.py")):
            unpacked = candidate
            break
    if unpacked is None:
        raise RuntimeError("TripoSR source download did not contain tsr/system.py")
    if os.path.isdir(repo):
        shutil.rmtree(repo, ignore_errors=True)
    shutil.move(unpacked, repo)
    shutil.rmtree(extract, ignore_errors=True)
    try:
        os.remove(zip_path)
    except OSError:
        pass
    if not os.path.isfile(marker):
        raise RuntimeError("TripoSR source is missing after extract.")
    return repo


def patch_marching_cubes() -> None:
    """Windows installs often cannot compile torchmcubes. Use scikit-image instead."""
    try:
        import torchmcubes  # noqa: F401
        return
    except Exception:
        pass
    import numpy as np
    import torch
    from skimage import measure

    def marching_cubes(vol, isolevel):
        if hasattr(vol, "detach"):
            tensor = vol.detach()
            if getattr(tensor, "dtype", None) is not None and str(tensor.dtype) != "torch.float32":
                tensor = tensor.float()
            array = tensor.cpu().numpy()
        else:
            array = vol
        verts, faces, _normals, _values = measure.marching_cubes(array, level=float(isolevel))
        v_pos = torch.from_numpy(verts.copy()).float()
        t_pos = torch.from_numpy(faces.astype("int64").copy()).long()
        return v_pos, t_pos

    module = types.ModuleType("torchmcubes")
    module.marching_cubes = marching_cubes
    sys.modules["torchmcubes"] = module
    status("Using scikit-image marching cubes because torchmcubes is not available.")


def install(root: str, hunyuan: bool) -> None:
    os.makedirs(root, exist_ok=True)
    progress(8, "Upgrading pip...")
    pip_install(["pip", "setuptools", "wheel"])

    gpu, vram = nvidia_gpu()
    if gpu:
        progress(18, "NVIDIA GPU detected: " + gpu + " (" + vram + "). Installing CUDA 12.8 PyTorch...")
        try:
            pip_install(["torch", "torchvision", "--index-url", "https://download.pytorch.org/whl/cu128"])
        except Exception as ex:
            status("CUDA PyTorch install failed, installing CPU PyTorch: " + str(ex))
            pip_install(["torch", "torchvision"])
    else:
        progress(18, "No NVIDIA GPU detected. Installing CPU PyTorch...")
        pip_install(["torch", "torchvision"])

    progress(48, "Installing background removal and mesh tools...")
    pip_install([
        "numpy",
        "Pillow",
        "scipy",
        "einops",
        "omegaconf",
        "huggingface_hub>=0.24.0,<1.0.0",
        "tokenizers>=0.20.0,<0.21.0",
        "safetensors>=0.4.3",
        "transformers==4.46.3",
        "trimesh",
        "scikit-image",
        "rembg",
        "onnxruntime",
        "imageio",
    ])

    repo = ensure_triposr_source(root)
    progress(82, "Downloading TripoSR weights from Hugging Face...")
    try:
        from huggingface_hub import snapshot_download
        snapshot_download("stabilityai/TripoSR", local_dir=os.path.join(root, "weights", "TripoSR"))
    except Exception as ex:
        status("TripoSR weights will download on first generate: " + str(ex))

    if hunyuan:
        progress(90, "Downloading Hunyuan3D-2 Mini weights...")
        try:
            pip_install(["hy3dgen"])
        except Exception as ex:
            status("hy3dgen package install skipped: " + str(ex))
        try:
            from huggingface_hub import snapshot_download
            snapshot_download("tencent/Hunyuan3D-2mini", local_dir=os.path.join(root, "weights", "Hunyuan3D-2mini"))
        except Exception as ex:
            status("Hunyuan weights will download on first generate: " + str(ex))
        hy = os.path.join(root, "Hunyuan3D-2")
        if not os.path.isfile(os.path.join(hy, "hy3dgen", "shapegen", "__init__.py")):
            zip_path = os.path.join(root, "Hunyuan3D-2-main.zip")
            download("https://github.com/Tencent-Hunyuan/Hunyuan3D-2/archive/refs/heads/main.zip", zip_path)
            extract = os.path.join(root, "Hunyuan-extract")
            if os.path.isdir(extract):
                shutil.rmtree(extract, ignore_errors=True)
            with zipfile.ZipFile(zip_path, "r") as zf:
                zf.extractall(extract)
            unpacked = None
            for name in os.listdir(extract):
                candidate = os.path.join(extract, name)
                if os.path.isdir(candidate):
                    unpacked = candidate
                    break
            if unpacked:
                if os.path.isdir(hy):
                    shutil.rmtree(hy, ignore_errors=True)
                shutil.move(unpacked, hy)
            shutil.rmtree(extract, ignore_errors=True)

    progress(96, "Checking that TripoSR imports without a C++ compiler...")
    patch_marching_cubes()
    sys.path.insert(0, repo)
    import torch  # noqa: F401
    from tsr.system import TSR  # noqa: F401
    import rembg  # noqa: F401
    import trimesh  # noqa: F401
    import skimage  # noqa: F401

    open(os.path.join(root, "installed.flag"), "w", encoding="utf-8").write("ok\n")
    progress(100, "Local 3D AI is ready.")


def fallback_cutout(src: str, dst: str) -> str:
    from PIL import Image
    import numpy as np

    image = Image.open(src).convert("RGBA")
    arr = np.array(image)
    if arr.shape[-1] == 4 and arr[..., 3].min() < 250:
        image.save(dst)
        return dst
    rgb = arr[..., :3].astype("int16")
    corners = np.concatenate([
        rgb[:8, :8].reshape(-1, 3),
        rgb[:8, -8:].reshape(-1, 3),
        rgb[-8:, :8].reshape(-1, 3),
        rgb[-8:, -8:].reshape(-1, 3),
    ], axis=0)
    bg = np.median(corners, axis=0)
    dist = np.sqrt(((rgb - bg) ** 2).sum(axis=2))
    alpha = np.where(dist > 28, 255, 0).astype("uint8")
    arr[..., 3] = alpha
    Image.fromarray(arr, "RGBA").save(dst)
    return dst


def limit_photo(src: str, dst: str, max_side: int = 1024) -> str:
    from PIL import Image
    image = Image.open(src)
    if image.mode != "RGBA":
        image = image.convert("RGBA")
    width, height = image.size
    longest = max(width, height)
    if longest > max_side:
        scale = max_side / float(longest)
        image = image.resize((max(1, int(width * scale)), max(1, int(height * scale))), Image.Resampling.LANCZOS)
    image.save(dst)
    return dst


def require_cuda():
    import torch
    if not torch.cuda.is_available():
        raise RuntimeError("CUDA is not available. TripoSR needs the RTX GPU and will not fall back to CPU.")
    probe = torch.zeros(1, device="cuda") + 1
    if float(probe.item()) != 1.0:
        raise RuntimeError("CUDA smoke check failed.")
    name = torch.cuda.get_device_name(0)
    vram_gb = torch.cuda.get_device_properties(0).total_memory / (1024 ** 3)
    status("CUDA device: " + name + " · " + f"{vram_gb:.1f} GB")
    return name, vram_gb


def remove_bg(src: str, dst: str) -> str:
    try:
        from rembg import remove
        from PIL import Image
        image = Image.open(src).convert("RGBA")
        cut = remove(image)
        cut.save(dst)
        status("Background removed with rembg.")
        return dst
    except Exception as ex:
        status("rembg failed, using border mask: " + str(ex))
        return fallback_cutout(src, dst)


def prepare_image(path: str):
    import numpy as np
    from PIL import Image

    image = Image.open(path)
    if image.mode != "RGBA":
        image = image.convert("RGBA")
    arr = np.array(image)
    alpha = arr[..., 3] > 0
    if not alpha.any():
        raise RuntimeError("Background removal left an empty image.")
    ys, xs = np.where(alpha)
    fg = arr[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    size = max(fg.shape[0], fg.shape[1])
    canvas = np.zeros((size, size, 4), dtype=np.uint8)
    y0 = (size - fg.shape[0]) // 2
    x0 = (size - fg.shape[1]) // 2
    canvas[y0:y0 + fg.shape[0], x0:x0 + fg.shape[1]] = fg
    ratio = 0.85
    new_size = int(size / ratio)
    pad = np.zeros((new_size, new_size, 4), dtype=np.uint8)
    p0 = (new_size - size) // 2
    pad[p0:p0 + size, p0:p0 + size] = canvas
    rgb = pad[..., :3].astype("float32") / 255.0
    a = pad[..., 3:4].astype("float32") / 255.0
    composed = rgb * a + (1.0 - a) * 0.5
    return Image.fromarray((composed * 255.0).astype("uint8"))


def _as_float32(value):
    if hasattr(value, "float") and hasattr(value, "dtype"):
        return value.float()
    if isinstance(value, (list, tuple)):
        return type(value)(_as_float32(item) for item in value)
    if isinstance(value, dict):
        return {key: _as_float32(item) for key, item in value.items()}
    return value


def generate_triposr(root: str, image: str, out_glb: str) -> None:
    started = time.perf_counter()
    progress(8, "[1/4] Removing background...")
    repo = os.path.join(root, "TripoSR")
    if not os.path.isfile(os.path.join(repo, "tsr", "system.py")):
        repo = ensure_triposr_source(root)
    patch_marching_cubes()
    sys.path.insert(0, repo)

    limited = os.path.join(root, "input_limited.png")
    limit_photo(image, limited, 1024)
    prepared = os.path.join(root, "input_cut.png")
    cut = remove_bg(limited, prepared)
    rgb = prepare_image(cut)
    rgb.save(os.path.join(root, "input_prepared.png"))
    status("[1/4] Removing background... done in " + f"{time.perf_counter() - started:.1f}s")

    load_started = time.perf_counter()
    progress(28, "[2/4] Loading TripoSR onto RTX GPU...")
    import torch
    from tsr.system import TSR

    _name, vram_gb = require_cuda()
    device = "cuda"
    weights = os.path.join(root, "weights", "TripoSR")
    model_id = weights if os.path.isfile(os.path.join(weights, "model.ckpt")) else "stabilityai/TripoSR"
    model = TSR.from_pretrained(model_id, config_name="config.yaml", weight_name="model.ckpt")
    if hasattr(model, "renderer") and hasattr(model.renderer, "set_chunk_size"):
        model.renderer.set_chunk_size(65536 if vram_gb >= 7.5 else 32768)
    model.to(device)
    status("[2/4] Loading TripoSR onto RTX GPU... done in " + f"{time.perf_counter() - load_started:.1f}s")

    gen_started = time.perf_counter()
    progress(55, "[3/4] Generating 3D shape (CUDA bf16)...")
    with torch.inference_mode():
        with torch.amp.autocast("cuda", dtype=torch.bfloat16):
            scene = model([rgb], device=device)
    status("[3/4] Generating 3D shape (CUDA bf16)... done in " + f"{time.perf_counter() - gen_started:.1f}s")

    mesh_started = time.perf_counter()
    progress(78, "[4/4] Extracting 3D mesh...")
    scene = _as_float32(scene)
    with torch.inference_mode():
        with torch.amp.autocast("cuda", enabled=False):
            try:
                meshes = model.extract_mesh(scene, has_vertex_color=True, resolution=192)
            except TypeError:
                meshes = model.extract_mesh(scene, True, resolution=192)
    mesh = meshes[0]
    if os.path.isfile(out_glb):
        os.remove(out_glb)
    try:
        mesh.export(out_glb)
    except Exception:
        obj_path = os.path.splitext(out_glb)[0] + ".obj"
        mesh.export(obj_path)
        mesh.export(out_glb)
    if not os.path.isfile(out_glb) or os.path.getsize(out_glb) < 64:
        raise RuntimeError("TripoSR did not write a GLB.")
    status("[4/4] Extracting 3D mesh... done in " + f"{time.perf_counter() - mesh_started:.1f}s")
    progress(100, "TripoSR mesh written in " + f"{time.perf_counter() - started:.1f}s.")


def generate_hunyuan(root: str, image: str, out_glb: str) -> None:
    progress(10, "Running Hunyuan3D-2 Mini on the local GPU...")
    prepared = os.path.join(root, "input_cut.png")
    cut = remove_bg(image, prepared)
    hy = os.path.join(root, "Hunyuan3D-2")
    if os.path.isdir(hy):
        sys.path.insert(0, hy)
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline
    weights = os.path.join(root, "weights", "Hunyuan3D-2mini")
    model_id = weights if os.path.isdir(weights) else "tencent/Hunyuan3D-2mini"
    pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(model_id)
    mesh = pipe(image=cut)[0]
    mesh.export(out_glb)
    if not os.path.isfile(out_glb):
        raise RuntimeError("Hunyuan3D did not write a GLB.")
    progress(100, "Hunyuan3D mesh written.")


def hint_body_style(path: str) -> tuple[str, str] | None:
    name = os.path.splitext(os.path.basename(path or ""))[0].lower()
    rules = (
        (("wrx", "sti", "impreza", "subaru", "evo", "sunburst", "wing"), ("SportSedan", "sunburst2")),
        (("charger", "challenger", "muscle"), ("Muscle", "bastion")),
        (("civic", "golf", "hatch", "focus"), ("Hatchback", "vivace")),
        (("porsche", "ferrari", "lambo", "lamborghini", "supercar"), ("SportsCar", "scintilla")),
        (("suv", "jeep", "bronco", "roamer", "qx60", "infiniti", "escalade", "tahoe"), ("SUV", "roamer")),
        (("truck", "pickup", "f150", "silverado"), ("Pickup", "pickup")),
        (("m5", "m3", "bmw", "alpina", "audi", "mercedes", "sedan"), ("Sedan", "etk800")),
    )
    for tokens, choice in rules:
        if any(token in name for token in tokens):
            return choice
    return None


def classify_body_style(path: str, height_over_length: float, roof_end: float, trunk_over_roof: float, clearance: float, spoiler: bool) -> tuple[str, str]:
    hinted = hint_body_style(path)
    if hinted is not None:
        return hinted
    flat_roof = roof_end >= 0.85
    if height_over_length > 0.37 and flat_roof and clearance > 0.16 and trunk_over_roof < 0.82:
        return ("Pickup", "pickup")
    if height_over_length > 0.37 and flat_roof and clearance > 0.16:
        return ("SUV", "roamer")
    if height_over_length < 0.275:
        return ("SportsCar", "scintilla")
    if spoiler and height_over_length <= 0.37 and trunk_over_roof < 0.92:
        return ("SportSedan", "sunburst2")
    return ("Sedan", "etk800")


def looks_like_four_view(path: str) -> bool:
    import numpy as np
    from PIL import Image
    from scipy import ndimage

    image = Image.open(path).convert("RGB")
    image.thumbnail((900, 900))
    arr = np.asarray(image).astype("float32")
    luma = arr.mean(axis=2)
    if float(luma.mean()) < 155 or float((luma >= 200).mean()) < 0.42:
        return False
    mx = arr.max(axis=2)
    mn = arr.min(axis=2)
    sat = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1.0), 0.0)
    background = (luma > 225) & (sat < 0.12)
    foreground = (~background) & ((sat > 0.14) | (luma < 145))
    opened = ndimage.binary_opening(foreground, structure=np.ones((5, 5), dtype=bool))
    h, w = opened.shape
    mx0 = max(2, int(w * 0.06))
    my0 = max(2, int(h * 0.06))
    mid_x, mid_y = w // 2, h // 2
    quads = [
        opened[my0:mid_y, mx0:mid_x],
        opened[my0:mid_y, mid_x:w - mx0],
        opened[mid_y:h - my0, mx0:mid_x],
        opened[mid_y:h - my0, mid_x:w - mx0],
    ]
    occupied = 0
    left_wide = 0
    right_narrow = 0
    for index, quad in enumerate(quads):
        if quad.size == 0:
            continue
        frac = float(quad.mean())
        ys, xs = np.where(quad)
        if xs.size < 30 or frac < 0.03:
            continue
        occupied += 1
        aspect = (xs.max() - xs.min() + 1) / max(1, ys.max() - ys.min() + 1)
        if index in (0, 2) and aspect >= 1.25:
            left_wide += 1
        if index in (1, 3) and aspect <= 1.85:
            right_narrow += 1
    if occupied >= 3 and left_wide >= 1 and right_narrow >= 1:
        return True
    labeled, count = ndimage.label(opened)
    clusters = 0
    min_area = max(60, opened.size // 500)
    for index in range(1, count + 1):
        if int((labeled == index).sum()) >= min_area:
            clusters += 1
    return clusters >= 4 and occupied >= 3


def _four_components(mask):
    import numpy as np
    from scipy import ndimage

    labeled, count = ndimage.label(mask)
    found = []
    for index in range(1, count + 1):
        ys, xs = np.where(labeled == index)
        if ys.size < 80:
            continue
        box = (int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max()))
        area = (box[2] - box[0] + 1) * (box[3] - box[1] + 1)
        found.append((area, box, labeled == index))
    found.sort(key=lambda item: item[0], reverse=True)
    return [(box, piece) for _area, box, piece in found[:4]]


def _clean_blueprint_mask(rgb):
    import numpy as np
    from scipy import ndimage

    luma = rgb.astype("float32").mean(axis=2)
    sat = rgb.max(axis=2).astype("float32") - rgb.min(axis=2).astype("float32")
    ink = (luma < 214) | ((sat > 28) & (luma < 236))
    ink = ndimage.binary_opening(ink, iterations=1)
    ink = ndimage.binary_closing(ink, iterations=2)
    ink = ndimage.binary_fill_holes(ink)
    return ink


def _crop_view(rgb, mask, box):
    x0, y0, x1, y1 = box
    pad = 4
    x0 = max(0, x0 - pad)
    y0 = max(0, y0 - pad)
    x1 = min(rgb.shape[1] - 1, x1 + pad)
    y1 = min(rgb.shape[0] - 1, y1 + pad)
    return rgb[y0:y1 + 1, x0:x1 + 1], mask[y0:y1 + 1, x0:x1 + 1]


def _as_mask2d(mask):
    import numpy as np

    mask = np.asarray(mask)
    if mask.ndim > 2:
        mask = mask[..., 0] if mask.shape[-1] <= 4 else mask.mean(axis=-1) > 0
    return mask


def _wheel_score(mask) -> float:
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    if w < 24 or h < 12:
        return 0.0
    band = mask[int(h * 0.62):, :]
    cols = band.mean(axis=0)
    if cols.size < 8:
        return 0.0
    smooth = np.convolve(cols, np.ones(7) / 7.0, mode="same")
    dips = 0
    for i in range(4, len(smooth) - 4):
        if smooth[i] < smooth[i - 3] - 0.04 and smooth[i] < smooth[i + 3] - 0.04 and smooth[i] < 0.72:
            dips += 1
    aspect = w / max(h, 1)
    return dips * 0.35 + (0.4 if aspect > 1.7 else 0.0)


def _symmetry_score(mask) -> float:
    import numpy as np

    flipped = np.flipud(mask)
    return float((mask == flipped).mean())


def _classify_views(views, image_w, image_h):
    scored = []
    for box, mask in views:
        h = box[3] - box[1] + 1
        w = box[2] - box[0] + 1
        cx = (box[0] + box[2]) * 0.5
        cy = (box[1] + box[3]) * 0.5
        scored.append({
            "box": box,
            "mask": mask,
            "w": w,
            "h": h,
            "aspect": w / max(h, 1),
            "cx": cx,
            "cy": cy,
            "wheels": _wheel_score(mask),
            "sym": _symmetry_score(mask),
        })
    quads = {}
    for item in scored:
        key = ("t" if item["cy"] < image_h * 0.5 else "b") + ("l" if item["cx"] < image_w * 0.5 else "r")
        quads[key] = item
    if len(quads) == 4:
        side, front, top, rear = quads["tl"], quads["tr"], quads["bl"], quads["br"]
        if side["aspect"] >= 1.35 and top["aspect"] >= 1.25 and front["aspect"] < side["aspect"] and rear["aspect"] < top["aspect"] + 0.15:
            if top["wheels"] > side["wheels"] + 0.25:
                side, top = top, side
            if front["cy"] > rear["cy"]:
                front, rear = rear, front
            return {"side": side, "top": top, "front": front, "rear": rear}

    wide = sorted(scored, key=lambda item: item["aspect"], reverse=True)
    narrow = sorted(scored, key=lambda item: item["aspect"])
    side = max(wide[:2], key=lambda item: item["wheels"] * 2.0 + (0.15 if item["sym"] < wide[0]["sym"] else 0.0))
    top = wide[0] if wide[0] is not side else wide[1]
    if top["wheels"] > side["wheels"]:
        side, top = top, side
    front = min(narrow[:2], key=lambda item: (item["cy"], item["cx"]))
    rear = narrow[0] if narrow[0] is not front else narrow[1]
    return {"side": side, "top": top, "front": front, "rear": rear}


def _orient_length(mask, rgb, nose_left: bool):
    import numpy as np

    mask = np.asarray(mask)
    if mask.ndim > 2:
        mask = mask[..., 0] if mask.shape[-1] <= 4 else mask.mean(axis=-1) > 0
    cols = mask.mean(axis=0)
    left = float(cols[: max(1, len(cols) // 5)].mean())
    right = float(cols[-max(1, len(cols) // 5):].mean())
    currently_left = left <= right
    if currently_left != nose_left:
        mask = np.fliplr(mask)
        rgb = np.fliplr(rgb)
    return rgb, mask


def _sample_mask(mask, u, v):
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    x = np.clip((u * (w - 1)).astype(np.int32), 0, w - 1)
    y = np.clip((v * (h - 1)).astype(np.int32), 0, h - 1)
    return mask[y, x]


def _sample_rgb(rgb, mask, u, v):
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    x = np.clip((u * (w - 1)).astype(np.int32), 0, w - 1)
    y = np.clip((v * (h - 1)).astype(np.int32), 0, h - 1)
    color = rgb[y, x].astype("float32") / 255.0
    valid = mask[y, x]
    luma = color.mean(axis=-1)
    valid = valid & (luma < 0.93)
    return color, valid


def _wheel_stations(side_mask):
    import numpy as np

    side_mask = _as_mask2d(side_mask)
    h, w = side_mask.shape[:2]
    bottoms = []
    for x in range(w):
        ys = np.where(side_mask[:, x])[0]
        bottoms.append(ys.max() if ys.size else -1)
    bottoms = np.array(bottoms)
    usable = bottoms >= 0
    if usable.sum() < 8:
        return 0.22, 0.78, 0.33
    base = np.median(bottoms[usable])
    arch = bottoms < base - max(3, h * 0.04)
    runs = []
    start = None
    for i, flag in enumerate(arch):
        if flag and start is None:
            start = i
        elif not flag and start is not None:
            runs.append((start, i - 1))
            start = None
    if start is not None:
        runs.append((start, len(arch) - 1))
    runs = [run for run in runs if run[1] - run[0] > w * 0.04]
    runs.sort(key=lambda run: run[1] - run[0], reverse=True)
    if len(runs) >= 2:
        centers = sorted(((a + b) * 0.5) / max(w - 1, 1) for a, b in runs[:2])
        radius = max(0.26, min(0.40, ((runs[0][1] - runs[0][0]) / max(w, 1)) * 4.55 * 0.55))
        return float(centers[0]), float(centers[1]), float(radius)
    return 0.22, 0.78, 0.33


def _symmetrize_x(mesh) -> None:
    import numpy as np

    verts = np.asarray(mesh.vertices, dtype=np.float32)
    keys = np.round(np.stack([np.abs(verts[:, 0]), verts[:, 1], verts[:, 2]], axis=1) / 0.012).astype(np.int32)
    buckets = {}
    for index, key in enumerate(keys):
        buckets.setdefault((int(key[0]), int(key[1]), int(key[2])), []).append(index)
    for index, key in enumerate(keys):
        mates = buckets.get((int(key[0]), int(key[1]), int(key[2])), [])
        if len(mates) < 2:
            continue
        xs = np.abs(verts[mates, 0]).mean()
        verts[index, 0] = xs if verts[index, 0] >= 0.0 else -xs
    mesh.vertices = verts


def _fill_nan(values):
    import numpy as np

    values = np.asarray(values, dtype=np.float64)
    idx = np.arange(values.size)
    good = np.isfinite(values)
    if good.sum() == 0:
        return np.zeros_like(values)
    if good.sum() == 1:
        return np.full_like(values, values[good][0])
    return np.interp(idx, idx[good], values[good])


def _smooth_curve(values, window=9, preserve=None):
    import numpy as np
    from scipy.signal import savgol_filter

    values = _fill_nan(values)
    n = values.size
    if n < 5:
        return values
    win = min(window if window % 2 == 1 else window + 1, n if n % 2 == 1 else n - 1)
    win = max(5, win)
    smooth = savgol_filter(values, win, 2, mode="interp")
    if preserve:
        for index in preserve:
            if 0 <= index < n:
                lo = max(0, index - 1)
                hi = min(n, index + 2)
                smooth[lo:hi] = values[lo:hi]
    return smooth


def _column_edges(mask):
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    top = np.full(w, np.nan)
    bot = np.full(w, np.nan)
    for x in range(w):
        ys = np.where(mask[:, x])[0]
        if ys.size:
            top[x] = float(ys.min())
            bot[x] = float(ys.max())
    return _fill_nan(top), _fill_nan(bot)


def _resample(values, count):
    import numpy as np

    values = np.asarray(values, dtype=np.float64)
    if values.size == count:
        return values
    src = np.linspace(0.0, 1.0, values.size)
    dst = np.linspace(0.0, 1.0, count)
    return np.interp(dst, src, values)


def _half_width_profile(mask):
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    half = np.zeros(w, dtype=np.float64)
    mid = (h - 1) * 0.5
    for x in range(w):
        ys = np.where(mask[:, x])[0]
        if ys.size:
            half[x] = max(abs(float(ys.min()) - mid), abs(float(ys.max()) - mid))
    return _fill_nan(half)


def _view_half_width_at(mask, v):
    import numpy as np

    mask = _as_mask2d(mask)
    h, w = mask.shape[:2]
    y = int(np.clip(round(v * (h - 1)), 0, h - 1))
    xs = np.where(mask[y])[0]
    if xs.size == 0:
        return 0.0
    mid = (w - 1) * 0.5
    return max(abs(float(xs.min()) - mid), abs(float(xs.max()) - mid))


def _detect_arches(bot, height_px):
    import numpy as np

    bot = np.asarray(bot, dtype=np.float64)
    w = bot.size
    base = float(np.median(bot))
    raised = bot < base - max(3.0, height_px * 0.035)
    runs = []
    start = None
    for i, flag in enumerate(raised):
        if flag and start is None:
            start = i
        elif not flag and start is not None:
            runs.append((start, i - 1))
            start = None
    if start is not None:
        runs.append((start, w - 1))
    runs = [run for run in runs if run[1] - run[0] > w * 0.035]
    runs.sort(key=lambda run: run[1] - run[0], reverse=True)
    arches = []
    for a, b in sorted(runs[:2], key=lambda run: run[0]):
        center = 0.5 * (a + b)
        radius = 0.5 * (b - a)
        arches.append((center, max(radius, w * 0.04)))
    if len(arches) < 2:
        arches = [(w * 0.22, w * 0.08), (w * 0.78, w * 0.08)]
    return arches, base


def _rocker_bottom(bot, arches, base):
    import numpy as np

    rocker = bot.copy()
    for center, radius in arches:
        lo = int(max(0, center - radius * 1.15))
        hi = int(min(bot.size - 1, center + radius * 1.15))
        rocker[lo:hi + 1] = base
    return rocker


def _paint_hex(rgb, mask):
    import numpy as np

    mask = _as_mask2d(mask)
    pixels = rgb[mask]
    if pixels.size == 0:
        return "#C41E1A"
    luma = pixels.astype(np.float32).mean(axis=1)
    sat = pixels.max(axis=1).astype(np.float32) - pixels.min(axis=1).astype(np.float32)
    keep = (luma > 28) & (luma < 220) & (sat > 18)
    chosen = pixels[keep] if keep.sum() >= 24 else pixels[(luma > 28) & (luma < 230)]
    if chosen.size == 0:
        chosen = pixels
    color = np.median(chosen.astype(np.float32), axis=0)
    return "#{:02X}{:02X}{:02X}".format(int(color[0]), int(color[1]), int(color[2]))


def _landmarks(z_top):
    import numpy as np

    z = np.asarray(z_top, dtype=np.float64)
    n = z.size
    dz = np.gradient(z)
    peak = float(np.max(z))
    # Skip the nose rise. The windshield starts where the hood stops being nearly flat.
    hood = max(3, n // 8)
    slope_gate = max(0.012 * peak, 0.01)
    for i in range(max(3, n // 12), n // 2):
        if dz[i] > slope_gate * 2.2 and z[i] < peak * 0.90:
            hood = i
            break
    flat = (z >= peak * 0.93) & (np.abs(dz) <= max(0.025 * peak, 1.8))
    roof_idx = np.where(flat)[0]
    if roof_idx.size < 2:
        roof_idx = np.where(z >= peak * 0.96)[0]
    roof_front = int(roof_idx[0]) if roof_idx.size else max(hood + 2, n // 3)
    roof_rear = int(roof_idx[-1]) if roof_idx.size else min(n - 4, 2 * n // 3)
    if roof_rear <= roof_front:
        roof_rear = min(n - 3, roof_front + max(3, n // 8))
    trunk = min(n - 3, roof_rear + max(2, n // 14))
    for i in range(roof_rear + 1, n - 2):
        if z[i] <= peak * 0.84 and dz[i] > -slope_gate:
            trunk = i
            break
    tail = z[int(n * 0.82):]
    deck = z[int(n * 0.68):int(n * 0.82)]
    spoiler = bool(tail.size and deck.size and float(np.max(tail)) > float(np.median(deck)) + 0.045)
    return {
        "windshield": hood / max(n - 1, 1),
        "roofFront": roof_front / max(n - 1, 1),
        "roofRear": roof_rear / max(n - 1, 1),
        "trunk": trunk / max(n - 1, 1),
        "spoiler": spoiler,
        "corners": [hood, roof_front, roof_rear, trunk],
    }


def _mesh_from(verts, faces):
    import numpy as np
    import trimesh

    mesh = trimesh.Trimesh(vertices=np.asarray(verts, dtype=np.float64), faces=np.asarray(faces, dtype=np.int64), process=False)
    if len(mesh.faces):
        mesh.fix_normals()
    return mesh


def _loft_body(ys, z_top, z_bot, half_w, belt_z, roof_half, shoulder_half, arches_y, arch_r, cabin):
    import numpy as np

    stations = len(ys)
    # Ring: bottom center, right rocker, right shoulder, right belt, right roof rail, roof center, then left mirror.
    rings = []
    for i in range(stations):
        y = float(ys[i])
        zb = float(z_bot[i])
        zt = float(z_top[i])
        hw = max(0.18, float(half_w[i]))
        rh = min(hw * 0.92, max(0.12, float(roof_half[i])))
        sh = min(hw, max(rh, float(shoulder_half[i])))
        bz = float(np.clip(belt_z[i], zb + 0.08, zt - 0.04))
        # Wheel-arch cut: lift the rocker and pull the shoulder in so the tire is not extruded into the body.
        for ay, radius in zip(arches_y, arch_r):
            dy = y - ay
            if abs(dy) < radius:
                arch_z = radius * 0.92 + np.sqrt(max(0.0, radius * radius - dy * dy)) * 0.15
                zb = max(zb, min(zt - 0.12, 0.10 + arch_z))
        right = [
            (0.0, y, zb),
            (hw * 0.98, y, zb + 0.02),
            (sh, y, zb + (bz - zb) * 0.45),
            (hw, y, bz),
            (rh, y, zt - 0.02),
            (0.0, y, zt),
        ]
        left = [(-x, yy, zz) for x, yy, zz in reversed(right[1:-1])]
        rings.append(right + left)

    verts = [p for ring in rings for p in ring]
    ring_n = len(rings[0])
    faces = []
    for i in range(stations - 1):
        for k in range(ring_n):
            k2 = (k + 1) % ring_n
            # Leave the side glass band open between belt and roof rail inside the cabin.
            side_band = k in (3, ring_n - 4)
            if side_band and cabin[0] <= i <= cabin[1]:
                continue
            a = i * ring_n + k
            b = i * ring_n + k2
            c = (i + 1) * ring_n + k2
            d = (i + 1) * ring_n + k
            faces.append((a, b, c))
            faces.append((a, c, d))
    # Nose and tail caps.
    for end, flip in ((0, True), (stations - 1, False)):
        base = end * ring_n
        for k in range(1, ring_n - 1):
            tri = (base, base + k, base + k + 1)
            faces.append(tri[::-1] if flip else tri)
    return _mesh_from(verts, faces)


def _glass_and_trim(ys, z_top, half_w, belt_z, roof_half, marks):
    import numpy as np

    n = len(ys)
    i0 = int(np.clip(round(marks["windshield"] * (n - 1)), 1, n - 3))
    i1 = int(np.clip(round(marks["roofFront"] * (n - 1)), i0 + 1, n - 2))
    i2 = int(np.clip(round(marks["roofRear"] * (n - 1)), i1 + 1, n - 2))
    i3 = int(np.clip(round(marks["trunk"] * (n - 1)), i2 + 1, n - 1))

    def quad_strip(points_a, points_b):
        verts = []
        faces = []
        for a, b in zip(points_a, points_b):
            verts.append(a)
            verts.append(b)
        for i in range(len(points_a) - 1):
            a = i * 2
            faces.append((a, a + 1, a + 3))
            faces.append((a, a + 3, a + 2))
        return verts, faces

    glass_v = []
    glass_f = []

    def add_mesh(verts, faces):
        nonlocal glass_v, glass_f
        base = len(glass_v)
        glass_v.extend(verts)
        glass_f.extend((a + base, b + base, c + base) for a, b, c in faces)

    # Windshield, slightly inset.
    wa, wb = [], []
    for i in range(i0, i1 + 1):
        inset = 0.03
        wa.append((-float(roof_half[i]) + inset, float(ys[i]), float(belt_z[i]) + 0.02))
        wb.append((float(roof_half[i]) - inset, float(ys[i]), float(z_top[i]) - 0.03))
    add_mesh(*quad_strip(wa, wb))
    # Rear glass.
    ra, rb = [], []
    for i in range(i2, i3 + 1):
        inset = 0.03
        ra.append((-float(roof_half[i]) + inset, float(ys[i]), float(z_top[i]) - 0.03))
        rb.append((float(roof_half[i]) - inset, float(ys[i]), float(belt_z[i]) + 0.02))
    add_mesh(*quad_strip(ra, rb))
    # Side glass, both sides, inset from the body.
    for sign in (1.0, -1.0):
        sa, sb = [], []
        for i in range(i1, i2 + 1):
            x = sign * (float(half_w[i]) - 0.035)
            sa.append((x, float(ys[i]), float(belt_z[i]) + 0.015))
            sb.append((sign * (float(roof_half[i]) - 0.02), float(ys[i]), float(z_top[i]) - 0.04))
        add_mesh(*quad_strip(sa, sb))

    trim_v = []
    trim_f = []

    def add_trim(verts, faces):
        nonlocal trim_v, trim_f
        base = len(trim_v)
        trim_v.extend(verts)
        trim_f.extend((a + base, b + base, c + base) for a, b, c in faces)

    # Thin black window frames along the belt and roof rail.
    for sign in (1.0, -1.0):
        outer, inner = [], []
        for i in range(i0, i3 + 1):
            x = sign * float(half_w[i])
            outer.append((x, float(ys[i]), float(belt_z[i])))
            inner.append((x * 0.98, float(ys[i]), float(belt_z[i]) + 0.025))
        add_trim(*quad_strip(outer, inner))
    # Lower bumper lips.
    for end in (0, n - 1):
        y = float(ys[end])
        hw = float(half_w[end])
        z0 = 0.08
        z1 = 0.22
        lip = [
            (-hw, y, z0), (hw, y, z0), (hw, y, z1), (-hw, y, z1),
        ]
        add_trim(lip, [(0, 1, 2), (0, 2, 3)])

    glass = _mesh_from(glass_v, glass_f) if glass_f else _mesh_from([(0, 0, 0), (0.01, 0, 0), (0, 0.01, 0)], [(0, 1, 2)])
    trim = _mesh_from(trim_v, trim_f) if trim_f else _mesh_from([(0, 0, 0), (0.01, 0, 0), (0, 0.01, 0)], [(0, 1, 2)])
    return glass, trim, (i0, i2)


def _wheel_wells(arches_y, arch_r, track):
    import numpy as np

    verts = []
    faces = []
    steps = 14
    for y, radius in zip(arches_y, arch_r):
        for sign in (1.0, -1.0):
            base = len(verts)
            cx = sign * track * 0.5
            for s in range(steps + 1):
                ang = np.pi * s / steps
                yy = y + np.cos(ang) * radius
                zz = 0.04 + np.sin(ang) * radius
                verts.append((cx - sign * 0.08, yy, zz))
                verts.append((cx + sign * 0.02, yy, zz))
            for s in range(steps):
                a = base + s * 2
                faces.append((a, a + 1, a + 3))
                faces.append((a, a + 3, a + 2))
    return _mesh_from(verts, faces)


def _interior(ys, z_top, z_bot, half_w, belt_z, marks):
    import numpy as np

    n = len(ys)
    i0 = int(np.clip(round(marks["windshield"] * (n - 1)), 1, n - 4))
    i1 = int(np.clip(round(marks["trunk"] * (n - 1)), i0 + 3, n - 2))
    y0 = float(ys[i0])
    y1 = float(ys[i1])
    floor_z = float(np.median(z_bot[i0:i1 + 1])) + 0.06
    roof_z = float(np.median(z_top[i0:i1 + 1])) - 0.06
    hw = float(np.median(half_w[i0:i1 + 1])) * 0.72
    parts_v = []
    parts_f = []

    def box(cx, cy, cz, sx, sy, sz):
        nonlocal parts_v, parts_f
        base = len(parts_v)
        hx, hy, hz = sx * 0.5, sy * 0.5, sz * 0.5
        corners = [
            (cx - hx, cy - hy, cz - hz), (cx + hx, cy - hy, cz - hz),
            (cx + hx, cy + hy, cz - hz), (cx - hx, cy + hy, cz - hz),
            (cx - hx, cy - hy, cz + hz), (cx + hx, cy - hy, cz + hz),
            (cx + hx, cy + hy, cz + hz), (cx - hx, cy + hy, cz + hz),
        ]
        parts_v.extend(corners)
        quads = [(0, 1, 2, 3), (4, 7, 6, 5), (0, 4, 5, 1), (1, 5, 6, 2), (2, 6, 7, 3), (3, 7, 4, 0)]
        for a, b, c, d in quads:
            parts_f.append((base + a, base + b, base + c))
            parts_f.append((base + a, base + c, base + d))

    box(0.0, 0.5 * (y0 + y1), floor_z, hw * 2.0, abs(y1 - y0), 0.04)
    box(0.0, 0.5 * (y0 + y1), roof_z, hw * 1.7, abs(y1 - y0) * 0.92, 0.03)
    dash_y = y0 + 0.18
    box(0.0, dash_y, floor_z + 0.28, hw * 1.8, 0.22, 0.22)
    box(0.0, dash_y + 0.16, floor_z + 0.16, 0.16, abs(y1 - y0) * 0.35, 0.12)
    # Steering wheel on the left (+X).
    box(hw * 0.42, dash_y + 0.08, floor_z + 0.38, 0.28, 0.04, 0.28)
    seat_y = y0 + abs(y1 - y0) * 0.38
    for sign in (1.0, -1.0):
        box(sign * hw * 0.42, seat_y, floor_z + 0.16, 0.38, 0.42, 0.12)
        box(sign * hw * 0.42, seat_y + 0.18, floor_z + 0.38, 0.38, 0.08, 0.36)
        box(sign * hw * 0.42, seat_y + abs(y1 - y0) * 0.38, floor_z + 0.16, 0.38, 0.40, 0.12)
        box(sign * hw * 0.42, seat_y + abs(y1 - y0) * 0.38 + 0.16, floor_z + 0.36, 0.38, 0.08, 0.32)
    return _mesh_from(parts_v, parts_f)


def _beamng_to_gltf(mesh):
    import numpy as np

    verts = np.asarray(mesh.vertices, dtype=np.float64)
    mesh.vertices = np.stack([verts[:, 0], verts[:, 2], verts[:, 1]], axis=1)
    return mesh


def generate_blueprint(root: str, image: str, out_glb: str) -> None:
    import json
    import numpy as np
    from PIL import Image
    import trimesh

    started = time.perf_counter()
    progress(8, "[1/5] Reading the 4-view blueprint...")
    rgb = np.asarray(Image.open(image).convert("RGB"))
    ink = _clean_blueprint_mask(rgb)
    views = _four_components(ink)
    if len(views) < 4:
        raise RuntimeError("Could not find four separate car views on this blueprint.")
    classified = _classify_views(views, rgb.shape[1], rgb.shape[0])
    crops = {}
    for name, item in classified.items():
        crops[name] = _crop_view(rgb, item["mask"], item["box"])
    side_rgb, side_mask = _orient_length(crops["side"][1], crops["side"][0], True)
    top_rgb, top_mask = _orient_length(crops["top"][1], crops["top"][0], True)
    front_rgb, front_mask = crops["front"]
    rear_rgb, rear_mask = crops["rear"]
    side_mask = _as_mask2d(side_mask)
    top_mask = _as_mask2d(top_mask)
    front_mask = _as_mask2d(front_mask)
    rear_mask = _as_mask2d(rear_mask)
    status("[1/5] Reading the 4-view blueprint... done in " + f"{time.perf_counter() - started:.1f}s")

    progress(24, "[2/5] Measuring curves, wheelbase, greenhouse, and paint...")
    side_top, side_bot = _column_edges(side_mask)
    arches_px, rocker_px = _detect_arches(side_bot, side_mask.shape[0])
    side_bot = _rocker_bottom(side_bot, arches_px, rocker_px)
    radius_px = float(np.mean([arch[1] for arch in arches_px]))
    # Wheel radius in the drawing sets the meter scale. 0.33 m is only the fallback tire size.
    radius = 0.33
    meters_per_px = radius / max(radius_px, 1.0)
    length = float(side_mask.shape[1] * meters_per_px)
    # Keep measured proportions if the wheel scale lands outside a plausible car length.
    if length < 2.8 or length > 6.4:
        meters_per_px *= float(np.clip(length, 2.8, 6.4)) / max(length, 1e-4)
        length = float(side_mask.shape[1] * meters_per_px)
    height = float(side_mask.shape[0] * meters_per_px)
    top_half_px = _half_width_profile(top_mask)
    width = float(max(np.max(top_half_px) * 2.0 * (side_mask.shape[1] / max(top_mask.shape[1], 1)) * meters_per_px, 1.2))
    if front_mask.shape[1] > 8:
        front_half = _view_half_width_at(front_mask, 0.55)
        front_width = front_half * 2.0 * (height / max(front_mask.shape[0], 1))
        if 1.2 <= front_width <= 2.6:
            width = float(0.5 * (width + front_width))
    width = float(np.clip(width, 1.35, 2.35))
    height = float(np.clip(height, 1.05, 2.20))

    stations = 64
    side_h = float(side_mask.shape[0])
    z_top = (side_h - _resample(side_top, stations)) * meters_per_px
    z_bot = (side_h - _resample(side_bot, stations)) * meters_per_px
    height = float(np.clip(np.max(z_top), 1.05, 2.40))
    marks = _landmarks(z_top)
    z_top = _smooth_curve(z_top, 9, marks["corners"])
    z_bot = _smooth_curve(z_bot, 7)
    z_bot = np.clip(z_bot, 0.08, None)
    z_top = np.maximum(z_top, z_bot + 0.28)
    half_src = _resample(top_half_px, stations) * (width * 0.5) / max(float(np.max(top_half_px)), 1.0)
    half_w = _smooth_curve(half_src, 9)
    half_w = np.clip(half_w, width * 0.18, width * 0.52)

    front_h = max(front_mask.shape[0] - 1, 1)
    roof_half = []
    shoulder_half = []
    belt = []
    for i in range(stations):
        zt = float(z_top[i])
        zb = float(z_bot[i])
        belt_z = zb + (zt - zb) * 0.62
        belt.append(belt_z)
        roof_v = 1.0 - np.clip((zt - 0.04) / max(height, 1e-4), 0.0, 1.0)
        shoulder_v = 1.0 - np.clip((belt_z - 0.08) / max(height, 1e-4), 0.0, 1.0)
        roof_px = _view_half_width_at(front_mask, roof_v) 
        shoulder_px = _view_half_width_at(front_mask, shoulder_v)
        scale = (width * 0.5) / max(_view_half_width_at(front_mask, 0.55), 1.0)
        roof_half.append(max(0.12, roof_px * scale))
        shoulder_half.append(max(roof_half[-1], shoulder_px * scale if shoulder_px > 0 else half_w[i]))
    roof_half = _smooth_curve(roof_half, 7)
    shoulder_half = _smooth_curve(shoulder_half, 7)
    belt = _smooth_curve(belt, 7)

    ys = np.linspace(-length * 0.5, length * 0.5, stations)
    arches_y = []
    arch_r = []
    for center, rad in arches_px:
        u = center / max(side_mask.shape[1] - 1, 1)
        arches_y.append(-length * 0.5 + u * length)
        arch_r.append(max(0.22, rad * meters_per_px))
    front_station = float((arches_y[0] + length * 0.5) / length)
    rear_station = float((arches_y[1] + length * 0.5) / length)
    track = float(np.clip(width * 0.86, 1.15, width * 0.96))
    paint = _paint_hex(side_rgb, side_mask)
    status("Blueprint size " + f"{length:.2f} x {width:.2f} x {height:.2f} m, paint {paint}")

    progress(48, "[3/5] Lofting a smooth multi-part body from the measured curves...")
    cabin = (
        int(np.clip(round(marks["roofFront"] * (stations - 1)), 1, stations - 3)),
        int(np.clip(round(marks["roofRear"] * (stations - 1)), 2, stations - 2)),
    )
    body = _loft_body(ys, z_top, z_bot, half_w, belt, roof_half, shoulder_half, arches_y, arch_r, cabin)
    glass, trim, _cabin = _glass_and_trim(ys, z_top, half_w, belt, roof_half, marks)
    wells = _wheel_wells(arches_y, arch_r, track)
    interior = _interior(ys, z_top, z_bot, half_w, belt, marks)
    status("[3/5] Lofting a smooth multi-part body... done")

    progress(74, "[4/5] Building glass, cabin, trim, and wheel wells...")
    parts = {
        "body_paint": body,
        "glass_windows": glass,
        "interior_cabin": interior,
        "trim_black": trim,
        "wheel_wells": wells,
    }
    scene = trimesh.Scene()
    for name, mesh in parts.items():
        if mesh is None or len(mesh.faces) == 0:
            raise RuntimeError("Blueprint part " + name + " has no triangles.")
        scene.add_geometry(_beamng_to_gltf(mesh), geom_name=name, node_name=name)
    if os.path.isfile(out_glb):
        os.remove(out_glb)
    scene.export(out_glb)

    def anchor(station, x, z):
        y = -length * 0.5 + float(station) * length
        return [float(x), float(y), float(z)]

    nose_z = float(z_bot[3] + 0.58 * (z_top[3] - z_bot[3]))
    tail_z = float(z_bot[-4] + 0.55 * (z_top[-4] - z_bot[-4]))
    mirror_i = cabin[0]
    sidecar = os.path.splitext(out_glb)[0] + ".wheels.json"
    with open(sidecar, "w", encoding="utf-8") as handle:
        json.dump({
            "mode": "blueprint",
            "length": length,
            "width": width,
            "height": height,
            "track": track,
            "radius": float(np.mean(arch_r)),
            "frontStation": front_station,
            "rearStation": rear_station,
            "paint": paint,
            "spoiler": bool(marks["spoiler"]),
            "windshieldBase": marks["windshield"],
            "roofFront": marks["roofFront"],
            "roofRear": marks["roofRear"],
            "trunkBase": marks["trunk"],
            "anchors": {
                "headlight": anchor(0.04, width * 0.32, nose_z),
                "grille": anchor(0.02, 0.0, nose_z * 0.85),
                "taillight": anchor(0.96, width * 0.32, tail_z),
                "mirror": anchor(marks["roofFront"], width * 0.50, float(belt[mirror_i])),
                "exhaust": anchor(0.98, width * 0.22, 0.22),
                "handle": anchor(0.48, width * 0.50, float(belt[stations // 2]) - 0.08),
                "diffuser": anchor(0.97, 0.0, 0.18),
                "spoiler": anchor(0.90, 0.0, float(z_top[int(stations * 0.90)])),
            },
        }, handle)
    if not os.path.isfile(out_glb) or os.path.getsize(out_glb) < 64:
        raise RuntimeError("The 4-view blueprint reconstructor did not write a GLB.")
    progress(100, "4-view blueprint car written in " + f"{time.perf_counter() - started:.1f}s.")
    status("[5/5] Wrote a smooth multi-part car measured from the four blueprint views.")


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=["detect", "install", "generate"])
    parser.add_argument("--root", default=os.path.join(os.path.expanduser("~"), "BeamNGModStudio", "local3d"))
    parser.add_argument("--image")
    parser.add_argument("--out")
    parser.add_argument("--hunyuan", action="store_true")
    parser.add_argument("--mode", default="auto", choices=["auto", "blueprint", "photo"])
    args = parser.parse_args()
    try:
        if args.command == "detect":
            detect()
        elif args.command == "install":
            install(args.root, args.hunyuan)
        else:
            if not args.image or not args.out:
                raise RuntimeError("generate needs --image and --out")
            if not os.path.isfile(args.image):
                raise RuntimeError("Image not found: " + args.image)
            mode = args.mode
            if mode == "auto":
                mode = "blueprint" if looks_like_four_view(args.image) else "photo"
                status("Auto-detect chose " + ("4-view blueprint reconstruction." if mode == "blueprint" else "single-photo 3D AI."))
            if mode == "blueprint":
                generate_blueprint(args.root, args.image, args.out)
            elif args.hunyuan:
                generate_hunyuan(args.root, args.image, args.out)
            else:
                generate_triposr(args.root, args.image, args.out)
            print("GLB " + args.out, flush=True)
        return 0
    except Exception as ex:
        print("ERROR " + str(ex), flush=True)
        traceback.print_exc()
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
