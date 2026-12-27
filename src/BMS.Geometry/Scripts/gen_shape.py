# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Hunyuan3D-2mv Turbo shape generation. Process exits so GPU memory is freed before Blender.
import json
import os
import sys

from PIL import Image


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


def load_view(folder, name):
    path = os.path.join(folder, name + ".png")
    if not os.path.isfile(path):
        return None
    return Image.open(path).convert("RGBA")


def as_mesh(result):
    if isinstance(result, (list, tuple)):
        return result[0]
    return result


def local_root(weights, folder):
    return os.path.abspath(os.path.join(weights, folder)).replace("\\", "/")


def require_file(folder, name):
    path = os.path.join(folder, name)
    if not os.path.isfile(path):
        raise RuntimeError("Missing local Hunyuan3D weight file: " + path)
    return path


def main():
    args = argv_after_dash()
    views = arg(args, "--views")
    out = arg(args, "--out")
    weights = arg(args, "--weights")
    repo = arg(args, "--repo")
    if not views or not out:
        raise RuntimeError("gen_shape.py needs --views and --out")
    if repo and os.path.isdir(repo) and repo not in sys.path:
        sys.path.insert(0, repo)
    if not weights:
        raise RuntimeError("gen_shape.py needs --weights pointing at the local Hunyuan3D folders")

    os.environ["HF_HUB_OFFLINE"] = "1"
    os.environ["HY3DGEN_MODELS"] = os.path.abspath(weights)
    os.environ.setdefault("HF_HOME", os.path.join(os.path.dirname(weights), "hf"))

    import torch
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline
    from hy3dgen.shapegen.models.autoencoders import ShapeVAE

    if not torch.cuda.is_available():
        raise RuntimeError("Hunyuan3D needs an NVIDIA CUDA GPU. Install the current NVIDIA driver for the RTX 5060 Ti and retry.")

    meta_path = os.path.join(views, "views_meta.json")
    mode = "photo"
    if os.path.isfile(meta_path):
        with open(meta_path, encoding="utf-8") as handle:
            mode = json.load(handle).get("mode", "photo")

    images = {}
    for name in ("front", "left", "back", "right"):
        image = load_view(views, name)
        if image is not None:
            images[name] = image
    multi = mode == "blueprint" and len(images) >= 3
    if not images:
        raise RuntimeError("No prepared views were found for Hunyuan3D.")

    torch.cuda.reset_peak_memory_stats()
    torch.cuda.empty_cache()

    vae_root = local_root(weights, "Hunyuan3D-2")
    vae_dir = os.path.join(vae_root, "hunyuan3d-vae-v2-0-turbo")
    require_file(vae_dir, "config.yaml")
    require_file(vae_dir, "model.fp16.safetensors")

    if multi:
        print("Loading Hunyuan3D-2mv Turbo...")
        dit_root = local_root(weights, "Hunyuan3D-2mv")
        dit_dir = os.path.join(dit_root, "hunyuan3d-dit-v2-mv-turbo")
        require_file(dit_dir, "config.yaml")
        require_file(dit_dir, "model.fp16.safetensors")
        pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
            dit_root,
            subfolder="hunyuan3d-dit-v2-mv-turbo",
            variant="fp16",
            use_safetensors=True,
            local_files_only=True,
        )
        payload = images
    else:
        print("Loading Hunyuan3D-2mini Turbo...")
        dit_root = local_root(weights, "Hunyuan3D-2mini")
        dit_dir = os.path.join(dit_root, "hunyuan3d-dit-v2-mini-turbo")
        require_file(dit_dir, "config.yaml")
        require_file(dit_dir, "model.fp16.safetensors")
        pipe = Hunyuan3DDiTFlowMatchingPipeline.from_pretrained(
            dit_root,
            subfolder="hunyuan3d-dit-v2-mini-turbo",
            variant="fp16",
            use_safetensors=True,
            local_files_only=True,
        )
        payload = images.get("front") or next(iter(images.values()))

    pipe.vae = ShapeVAE.from_pretrained(
        vae_root,
        subfolder="hunyuan3d-vae-v2-0-turbo",
        variant="fp16",
        use_safetensors=True,
    )
    pipe.enable_flashvdm(mc_algo="mc", replace_vae=False)

    steps = 20 if multi else 5
    octree = 320 if multi else 380
    print("BMS_SHAPE_STEPS %d OCTREE %d" % (steps, octree))
    try:
        mesh = as_mesh(pipe(
            image=payload,
            num_inference_steps=steps,
            octree_resolution=octree,
            num_chunks=20000,
            mc_algo="mc",
            generator=torch.manual_seed(12345),
            output_type="trimesh",
        ))
    except RuntimeError as exc:
        if not multi or "out of memory" not in str(exc).lower():
            raise
        print("VRAM tight, retrying blueprint octree_resolution=256")
        torch.cuda.empty_cache()
        mesh = as_mesh(pipe(
            image=payload,
            num_inference_steps=steps,
            octree_resolution=256,
            num_chunks=20000,
            mc_algo="mc",
            generator=torch.manual_seed(12345),
            output_type="trimesh",
        ))
    os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
    # Caller passes raw_ai.glb. Blender reads that file after this process exits.
    mesh.export(out)
    peak = torch.cuda.max_memory_allocated() / (1024 * 1024)
    print("BMS_SHAPE_MESH verts=%d faces=%d" % (len(mesh.vertices), len(mesh.faces)))
    print("BMS_SHAPE_OK " + out)
    print("PEAK_VRAM_MB " + f"{peak:.1f}")
    del mesh
    del pipe
    torch.cuda.empty_cache()


if __name__ == "__main__":
    main()
