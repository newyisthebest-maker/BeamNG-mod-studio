# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Headless showroom render for an artist car. EEVEE Next when available, otherwise Cycles GPU.
import os
import sys

import bpy
from mathutils import Vector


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
    src = arg(args, "--input")
    out = arg(args, "--out")
    if not src or not out:
        raise RuntimeError("bng_render_showroom.py needs --input and --out")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    ext = os.path.splitext(src)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=src)
    elif ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=src)
    elif ext == ".dae":
        bpy.ops.wm.collada_import(filepath=src)
    elif ext == ".obj":
        if hasattr(bpy.ops.wm, "obj_import"):
            bpy.ops.wm.obj_import(filepath=src)
        else:
            bpy.ops.import_scene.obj(filepath=src)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=src)
    else:
        raise RuntimeError("Showroom render needs a .blend, .glb, .gltf, .dae, .obj, or .fbx file.")

    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    if not meshes:
        raise RuntimeError("Nothing to render.")
    mins = Vector((1e9, 1e9, 1e9))
    maxs = Vector((-1e9, -1e9, -1e9))
    for obj in meshes:
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            mins = Vector((min(mins.x, p.x), min(mins.y, p.y), min(mins.z, p.z)))
            maxs = Vector((max(maxs.x, p.x), max(maxs.y, p.y), max(maxs.z, p.z)))
    center = (mins + maxs) * 0.5
    span = max((maxs - mins).length, 1.0)

    bpy.ops.mesh.primitive_plane_add(size=span * 6.0, location=(center.x, center.y, mins.z - 0.002))
    floor = bpy.context.active_object
    floor.name = "ShowroomFloor"
    mat = bpy.data.materials.new("ShowroomFloor")
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (0.04, 0.042, 0.048, 1.0)
        bsdf.inputs["Roughness"].default_value = 0.08
        bsdf.inputs["Metallic"].default_value = 0.35
    floor.data.materials.append(mat)

    world = bpy.data.worlds.new("StudioWorld")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0.62, 0.66, 0.72, 1.0)
        bg.inputs[1].default_value = 1.15

    cam_data = bpy.data.cameras.new("ShowroomCamera")
    cam = bpy.data.objects.new("ShowroomCamera", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    cam.location = (center.x + span * 0.85, center.y - span * 1.15, center.z + span * 0.42)
    direction = center - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()

    light_data = bpy.data.lights.new("Softbox", "AREA")
    light_data.energy = 1200
    light_data.size = span * 1.4
    light = bpy.data.objects.new("Softbox", light_data)
    bpy.context.scene.collection.objects.link(light)
    light.location = (center.x, center.y, maxs.z + span * 0.8)

    scene = bpy.context.scene
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.filepath = out
    scene.render.image_settings.file_format = "PNG"
    engines = {item.identifier for item in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items}
    if "BLENDER_EEVEE_NEXT" in engines:
        scene.render.engine = "BLENDER_EEVEE_NEXT"
    elif "BLENDER_EEVEE" in engines:
        scene.render.engine = "BLENDER_EEVEE"
    else:
        scene.render.engine = "CYCLES"
        scene.cycles.device = "GPU"
        scene.cycles.samples = 64
        prefs = bpy.context.preferences.addons.get("cycles")
        if prefs:
            cprefs = prefs.preferences
            for device_type in ("OPTIX", "CUDA", "HIP", "ONEAPI"):
                try:
                    cprefs.compute_device_type = device_type
                    cprefs.get_devices()
                    if any(d.use or True for d in cprefs.devices):
                        for device in cprefs.devices:
                            device.use = True
                        break
                except Exception:
                    continue
    bpy.ops.render.render(write_still=True)
    print("BMS_RENDER_OK " + out)


if __name__ == "__main__":
    main()
