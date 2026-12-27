# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Headless Blender 4.5 converter. Preserves artist topology: no voxel remesh, no decimate.
import json
import math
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


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_model(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    elif ext in (".glb", ".gltf"):
        bpy.ops.import_scene.gltf(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        if hasattr(bpy.ops.wm, "obj_import"):
            bpy.ops.wm.obj_import(filepath=path)
        else:
            bpy.ops.import_scene.obj(filepath=path)
    elif ext == ".dae":
        bpy.ops.wm.collada_import(filepath=path)
    else:
        raise RuntimeError("Unsupported artist model: " + ext)


def mesh_objects():
    return [o for o in bpy.context.scene.objects if o.type == "MESH" and o.data and len(o.data.vertices) > 0]


def world_bounds(objects):
    mins = Vector((1e9, 1e9, 1e9))
    maxs = Vector((-1e9, -1e9, -1e9))
    for obj in objects:
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            mins.x, mins.y, mins.z = min(mins.x, p.x), min(mins.y, p.y), min(mins.z, p.z)
            maxs.x, maxs.y, maxs.z = max(maxs.x, p.x), max(maxs.y, p.y), max(maxs.z, p.z)
    return mins, maxs


def apply_all(objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
    if objects:
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)


def classify(name):
    n = name.lower()
    if any(k in n for k in ("wheel", "tire", "tyre", "rim")):
        return "wheel"
    if any(k in n for k in ("glass", "window", "windshield", "windscreen")):
        return "glass"
    if any(k in n for k in ("interior", "seat", "dash", "steer", "cabin", "cockpit")):
        return "interior"
    if any(k in n for k in ("light", "lamp", "headlamp", "taillight", "signal", "indicator")):
        return "light"
    return "body"


def looks_like_wheel(obj, mins):
    bmin, bmax = world_bounds([obj])
    height = bmax.z - bmin.z
    length = bmax.y - bmin.y
    width = bmax.x - bmin.x
    if bmin.z > mins.z + 0.28:
        return False
    if height < 0.32 or height > 1.15:
        return False
    if abs(height - length) > 0.28:
        return False
    if width > height * 0.9:
        return False
    return True


def corner_of(obj, center):
    c = sum((obj.matrix_world @ Vector(b) for b in obj.bound_box), Vector()) / 8.0
    left = c.x >= center.x
    front = c.y <= center.y
    if front and left:
        return "FL"
    if front and not left:
        return "FR"
    if (not front) and left:
        return "RL"
    return "RR"


def ensure_material(name, color, metallic, roughness, alpha):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        if "Metallic" in bsdf.inputs:
            bsdf.inputs["Metallic"].default_value = metallic
        if "Roughness" in bsdf.inputs:
            bsdf.inputs["Roughness"].default_value = roughness
        if "Alpha" in bsdf.inputs:
            bsdf.inputs["Alpha"].default_value = alpha
        if "Coat Weight" in bsdf.inputs:
            bsdf.inputs["Coat Weight"].default_value = 1.0 if alpha > 0.9 else 0.4
    if alpha < 0.99:
        mat.blend_method = "BLEND"
    return mat


def add_interior(mins, maxs):
    # Exterior-only artist cars get a cabin shell behind the glass. Artist interiors stay untouched.
    cx = (mins.x + maxs.x) * 0.5
    cy = (mins.y + maxs.y) * 0.5
    length = maxs.y - mins.y
    width = maxs.x - mins.x
    height = maxs.z - mins.z
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=(cx, cy + length * 0.02, mins.z + height * 0.38))
    cabin = bpy.context.active_object
    cabin.name = "InteriorCabin"
    cabin.scale = (width * 0.62, length * 0.34, height * 0.28)
    bpy.ops.object.transform_apply(scale=True)
    cabin.data.materials.append(ensure_material("bms_interior", (0.08, 0.08, 0.09), 0.0, 0.7, 1.0))
    return cabin


def write_dae(path, objects):
    # Native Collada when this Blender build still ships it. Otherwise write Collada 1.4.1 directly.
    if hasattr(bpy.ops.wm, "collada_export"):
        try:
            bpy.ops.wm.collada_export(filepath=path, apply_modifiers=True)
            if os.path.isfile(path) and os.path.getsize(path) > 64:
                return
        except Exception:
            pass
    lines = [
        '<?xml version="1.0" encoding="utf-8"?>',
        '<COLLADA xmlns="http://www.collada.org/2005/11/COLLADASchema" version="1.4.1">',
        '  <asset><unit name="meter" meter="1"/><up_axis>Z_UP</up_axis></asset>',
        "  <library_geometries>",
    ]
    visuals = []
    for obj in objects:
        mesh = obj.data
        mesh.calc_loop_triangles()
        gid = "".join(ch if ch.isalnum() or ch == "_" else "_" for ch in obj.name) or "mesh"
        positions = []
        normals = []
        uvs = []
        uv_layer = mesh.uv_layers.active.data if mesh.uv_layers.active else None
        for v in mesh.vertices:
            p = obj.matrix_world @ v.co
            positions.extend((p.x, p.y, p.z))
            n = (obj.matrix_world.to_3x3() @ v.normal).normalized()
            normals.extend((n.x, n.y, n.z))
        if uv_layer:
            for loop in mesh.loops:
                uv = uv_layer[loop.index].uv
                uvs.extend((uv.x, uv.y))
        indices = []
        for tri in mesh.loop_triangles:
            indices.extend(tri.vertices)
        lines.append(f'    <geometry id="{gid}-mesh" name="{gid}"><mesh>')
        lines.append(
            f'      <source id="{gid}-pos"><float_array id="{gid}-pos-array" count="{len(positions)}">{" ".join(f"{v:.6f}" for v in positions)}</float_array>'
        )
        lines.append(
            '        <technique_common><accessor source="#'
            + gid
            + '-pos-array" count="'
            + str(len(mesh.vertices))
            + '" stride="3"><param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/></accessor></technique_common></source>'
        )
        lines.append(
            f'      <source id="{gid}-nrm"><float_array id="{gid}-nrm-array" count="{len(normals)}">{" ".join(f"{v:.6f}" for v in normals)}</float_array>'
        )
        lines.append(
            '        <technique_common><accessor source="#'
            + gid
            + '-nrm-array" count="'
            + str(len(mesh.vertices))
            + '" stride="3"><param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/></accessor></technique_common></source>'
        )
        lines.append(f'      <vertices id="{gid}-verts"><input semantic="POSITION" source="#{gid}-pos"/></vertices>')
        lines.append(
            f'      <triangles count="{len(mesh.loop_triangles)}"><input semantic="VERTEX" source="#{gid}-verts" offset="0"/><input semantic="NORMAL" source="#{gid}-nrm" offset="0"/><p>{" ".join(str(i) for i in indices)}</p></triangles>'
        )
        lines.append("    </mesh></geometry>")
        visuals.append(gid)
    lines.append("  </library_geometries>")
    lines.append('  <library_visual_scenes><visual_scene id="Scene">')
    for gid in visuals:
        lines.append(f'    <node id="{gid}" name="{gid}"><instance_geometry url="#{gid}-mesh"/></node>')
    lines.append("  </visual_scene></library_visual_scenes>")
    lines.append('  <scene><instance_visual_scene url="#Scene"/></scene></COLLADA>')
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))


