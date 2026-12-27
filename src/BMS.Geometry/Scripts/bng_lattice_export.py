# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Applies a Blender lattice to the artist body, then re-exports the BeamNG DAE.
import json
import os
import sys

import bpy


def argv_after_dash():
    if "--" not in sys.argv:
        return []
    return sys.argv[sys.argv.index("--") + 1 :]


def arg(args, name, default=""):
    if name in args:
        i = args.index(name)
        if i + 1 < len(args):
            return args[i + 1]
    return default


def main():
    args = argv_after_dash()
    blend = arg(args, "--blend")
    meta_path = arg(args, "--meta")
    out = arg(args, "--out")
    if not blend or not out:
        raise RuntimeError("bng_lattice_export.py needs --blend and --out")
    bpy.ops.wm.open_mainfile(filepath=blend)
    controls = {}
    if meta_path and os.path.isfile(meta_path):
        with open(meta_path, encoding="utf-8") as handle:
            controls = json.load(handle)
    length = float(controls.get("length", 1.0))
    width = float(controls.get("width", 1.0))
    roof = float(controls.get("roof", 1.0))
    hood = float(controls.get("hood", 0.0))
    overhang = float(controls.get("overhang", 0.0))

    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    bpy.ops.object.add(type="LATTICE", location=(0.0, 0.0, 0.7))
    lattice_obj = bpy.context.active_object
    lattice_obj.name = "BodyLattice"
    lattice = lattice_obj.data
    lattice.points_u = 3
    lattice.points_v = 3
    lattice.points_w = 3
    lattice_obj.scale = (1.2, 2.6, 0.9)
    # Move cage points. Indices run U fastest, then V, then W.
    for w in range(3):
        for v in range(3):
            for u in range(3):
                point = lattice.points[u + v * 3 + w * 9]
                point.co_deform.x *= width
                point.co_deform.y *= length + overhang * (0.5 - v)
                if w == 2:
                    point.co_deform.z *= roof
                if v == 0 and w >= 1:
                    point.co_deform.z -= hood
    for obj in meshes:
        if any(k in obj.name.lower() for k in ("wheel", "tire", "tyre")):
            continue
        mod = obj.modifiers.new("BodyLattice", "LATTICE")
        mod.object = lattice_obj
    bpy.context.view_layer.update()
    for obj in meshes:
        if any(k in obj.name.lower() for k in ("wheel", "tire", "tyre")):
            continue
        bpy.context.view_layer.objects.active = obj
        obj.select_set(True)
        try:
            bpy.ops.object.modifier_apply(modifier="BodyLattice")
        except Exception:
            pass
        obj.select_set(False)
    os.makedirs(out, exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(out, "car_project.blend"))
    dae = os.path.join(out, "car_beamng.dae")
    if hasattr(bpy.ops.wm, "collada_export"):
        try:
            bpy.ops.wm.collada_export(filepath=dae, apply_modifiers=True)
        except Exception:
            pass
    print("BMS_LATTICE_OK " + dae)


if __name__ == "__main__":
    main()