def main():
    args = argv_after_dash()
    src = arg(args, "--input")
    out = arg(args, "--out")
    if not src or not out:
        raise RuntimeError("bng_convert_artist_car.py needs --input and --out")
    os.makedirs(out, exist_ok=True)
    clear_scene()
    import_model(src)
    objects = mesh_objects()
    if not objects:
        raise RuntimeError("The artist file contains no mesh.")
    apply_all(objects)

    mins, maxs = world_bounds(objects)
    size = maxs - mins
    # Longest horizontal axis becomes length. Blender imports glTF as Z-up already.
    if size.x > size.y * 1.12:
        for obj in objects:
            obj.rotation_euler[2] = math.radians(90.0)
        apply_all(objects)
        mins, maxs = world_bounds(objects)
        size = maxs - mins

    length = max(size.x, size.y)
    scale = 1.0
    if length > 1000.0:
        scale = 0.001
    elif length > 50.0:
        scale = 0.01
    elif length > 20.0:
        scale = 0.0254
    if abs(scale - 1.0) > 1e-6:
        for obj in objects:
            obj.scale *= scale
        apply_all(objects)
        mins, maxs = world_bounds(objects)
        size = maxs - mins
        length = size.y

    if length < 2.2 or length > 7.6:
        fit = 4.6 / max(length, 0.05)
        for obj in objects:
            obj.scale *= fit
        apply_all(objects)
        mins, maxs = world_bounds(objects)

    # Nose to -Y: the narrower end faces forward.
    front_width = 0.0
    rear_width = 0.0
    mid_y = (mins.y + maxs.y) * 0.5
    for obj in objects:
        for corner in obj.bound_box:
            p = obj.matrix_world @ Vector(corner)
            if p.y < mid_y:
                front_width = max(front_width, abs(p.x))
            else:
                rear_width = max(rear_width, abs(p.x))
    if front_width > rear_width * 1.04:
        for obj in objects:
            obj.rotation_euler[2] = math.radians(180.0)
        apply_all(objects)
        mins, maxs = world_bounds(objects)

    center_x = (mins.x + maxs.x) * 0.5
    for obj in objects:
        obj.location.x -= center_x
        obj.location.z -= mins.z
    apply_all(objects)
    mins, maxs = world_bounds(objects)

    groups = {"body": [], "glass": [], "interior": [], "light": [], "wheel": []}
    named_wheels = [o for o in mesh_objects() if classify(o.name) == "wheel"]
    if len(named_wheels) < 4:
        for obj in mesh_objects():
            if classify(obj.name) == "body" and looks_like_wheel(obj, mins):
                obj.name = "Wheel_" + obj.name
    for obj in mesh_objects():
        kind = classify(obj.name)
        groups[kind].append(obj.name)
        if kind == "glass":
            obj.data.materials.clear()
            obj.data.materials.append(ensure_material("bms_glass", (0.12, 0.18, 0.22), 0.0, 0.04, 0.62))
        for poly in obj.data.polygons:
            poly.use_smooth = True

    if not groups["interior"]:
        cabin = add_interior(mins, maxs)
        groups["interior"].append(cabin.name)

    objects = mesh_objects()
    mins, maxs = world_bounds(objects)
    center = (mins + maxs) * 0.5
    wheels = []
    wheel_objs = [o for o in objects if classify(o.name) == "wheel"]
    radius = 0.33
    width = 0.22
    if wheel_objs:
        radii = []
        widths = []
        for obj in wheel_objs:
            bmin, bmax = world_bounds([obj])
            c = (bmin + bmax) * 0.5
            r = max(bmax.z - bmin.z, bmax.y - bmin.y) * 0.5
            radii.append(r)
            widths.append(max(0.12, bmax.x - bmin.x))
            wheels.append({"corner": corner_of(obj, center), "x": c.x, "y": c.y, "z": c.z, "radius": r})
        radius = sum(radii) / len(radii)
        width = sum(widths) / len(widths)
        tire_min = min(world_bounds([o])[0].z for o in wheel_objs)
        if abs(tire_min) > 1e-4:
            for obj in objects:
                obj.location.z -= tire_min
            apply_all(objects)
            for wheel in wheels:
                wheel["z"] -= tire_min

    def axle(corners):
        pts = [w for w in wheels if w["corner"] in corners]
        if len(pts) < 2:
            return None
        return pts

    front = axle(("FL", "FR"))
    rear = axle(("RL", "RR"))
    mins, maxs = world_bounds(mesh_objects())
    wheelbase = abs(((front[0]["y"] + front[1]["y"]) * 0.5) - ((rear[0]["y"] + rear[1]["y"]) * 0.5)) if front and rear else (maxs.y - mins.y) * 0.58
    front_track = abs(front[0]["x"] - front[1]["x"]) if front else (maxs.x - mins.x) * 0.82
    rear_track = abs(rear[0]["x"] - rear[1]["x"]) if rear else front_track

    blend = os.path.join(out, "car_project.blend")
    glb = os.path.join(out, "car_viewport.glb")
    dae = os.path.join(out, "car_beamng.dae")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", export_apply=True)
    write_dae(dae, mesh_objects())

    materials = {
        "bms_body": {"color": "#C5CDD6", "metallic": 0.45, "roughness": 0.16, "clearcoat": 1.0},
        "bms_glass": {"color": "#2E4658", "metallic": 0.0, "roughness": 0.04, "opacity": 0.62},
        "bms_interior": {"color": "#1A1C20", "metallic": 0.0, "roughness": 0.7},
        "bms_light": {"color": "#F2F6F8", "metallic": 0.1, "roughness": 0.08},
        "bms_rubber": {"color": "#1A1A1A", "metallic": 0.0, "roughness": 0.88},
    }
    with open(os.path.join(out, "main.materials.json"), "w", encoding="utf-8") as handle:
        json.dump(materials, handle, indent=2)

    meta = {
        "length": maxs.y - mins.y,
        "width": maxs.x - mins.x,
        "height": maxs.z - mins.z,
        "wheelbase": wheelbase,
        "frontTrack": front_track,
        "rearTrack": rear_track,
        "wheelRadius": radius,
        "wheelWidth": width,
        "wheels": wheels,
        "parts": groups,
        "blend": blend,
        "glb": glb,
        "dae": dae,
    }
    with open(os.path.join(out, "car_rig_meta.json"), "w", encoding="utf-8") as handle:
        json.dump(meta, handle, indent=2)
    print("BMS_CONVERT_OK " + os.path.join(out, "car_rig_meta.json"))


if __name__ == "__main__":
    main()
