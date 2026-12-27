# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

"""Generate BeamNG Mod Studio starter bodies and fixtures with headless Blender.

Run:
    blender --background --python scripts/generate_blender_assets.py

Coordinates match BeamNG while modeling: +X left, -Y forward, +Z up.
The glTF exporter converts that Z-up scene to Y-up GLB.
"""

from __future__ import annotations

import math
import os

import bmesh
import bpy
from mathutils import Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
OUT = os.path.join(ROOT, "src", "BMS.App", "Assets", "Models")


def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0


def material(name, color, metallic=0.0, roughness=0.45, alpha=1.0, emission=None, emission_strength=0.0):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()
    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Alpha" in bsdf.inputs:
        bsdf.inputs["Alpha"].default_value = alpha
    if emission is not None and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    elif emission is not None and "Emission" in bsdf.inputs:
        bsdf.inputs["Emission"].default_value = (*emission, 1.0)
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    if alpha < 0.999:
        mat.blend_method = "BLEND"
    mat.diffuse_color = (*color, alpha)
    return mat


def ensure_materials():
    material("BodyPaint", (0.72, 0.76, 0.80), 0.15, 0.28)
    material("WindowGlass", (0.25, 0.42, 0.52), 0.0, 0.05, 0.38)
    material("DarkTrim", (0.05, 0.055, 0.06), 0.05, 0.62)
    material("WheelWell", (0.03, 0.03, 0.035), 0.0, 0.85)
    material("Chrome", (0.82, 0.84, 0.86), 1.0, 0.12)
    material("ClearLens", (0.85, 0.90, 0.95), 0.0, 0.04, 0.45)
    material("TintLens", (0.35, 0.04, 0.04), 0.0, 0.08, 0.55)
    material("LedWhite", (0.95, 0.97, 1.0), 0.0, 0.2, 1.0, (0.85, 0.92, 1.0), 6.0)
    material("LedRed", (0.85, 0.05, 0.04), 0.0, 0.25, 1.0, (1.0, 0.05, 0.03), 5.0)
    material("Rubber", (0.03, 0.03, 0.035), 0.0, 0.78)
    material("Alloy", (0.62, 0.64, 0.67), 0.9, 0.22)
    material("BrakeDisc", (0.45, 0.46, 0.48), 0.7, 0.35)
    material("Caliper", (0.72, 0.08, 0.06), 0.2, 0.35)
    material("Carbon", (0.04, 0.04, 0.045), 0.35, 0.32)
    material("Plate", (0.92, 0.92, 0.88), 0.0, 0.4)


def link(obj):
    bpy.context.scene.collection.objects.link(obj)
    return obj


def new_mesh_object(name, bm, mats):
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    link(obj)
    for mat in mats:
        obj.data.materials.append(bpy.data.materials[mat])
    return obj


def shade_smooth(obj):
    mesh = obj.data
    for poly in mesh.polygons:
        poly.use_smooth = True
    if hasattr(mesh, "use_auto_smooth"):
        mesh.use_auto_smooth = True
        mesh.auto_smooth_angle = math.radians(40)


def apply_mods(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    for mod in list(obj.modifiers):
        try:
            bpy.ops.object.modifier_apply(modifier=mod.name)
        except Exception:
            pass
    obj.select_set(False)


def add_subsurf(obj, levels=1):
    mod = obj.modifiers.new("Subsurf", "SUBSURF")
    mod.levels = levels
    mod.render_levels = levels
    apply_mods(obj)


def add_bevel(obj, width=0.012, segments=3):
    mod = obj.modifiers.new("Bevel", "BEVEL")
    mod.width = width
    mod.segments = segments
    mod.limit_method = "ANGLE"
    apply_mods(obj)


def set_mat(obj, name):
    obj.data.materials.clear()
    obj.data.materials.append(bpy.data.materials[name])


def apply_scale(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.transform_apply(scale=True, rotation=True)
    obj.select_set(False)


def rounded_box(name, size, loc, mat, bevel=0.012, subsurf=1):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    bpy.ops.object.transform_apply(scale=True)
    set_mat(obj, mat)
    add_bevel(obj, min(bevel, min(size) * 0.35), 3)
    if subsurf:
        add_subsurf(obj, subsurf)
    shade_smooth(obj)
    return obj


def cylinder(name, radius, depth, loc, mat, rot=(0, 0, 0), verts=32):
    bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=radius, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    set_mat(obj, mat)
    add_bevel(obj, min(0.006, radius * 0.18), 2)
    shade_smooth(obj)
    return obj


def uv_sphere(name, radius, loc, mat, segments=24, rings=14):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, radius=radius, location=loc)
    obj = bpy.context.active_object
    obj.name = name
    set_mat(obj, mat)
    shade_smooth(obj)
    return obj


def torus(name, major, minor, loc, mat, rot=(0, 0, 0), major_seg=36, minor_seg=14):
    bpy.ops.mesh.primitive_torus_add(
        major_radius=major,
        minor_radius=minor,
        major_segments=major_seg,
        minor_segments=minor_seg,
        location=loc,
        rotation=rot,
    )
    obj = bpy.context.active_object
    obj.name = name
    set_mat(obj, mat)
    shade_smooth(obj)
    return obj


def cone(name, r1, r2, depth, loc, mat, rot=(0, 0, 0), verts=28):
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r1, radius2=r2, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    set_mat(obj, mat)
    shade_smooth(obj)
    return obj


def select_only(objs):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objs:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


def join_selected(name):
    objs = [obj for obj in bpy.context.selected_objects]
    if len(objs) == 1:
        objs[0].name = name
        shade_smooth(objs[0])
        return objs[0]
    bpy.ops.object.join()
    obj = bpy.context.active_object
    obj.name = name
    shade_smooth(obj)
    return obj


def export_glb(path, objs):
    select_only(objs)
    bpy.ops.export_scene.gltf(
        filepath=path,
        export_format="GLB",
        use_selection=True,
        export_apply=True,
        export_texcoords=True,
        export_normals=True,
        export_materials="EXPORT",
        export_yup=True,
        export_draco_mesh_compression_enable=False,
    )


def lerp(a, b, t):
    return a + (b - a) * t


def sample_keys(keys, count):
    keys = sorted(keys, key=lambda k: k["y"])
    y0, y1 = keys[0]["y"], keys[-1]["y"]
    out = []
    for i in range(count):
        y = lerp(y0, y1, i / (count - 1))
        for a, b in zip(keys, keys[1:]):
            if a["y"] <= y <= b["y"] or b is keys[-1]:
                span = max(1e-5, b["y"] - a["y"])
                t = max(0.0, min(1.0, (y - a["y"]) / span))
                t = t * t * (3 - 2 * t)
                item = {"y": y}
                for key in a:
                    if key == "y":
                        continue
                    item[key] = lerp(a[key], b[key], t)
                out.append(item)
                break
    return out


def loft_body(name, keys, stations=36, rings=14):
    samples = sample_keys(keys, stations)
    bm = bmesh.new()
    grid = []
    for sample in samples:
        row = []
        hw = sample["hw"]
        floor = sample["floor"]
        belt = sample["belt"]
        roof = sample["roof"]
        roof_hw = sample["roof_hw"]
        for i in range(rings):
            t = i / (rings - 1)
            if t <= 0.16:
                u = t / 0.16
                x = hw * 0.50 * u
                z = floor
            elif t <= 0.34:
                u = (t - 0.16) / 0.18
                x = lerp(hw * 0.50, hw, u)
                z = lerp(floor, floor + 0.07, u)
            elif t <= 0.54:
                u = (t - 0.34) / 0.20
                x = lerp(hw, hw * 0.985, u)
                z = lerp(floor + 0.07, belt, u)
            elif t <= 0.78:
                u = (t - 0.54) / 0.24
                x = lerp(hw * 0.985, roof_hw, u)
                z = lerp(belt, roof - 0.025, u)
            else:
                u = (t - 0.78) / 0.22
                x = lerp(roof_hw, 0.0, u)
                z = lerp(roof - 0.025, roof, u)
            row.append(bm.verts.new((x, sample["y"], z)))
        left = []
        for i in range(rings - 2, 0, -1):
            src = row[i]
            left.append(bm.verts.new((-src.co.x, src.co.y, src.co.z)))
        grid.append(row + left)
    bm.verts.ensure_lookup_table()
    cols = len(grid[0])
    for s in range(len(grid) - 1):
        for c in range(cols):
            c2 = (c + 1) % cols
            bm.faces.new((grid[s][c], grid[s][c2], grid[s + 1][c2], grid[s + 1][c]))
    bm.faces.new(list(reversed(grid[0])))
    bm.faces.new(grid[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    obj = new_mesh_object(name, bm, ["BodyPaint", "WindowGlass", "DarkTrim", "WheelWell"])
    return obj, samples


def cut_arches(obj, samples, wheel_ys, radius):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    hw = max(s["hw"] for s in samples)
    for v in bm.verts:
        if abs(v.co.x) < hw * 0.52:
            continue
        for wy in wheel_ys:
            dy = v.co.y - wy
            radial = math.hypot(dy, v.co.z - radius)
            if radial < radius * 1.08 and v.co.z < radius * 1.9:
                lip = radius * 1.03
                if radial < lip:
                    scale = lip / max(radial, 1e-4)
                    v.co.y = wy + dy * scale
                    v.co.z = radius + (v.co.z - radius) * scale
                inset = 0.11 + 0.05 * max(0.0, 1.0 - radial / (radius * 1.08))
                v.co.x = math.copysign(max(hw * 0.40, abs(v.co.x) - inset), v.co.x)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()


def assign_body_materials(obj, samples):
    mesh = obj.data
    belt = sum(s["belt"] for s in samples) / len(samples)
    roof = max(s["roof"] for s in samples)
    y0 = samples[0]["y"]
    y1 = samples[-1]["y"]
    cabin0 = lerp(y0, y1, 0.26)
    cabin1 = lerp(y0, y1, 0.80)
    for poly in mesh.polygons:
        c = poly.center
        n = poly.normal
        slot = 0
        if c.z < 0.16 and abs(c.x) > 0.35:
            slot = 3
        elif c.z < belt * 0.42 and (c.y < y0 + 0.18 or c.y > y1 - 0.18):
            slot = 2
        elif cabin0 < c.y < cabin1 and c.z > belt + 0.03 and c.z < roof - 0.02 and abs(n.z) < 0.74:
            slot = 1
            for vi in poly.vertices:
                mesh.vertices[vi].co -= n * 0.02
        poly.material_index = slot
    mesh.update()


def carve_pickup_bed(obj, specs):
    mesh = obj.data
    bed_start = specs["L"] * 0.06
    bed_end = specs["L"] * 0.46
    for v in mesh.vertices:
        if bed_start < v.co.y < bed_end and abs(v.co.x) < specs["W"] * 0.40 and v.co.z > specs["belt"] - 0.04:
            v.co.z = specs["belt"] - 0.08
            if abs(v.co.x) > specs["W"] * 0.28:
                v.co.x *= 0.92
    mesh.update()


def finish_body(obj, samples, wheel_ys, radius):
    cut_arches(obj, samples, wheel_ys, radius)
    add_bevel(obj, 0.010, 2)
    add_subsurf(obj, 1)
    assign_body_materials(obj, samples)
    shade_smooth(obj)
    obj.location = (0, 0, 0)
    return obj


def body_keys(kind):
    specs = {
        "sports_coupe": dict(L=4.35, W=1.86, H=1.28, floor=0.14, belt=0.72, roof=1.26, nose=0.42, tail=0.62, cabin0=0.30, cabin1=0.70, roof_hw=0.62),
        "sedan": dict(L=4.62, W=1.80, H=1.44, floor=0.15, belt=0.78, roof=1.42, nose=0.46, tail=0.70, cabin0=0.28, cabin1=0.74, roof_hw=0.64),
        "muscle": dict(L=4.85, W=1.90, H=1.36, floor=0.15, belt=0.76, roof=1.34, nose=0.50, tail=0.68, cabin0=0.34, cabin1=0.72, roof_hw=0.66),
        "hatchback": dict(L=4.25, W=1.78, H=1.46, floor=0.15, belt=0.78, roof=1.44, nose=0.44, tail=0.92, cabin0=0.28, cabin1=0.86, roof_hw=0.64),
        "pickup": dict(L=5.25, W=1.92, H=1.78, floor=0.18, belt=0.92, roof=1.74, nose=0.52, tail=0.78, cabin0=0.26, cabin1=0.52, roof_hw=0.70),
        "suv": dict(L=4.85, W=1.90, H=1.70, floor=0.20, belt=0.95, roof=1.68, nose=0.50, tail=0.88, cabin0=0.26, cabin1=0.84, roof_hw=0.72),
        "supercar": dict(L=4.55, W=1.96, H=1.16, floor=0.12, belt=0.64, roof=1.14, nose=0.36, tail=0.52, cabin0=0.34, cabin1=0.68, roof_hw=0.58),
        "van_bus": dict(L=5.40, W=2.00, H=2.15, floor=0.22, belt=1.15, roof=2.12, nose=0.78, tail=1.10, cabin0=0.10, cabin1=0.94, roof_hw=0.88),
        "offroad": dict(L=4.70, W=1.88, H=1.82, floor=0.28, belt=1.00, roof=1.78, nose=0.55, tail=0.90, cabin0=0.28, cabin1=0.82, roof_hw=0.70),
    }[kind]
    L = specs["L"]
    hw = specs["W"] * 0.5
    yf, yr = -L * 0.5, L * 0.5
    keys = []
    stations = [0.0, 0.05, 0.12, 0.22, specs["cabin0"], 0.46, specs["cabin1"], 0.82, 0.92, 1.0]
    for t in stations:
        y = lerp(yf, yr, t)
        nose = specs["nose"]
        if t < 0.14:
            roof = lerp(nose, specs["belt"] + 0.08, t / 0.14)
            belt = lerp(nose * 0.72, specs["belt"], t / 0.14)
            width = hw * lerp(0.70 if kind != "van_bus" else 0.82, 0.98, t / 0.14)
            roof_hw = width * (0.62 if kind == "van_bus" else 0.55)
        elif t < specs["cabin0"]:
            roof = lerp(specs["belt"] + 0.08, specs["roof"] - 0.04, (t - 0.14) / max(0.05, specs["cabin0"] - 0.14))
            belt = specs["belt"]
            width = hw
            roof_hw = specs["roof_hw"] * 0.85
        elif t <= specs["cabin1"]:
            roof = specs["roof"]
            belt = specs["belt"]
            width = hw * 0.98
            roof_hw = specs["roof_hw"]
        elif kind == "pickup" and t > 0.56:
            roof = specs["belt"] + 0.10
            belt = specs["belt"]
            width = hw * 0.96
            roof_hw = hw * 0.90
        elif t < 0.92:
            roof = lerp(specs["roof"], specs["tail"], (t - specs["cabin1"]) / max(0.05, 0.92 - specs["cabin1"]))
            belt = specs["belt"] * 0.96
            width = hw * 0.97
            roof_hw = specs["roof_hw"] * 0.9
        else:
            roof = specs["tail"]
            belt = specs["belt"] * 0.85
            width = hw * lerp(0.96, 0.78, (t - 0.92) / 0.08)
            roof_hw = width * 0.6
        keys.append(dict(y=y, hw=width, floor=specs["floor"], belt=belt, roof=roof, roof_hw=roof_hw))
    wheelbase = L * (0.62 if kind != "van_bus" else 0.58)
    radius = 0.38 if kind in ("suv", "pickup", "van_bus", "offroad") else 0.33
    return keys, [-wheelbase * 0.5, wheelbase * 0.5], radius, specs


def build_body(kind):
    keys, wheels, radius, specs = body_keys(kind)
    obj, samples = loft_body("body_" + kind, keys)
    finish_body(obj, samples, wheels, radius)
    if kind == "pickup":
        carve_pickup_bed(obj, specs)
        bed = rounded_box("bed", (specs["W"] * 0.74, specs["L"] * 0.34, 0.035), (0, specs["L"] * 0.24, specs["belt"] - 0.10), "DarkTrim", 0.008, 1)
        gate = rounded_box("tailgate", (specs["W"] * 0.80, 0.045, 0.30), (0, specs["L"] * 0.47, specs["belt"] + 0.08), "BodyPaint", 0.012, 1)
        select_only([obj, bed, gate])
        obj = join_selected("body_" + kind)
        shade_smooth(obj)
    if kind == "van_bus":
        # Panoramic windshield lip and rounded nose cap.
        visor = rounded_box("visor", (specs["W"] * 0.78, 0.08, 0.06), (0, -specs["L"] * 0.46, specs["belt"] + 0.18), "DarkTrim", 0.01, 1)
        select_only([obj, visor])
        obj = join_selected("body_" + kind)
        shade_smooth(obj)
    return [obj]


def curved_lens(name, radius, loc, mat, squash=(1.0, 0.35, 1.0)):
    lens = uv_sphere(name, radius, loc, mat, 22, 12)
    lens.scale = squash
    apply_scale(lens)
    shade_smooth(lens)
    return lens


def lamp_can(name, radius, depth, loc, housing, lens, led, facing=-1):
    cup = cylinder(name + "_cup", radius, depth, loc, housing, rot=(math.radians(90), 0, 0), verts=28)
    bowl = cone(name + "_bowl", radius * 0.82, radius * 0.28, depth * 0.7, (loc[0], loc[1] + facing * depth * 0.05, loc[2]), "Chrome", rot=(math.radians(90) * facing, 0, 0), verts=24)
    glass = curved_lens(name + "_lens", radius * 0.86, (loc[0], loc[1] + facing * depth * 0.48, loc[2]), lens, (1.0, 0.28, 1.0))
    ring = torus(name + "_drl", radius * 0.72, radius * 0.06, (loc[0], loc[1] + facing * depth * 0.42, loc[2]), led, rot=(math.radians(90), 0, 0), major_seg=28, minor_seg=8)
    return [cup, bowl, glass, ring]


def sculpted_housing(name, w, h, d, loc, mat):
    body = rounded_box(name, (w, d, h), loc, mat, min(w, h, d) * 0.22, 1)
    return body


def build_headlight(kind):
    if kind == "modern_angular_led":
        housing = sculpted_housing(kind + "h", 0.36, 0.13, 0.16, (0, 0, 0), "DarkTrim")
        housing.rotation_euler[2] = math.radians(-8)
        apply_scale(housing)
        lens = sculpted_housing(kind + "l", 0.30, 0.09, 0.04, (0.01, -0.08, 0.0), "ClearLens")
        led = torus(kind + "e", 0.11, 0.008, (0.0, -0.10, 0.02), "LedWhite", rot=(math.radians(90), 0, 0), major_seg=24, minor_seg=8)
        led.scale = (1.35, 1.0, 0.45)
        apply_scale(led)
        bowl = cone(kind + "b", 0.07, 0.02, 0.08, (-0.06, -0.02, 0), "Chrome", rot=(math.radians(90), 0, 0))
        select_only([housing, lens, led, bowl])
        return [join_selected(kind)]
    if kind == "classic_dual_round":
        objs = []
        for x in (-0.085, 0.085):
            objs.extend(lamp_can(kind + str(x), 0.072, 0.11, (x, 0, 0), "DarkTrim", "ClearLens", "LedWhite", -1))
        select_only(objs)
        return [join_selected(kind)]
    if kind == "aggressive_slit_led":
        housing = sculpted_housing(kind + "h", 0.42, 0.055, 0.12, (0, 0, 0), "DarkTrim")
        lens = sculpted_housing(kind + "l", 0.38, 0.032, 0.03, (0, -0.06, 0), "ClearLens")
        led = cylinder(kind + "e", 0.008, 0.34, (0, -0.075, 0), "LedWhite", rot=(0, math.radians(90), 0), verts=16)
        select_only([housing, lens, led])
        return [join_selected(kind)]
    if kind == "rally_quad_pod":
        objs = []
        for x in (-0.135, -0.045, 0.045, 0.135):
            objs.extend(lamp_can(kind + str(x), 0.038, 0.08, (x, 0, 0), "DarkTrim", "ClearLens", "LedWhite", -1))
        bar = cylinder(kind + "bar", 0.012, 0.34, (0, 0.03, -0.04), "Chrome", rot=(0, math.radians(90), 0), verts=12)
        objs.append(bar)
        select_only(objs)
        return [join_selected(kind)]
    if kind == "popup_wedge":
        housing = sculpted_housing(kind + "h", 0.34, 0.055, 0.20, (0, 0.02, 0), "BodyPaint")
        housing.rotation_euler[0] = math.radians(12)
        apply_scale(housing)
        lens = sculpted_housing(kind + "l", 0.28, 0.035, 0.05, (0, -0.09, 0.012), "ClearLens")
        led = cylinder(kind + "e", 0.007, 0.22, (0, -0.11, 0.012), "LedWhite", rot=(0, math.radians(90), 0), verts=14)
        select_only([housing, lens, led])
        return [join_selected(kind)]
    objs = []
    for x in (-0.095, 0.095):
        objs.extend(lamp_can(kind + str(x), 0.078, 0.09, (x, 0, 0), "Chrome", "ClearLens", "LedWhite", -1))
    select_only(objs)
    return [join_selected(kind)]


def build_taillight(kind):
    if kind == "full_width_led":
        housing = sculpted_housing(kind + "h", 0.78, 0.07, 0.08, (0, 0, 0), "DarkTrim")
        lens = sculpted_housing(kind + "l", 0.72, 0.045, 0.025, (0, 0.04, 0), "TintLens")
        led = cylinder(kind + "e", 0.008, 0.66, (0, 0.055, 0), "LedRed", rot=(0, math.radians(90), 0), verts=16)
        select_only([housing, lens, led])
        return [join_selected(kind)]
    if kind == "twin_round_jdm":
        objs = []
        for x in (-0.075, 0.075):
            objs.extend(lamp_can(kind + str(x), 0.058, 0.07, (x, 0, 0), "DarkTrim", "TintLens", "LedRed", 1))
        select_only(objs)
        return [join_selected(kind)]
    if kind == "muscle_tri_bar":
        housing = sculpted_housing(kind + "h", 0.30, 0.15, 0.07, (0, 0, 0), "DarkTrim")
        objs = [housing]
        for z in (-0.042, 0.0, 0.042):
            objs.append(cylinder(kind + str(z), 0.012, 0.22, (0, 0.04, z), "LedRed", rot=(0, math.radians(90), 0), verts=14))
        select_only(objs)
        return [join_selected(kind)]
    if kind == "modern_c_led":
        housing = sculpted_housing(kind + "h", 0.24, 0.17, 0.07, (0, 0, 0), "DarkTrim")
        c1 = cylinder(kind + "c1", 0.01, 0.16, (0.01, 0.04, 0.055), "LedRed", rot=(0, math.radians(90), 0), verts=12)
        c2 = cylinder(kind + "c2", 0.01, 0.11, (0.085, 0.04, 0.0), "LedRed", rot=(math.radians(90), 0, 0), verts=12)
        c3 = cylinder(kind + "c3", 0.01, 0.16, (0.01, 0.04, -0.055), "LedRed", rot=(0, math.radians(90), 0), verts=12)
        lens = sculpted_housing(kind + "l", 0.20, 0.13, 0.02, (0, 0.035, 0), "TintLens")
        select_only([housing, lens, c1, c2, c3])
        return [join_selected(kind)]
    housing = sculpted_housing(kind + "h", 0.11, 0.30, 0.07, (0, 0, 0), "DarkTrim")
    lens = sculpted_housing(kind + "l", 0.08, 0.26, 0.02, (0, 0.035, 0), "TintLens")
    led = cylinder(kind + "e", 0.01, 0.20, (0, 0.048, 0), "LedRed", rot=(math.radians(90), 0, 0), verts=12)
    select_only([housing, lens, led])
    return [join_selected(kind)]


def hex_cell(name, loc, mat):
    return cylinder(name, 0.016, 0.028, loc, mat, rot=(math.radians(90), 0, 0), verts=6)


def build_grille(kind):
    frame = sculpted_housing(kind + "f", 0.66, 0.24, 0.06, (0, 0, 0), "DarkTrim")
    bits = [frame]
    if kind == "sport_honeycomb":
        for i in range(8):
            for j in range(4):
                x = -0.26 + i * 0.074 + (0.037 if j % 2 else 0)
                z = -0.075 + j * 0.05
                if abs(x) < 0.28:
                    bits.append(hex_cell(f"{kind}{i}{j}", (x, -0.02, z), "Chrome"))
    elif kind == "vertical_slats":
        for i in range(11):
            slat = cylinder(f"{kind}{i}", 0.008, 0.17, (-0.26 + i * 0.052, -0.02, 0), "Chrome", rot=(math.radians(90), 0, 0), verts=12)
            bits.append(slat)
    elif kind == "horizontal_chrome":
        for i in range(5):
            bits.append(cylinder(f"{kind}{i}", 0.01, 0.54, (0, -0.02, -0.08 + i * 0.04), "Chrome", rot=(0, math.radians(90), 0), verts=14))
    elif kind == "open_intercooler":
        core = sculpted_housing(kind + "core", 0.48, 0.15, 0.04, (0, 0.0, 0), "DarkTrim")
        bits.append(core)
        for i in range(9):
            bits.append(cylinder(f"{kind}{i}", 0.004, 0.44, (0, -0.025, -0.06 + i * 0.015), "Alloy", rot=(0, math.radians(90), 0), verts=8))
    else:
        oval = torus(kind + "oval", 0.13, 0.018, (0, -0.015, 0), "Chrome", rot=(math.radians(90), 0, 0), major_seg=32, minor_seg=10)
        oval.scale = (1.55, 1.0, 0.72)
        apply_scale(oval)
        mesh = cylinder(kind + "mesh", 0.11, 0.02, (0, -0.01, 0), "DarkTrim", rot=(math.radians(90), 0, 0), verts=24)
        mesh.scale = (1.5, 1.0, 0.68)
        apply_scale(mesh)
        bits.extend([oval, mesh])
    select_only(bits)
    return [join_selected(kind)]


def build_mirror(kind):
    if kind == "aero_sport":
        stalk = cylinder(kind + "s", 0.016, 0.10, (0.05, 0.0, 0.0), "DarkTrim", rot=(0, math.radians(90), 0), verts=14)
        head = uv_sphere(kind + "h", 0.07, (0.13, -0.01, 0.01), "BodyPaint", 20, 12)
        head.scale = (1.15, 0.72, 0.62)
        apply_scale(head)
        glass = curved_lens(kind + "g", 0.048, (0.13, -0.05, 0.01), "Chrome", (1.15, 0.18, 0.72))
        select_only([stalk, head, glass])
        return [join_selected(kind)]
    if kind == "classic_round":
        stalk = cylinder(kind + "s", 0.012, 0.11, (0.055, 0, 0), "Chrome", rot=(0, math.radians(90), 0), verts=14)
        head = uv_sphere(kind + "h", 0.058, (0.13, 0, 0), "Chrome", 20, 12)
        glass = curved_lens(kind + "g", 0.044, (0.13, -0.042, 0), "ClearLens", (1.0, 0.16, 1.0))
        select_only([stalk, head, glass])
        return [join_selected(kind)]
    stalk = cylinder(kind + "s", 0.018, 0.16, (0.08, 0.0, 0.0), "DarkTrim", rot=(0, math.radians(70), 0), verts=14)
    head = rounded_box(kind + "h", (0.09, 0.16, 0.18), (0.16, 0.0, 0.0), "DarkTrim", 0.02, 1)
    glass = sculpted_housing(kind + "g", 0.07, 0.14, 0.012, (0.16, -0.08, 0), "Chrome")
    select_only([stalk, head, glass])
    return [join_selected(kind)]


def airfoil_wing(name, span, chord, thick, loc, mat, pitch=-8):
    bm = bmesh.new()
    stations = 10
    profile = 14
    grid = []
    for s in range(stations):
        x = lerp(-span * 0.5, span * 0.5, s / (stations - 1))
        taper = 1.0 - 0.12 * abs(s / (stations - 1) * 2 - 1)
        row = []
        for i in range(profile):
            t = i / profile
            ang = t * math.tau
            y = math.cos(ang) * chord * 0.5 * taper
            z = math.sin(ang) * thick * 0.5 * taper
            # camber
            z += 0.012 * math.sin(t * math.pi)
            row.append(bm.verts.new((x, y, z)))
        grid.append(row)
    for s in range(stations - 1):
        for i in range(profile):
            i2 = (i + 1) % profile
            bm.faces.new((grid[s][i], grid[s][i2], grid[s + 1][i2], grid[s + 1][i]))
    bm.faces.new(list(reversed(grid[0])))
    bm.faces.new(grid[-1])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    obj = new_mesh_object(name, bm, [mat])
    obj.location = loc
    obj.rotation_euler[0] = math.radians(pitch)
    apply_scale(obj)
    shade_smooth(obj)
    return obj


def build_spoiler(kind):
    if kind == "gt_high_wing":
        wing = airfoil_wing(kind + "w", 1.38, 0.30, 0.045, (0, 0, 0.24), "Carbon", -9)
        left = rounded_box(kind + "el", (0.018, 0.32, 0.18), (-0.70, 0, 0.24), "Carbon", 0.008, 1)
        right = rounded_box(kind + "er", (0.018, 0.32, 0.18), (0.70, 0, 0.24), "Carbon", 0.008, 1)
        ul = cylinder(kind + "ul", 0.014, 0.22, (-0.28, 0.06, 0.11), "DarkTrim", rot=(math.radians(18), 0, 0), verts=12)
        ur = cylinder(kind + "ur", 0.014, 0.22, (0.28, 0.06, 0.11), "DarkTrim", rot=(math.radians(18), 0, 0), verts=12)
        select_only([wing, left, right, ul, ur])
        return [join_selected(kind)]
    if kind == "ducktail":
        lip = airfoil_wing(kind, 1.12, 0.18, 0.03, (0, 0, 0.04), "BodyPaint", -20)
        return [lip]
    if kind == "street_low":
        wing = airfoil_wing(kind + "w", 1.18, 0.22, 0.032, (0, 0, 0.09), "BodyPaint", -6)
        l = cylinder(kind + "l", 0.012, 0.08, (-0.40, 0.02, 0.04), "DarkTrim", verts=12)
        r = cylinder(kind + "r", 0.012, 0.08, (0.40, 0.02, 0.04), "DarkTrim", verts=12)
        select_only([wing, l, r])
        return [join_selected(kind)]
    lip = airfoil_wing(kind, 1.08, 0.14, 0.028, (0, 0, 0.03), "BodyPaint", -14)
    return [lip]


def knobby_tire(name, radius, width):
    tire = torus(name, radius - 0.075, 0.078, (0, 0, radius), "Rubber", rot=(0, math.radians(90), 0), major_seg=40, minor_seg=16)
    tire.scale = (1.0, width / 0.18, 1.0)
    apply_scale(tire)
    knobs = [tire]
    for i in range(18):
        ang = i * math.tau / 18
        knob = rounded_box(
            f"{name}k{i}",
            (width * 0.55, 0.035, 0.028),
            (0, math.sin(ang) * (radius - 0.01), radius + math.cos(ang) * (radius - 0.01)),
            "Rubber",
            0.006,
            0,
        )
        knob.rotation_euler[0] = ang
        apply_scale(knob)
        knobs.append(knob)
    return knobs


def build_wheel(kind):
    radius = 0.34 if kind != "offroad_beadlock" else 0.40
    width = 0.24 if kind != "offroad_beadlock" else 0.30
    objs = []
    if kind == "offroad_beadlock":
        objs.extend(knobby_tire(kind + "_tire", radius, width))
    else:
        tire = torus(kind + "_tire", radius - 0.07, 0.072, (0, 0, radius), "Rubber", rot=(0, math.radians(90), 0), major_seg=40, minor_seg=16)
        tire.scale = (1.0, width / 0.17, 1.0)
        apply_scale(tire)
        objs.append(tire)
    barrel = cylinder(kind + "_barrel", radius - 0.095, width * 0.70, (0, 0, radius), "Alloy", rot=(0, math.radians(90), 0), verts=36)
    lip = torus(kind + "_lip", radius - 0.09, 0.012, (width * 0.32, 0, radius), "Chrome", rot=(0, math.radians(90), 0), major_seg=36, minor_seg=10)
    hub = cylinder(kind + "_hub", 0.055, width * 0.55, (width * 0.08, 0, radius), "Chrome", rot=(0, math.radians(90), 0), verts=20)
    disc = cylinder(kind + "_disc", radius * 0.40, 0.018, (width * 0.16, 0, radius), "BrakeDisc", rot=(0, math.radians(90), 0), verts=32)
    cal = rounded_box(kind + "_cal", (0.045, 0.07, 0.13), (width * 0.20, 0.0, radius + radius * 0.30), "Caliper", 0.008, 1)
    objs.extend([barrel, lip, hub, disc, cal])
    count = {"sport_5spoke": 5, "multi_mesh": 12, "deep_dish_star": 5, "offroad_beadlock": 6, "classic_steelie": 8}[kind]
    spoke_mat = "Chrome" if kind == "classic_steelie" else "Alloy"
    dish = 0.55 if kind == "deep_dish_star" else 0.28
    for i in range(count):
        ang = i * math.tau / count
        length = radius * (0.50 if kind != "multi_mesh" else 0.46)
        thick = 0.028 if kind != "multi_mesh" else 0.016
        spoke = rounded_box(
            f"{kind}_sp{i}",
            (0.028, thick, length),
            (width * dish * 0.15, math.sin(ang) * radius * 0.22, radius + math.cos(ang) * radius * 0.22),
            spoke_mat,
            0.006,
            1,
        )
        spoke.rotation_euler[0] = ang
        apply_scale(spoke)
        objs.append(spoke)
    for i in range(5):
        ang = i * math.tau / 5
        lug = cylinder(
            f"{kind}_lug{i}",
            0.008,
            0.016,
            (width * 0.22, math.sin(ang) * 0.028, radius + math.cos(ang) * 0.028),
            "Chrome",
            rot=(0, math.radians(90), 0),
            verts=8,
        )
        objs.append(lug)
    if kind == "offroad_beadlock":
        ring = torus(kind + "_lock", radius - 0.085, 0.014, (width * 0.30, 0, radius), "Chrome", rot=(0, math.radians(90), 0), major_seg=28, minor_seg=8)
        objs.append(ring)
        for i in range(12):
            ang = i * math.tau / 12
            bolt = cylinder(
                f"{kind}_bb{i}",
                0.006,
                0.012,
                (width * 0.32, math.sin(ang) * (radius - 0.085), radius + math.cos(ang) * (radius - 0.085)),
                "Chrome",
                rot=(0, math.radians(90), 0),
                verts=8,
            )
            objs.append(bolt)
    if kind == "classic_steelie":
        cap = uv_sphere(kind + "_cap", 0.07, (width * 0.28, 0, radius), "Chrome", 16, 10)
        cap.scale = (0.35, 1.0, 1.0)
        apply_scale(cap)
        objs.append(cap)
    select_only(objs)
    obj = join_selected(kind)
    obj.location.z -= radius
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.transform_apply(location=True)
    return [obj]


def exhaust_tip(name, radius, loc, oval=False):
    tip = cylinder(name, radius, 0.13, loc, "Chrome", rot=(math.radians(90), 0, 0), verts=24)
    if oval:
        tip.scale = (1.4, 1.0, 0.72)
        apply_scale(tip)
    inner = cylinder(name + "i", radius * 0.70, 0.05, (loc[0], loc[1] + 0.05, loc[2]), "DarkTrim", rot=(math.radians(90), 0, 0), verts=18)
    lip = torus(name + "r", radius * (1.35 if oval else 1.0), 0.006, (loc[0], loc[1] - 0.06, loc[2]), "Chrome", rot=(math.radians(90), 0, 0), major_seg=24, minor_seg=8)
    if oval:
        lip.scale = (1.4, 1.0, 0.72)
        apply_scale(lip)
    return [tip, inner, lip]


def build_exhaust(kind):
    objs = []
    if kind == "twin_round":
        positions = [(-0.08, 0), (0.08, 0)]
        radius = 0.036
        oval = False
    elif kind == "quad_performance":
        positions = [(-0.12, 0.03), (-0.04, 0.03), (0.04, 0.03), (0.12, 0.03)]
        radius = 0.028
        oval = False
    elif kind == "center_dual_oval":
        positions = [(-0.07, 0), (0.07, 0)]
        radius = 0.038
        oval = True
    else:
        positions = [(0.18, 0)]
        radius = 0.04
        oval = False
    for i, (x, z) in enumerate(positions):
        objs.extend(exhaust_tip(f"{kind}{i}", radius, (x, 0, z), oval))
        pipe = cylinder(f"{kind}p{i}", radius * 0.85, 0.16, (x, 0.12, z), "Alloy", rot=(math.radians(90), 0, 0), verts=16)
        objs.append(pipe)
    if kind == "side_exit":
        objs.append(cylinder(kind + "run", 0.03, 0.42, (0.0, 0.18, 0), "Alloy", rot=(0, math.radians(90), 0), verts=16))
    select_only(objs)
    return [join_selected(kind)]


def build_scoop(kind):
    if kind == "wrx_turbo":
        base = rounded_box(kind + "b", (0.30, 0.36, 0.055), (0, 0.02, 0.025), "BodyPaint", 0.016, 1)
        mouth = rounded_box(kind + "m", (0.22, 0.07, 0.055), (0, -0.17, 0.04), "DarkTrim", 0.012, 1)
        lip = torus(kind + "l", 0.08, 0.01, (0, -0.20, 0.04), "DarkTrim", rot=(math.radians(90), 0, 0), major_seg=20, minor_seg=8)
        lip.scale = (1.4, 1.0, 0.45)
        apply_scale(lip)
        select_only([base, mouth, lip])
        return [join_selected(kind)]
    if kind == "dual_extractors":
        objs = []
        for x in (-0.12, 0.12):
            objs.append(rounded_box(kind + str(x), (0.11, 0.24, 0.035), (x, 0, 0.02), "DarkTrim", 0.01, 1))
            objs.append(rounded_box(kind + "m" + str(x), (0.08, 0.04, 0.02), (x, -0.11, 0.03), "Chrome", 0.006, 1))
        select_only(objs)
        return [join_selected(kind)]
    if kind == "muscle_shaker":
        base = rounded_box(kind + "b", (0.34, 0.30, 0.11), (0, 0, 0.055), "BodyPaint", 0.02, 1)
        mouth = rounded_box(kind + "m", (0.26, 0.06, 0.07), (0, -0.15, 0.06), "DarkTrim", 0.012, 1)
        select_only([base, mouth])
        return [join_selected(kind)]
    vent = rounded_box(kind, (0.045, 0.24, 0.11), (0, 0, 0), "DarkTrim", 0.012, 1)
    slats = [vent]
    for i in range(4):
        slats.append(cylinder(f"{kind}{i}", 0.006, 0.18, (0.018, 0, -0.035 + i * 0.024), "Chrome", rot=(0, math.radians(90), 0), verts=10))
    select_only(slats)
    return [join_selected(kind)]


def build_handle(kind):
    if kind == "flush_modern":
        handle = rounded_box(kind, (0.028, 0.15, 0.022), (0, 0, 0), "BodyPaint", 0.008, 1)
        return [handle]
    if kind == "pull_grip":
        bar = cylinder(kind + "b", 0.012, 0.16, (0.022, 0, 0), "DarkTrim", rot=(math.radians(90), 0, 0), verts=14)
        a = uv_sphere(kind + "a", 0.016, (0.0, -0.07, 0), "DarkTrim", 12, 8)
        c = uv_sphere(kind + "c", 0.016, (0.0, 0.07, 0), "DarkTrim", 12, 8)
        select_only([bar, a, c])
        return [join_selected(kind)]
    bar = cylinder(kind, 0.011, 0.13, (0.012, 0, 0), "Chrome", rot=(math.radians(90), 0, 0), verts=14)
    a = uv_sphere(kind + "a", 0.014, (0.0, -0.055, 0), "Chrome", 12, 8)
    c = uv_sphere(kind + "c", 0.014, (0.0, 0.055, 0), "Chrome", 12, 8)
    select_only([bar, a, c])
    return [join_selected(kind)]


def build_aero(kind):
    if kind == "carbon_splitter":
        plate = airfoil_wing(kind, 1.58, 0.30, 0.028, (0, 0, 0), "Carbon", 2)
        return [plate]
    if kind == "rear_diffuser":
        base = rounded_box(kind + "b", (1.22, 0.30, 0.035), (0, 0, 0.03), "DarkTrim", 0.01, 1)
        fins = [base]
        for i in range(6):
            fin = rounded_box(f"{kind}{i}", (0.016, 0.26, 0.11), (-0.45 + i * 0.18, 0, 0.08), "Carbon", 0.005, 1)
            fin.rotation_euler[0] = math.radians(-12)
            apply_scale(fin)
            fins.append(fin)
        select_only(fins)
        return [join_selected(kind)]
    if kind == "bull_bar":
        hoop = torus(kind + "h", 0.30, 0.022, (0, -0.02, 0.20), "Chrome", rot=(math.radians(90), 0, 0), major_seg=28, minor_seg=10)
        hoop.scale = (1.7, 1.0, 0.78)
        apply_scale(hoop)
        bar = cylinder(kind + "b", 0.022, 0.95, (0, -0.04, 0.04), "Chrome", rot=(0, math.radians(90), 0), verts=16)
        l = cylinder(kind + "l", 0.018, 0.22, (-0.42, 0.04, 0.12), "Chrome", rot=(math.radians(70), 0, 0), verts=12)
        r = cylinder(kind + "r", 0.018, 0.22, (0.42, 0.04, 0.12), "Chrome", rot=(math.radians(70), 0, 0), verts=12)
        select_only([hoop, bar, l, r])
        return [join_selected(kind)]
    plate = rounded_box(kind + "p", (0.32, 0.012, 0.12), (0, 0, 0), "Plate", 0.006, 1)
    frame = rounded_box(kind + "f", (0.36, 0.016, 0.15), (0, 0.01, 0), "DarkTrim", 0.006, 1)
    select_only([plate, frame])
    return [join_selected(kind)]


ASSETS = []


def add_asset(filename, builder):
    ASSETS.append((filename, builder))


def register_assets():
    for kind in ("sports_coupe", "sedan", "muscle", "hatchback", "pickup", "suv", "supercar", "van_bus", "offroad"):
        add_asset(f"body_{kind}.glb", lambda k=kind: build_body(k))
    for kind in ("modern_angular_led", "classic_dual_round", "aggressive_slit_led", "rally_quad_pod", "popup_wedge", "truck_chrome_dual"):
        add_asset(f"headlight_{kind}.glb", lambda k=kind: build_headlight(k))
    for kind in ("full_width_led", "twin_round_jdm", "muscle_tri_bar", "modern_c_led", "vertical_truck"):
        add_asset(f"taillight_{kind}.glb", lambda k=kind: build_taillight(k))
    for kind in ("sport_honeycomb", "vertical_slats", "horizontal_chrome", "open_intercooler", "classic_oval"):
        add_asset(f"grille_{kind}.glb", lambda k=kind: build_grille(k))
    for kind in ("aero_sport", "classic_round", "truck_tow"):
        add_asset(f"mirror_{kind}.glb", lambda k=kind: build_mirror(k))
    for kind in ("gt_high_wing", "ducktail", "street_low", "roof_spoiler"):
        add_asset(f"spoiler_{kind}.glb", lambda k=kind: build_spoiler(k))
    for kind in ("sport_5spoke", "multi_mesh", "deep_dish_star", "offroad_beadlock", "classic_steelie"):
        add_asset(f"wheel_{kind}.glb", lambda k=kind: build_wheel(k))
    for kind in ("twin_round", "quad_performance", "center_dual_oval", "side_exit"):
        add_asset(f"exhaust_{kind}.glb", lambda k=kind: build_exhaust(k))
    for kind in ("wrx_turbo", "dual_extractors", "muscle_shaker", "fender_vents"):
        add_asset(f"scoop_{kind}.glb", lambda k=kind: build_scoop(k))
    for kind in ("flush_modern", "pull_grip", "classic_chrome"):
        add_asset(f"handle_{kind}.glb", lambda k=kind: build_handle(k))
    for kind in ("carbon_splitter", "rear_diffuser", "bull_bar", "license_plate"):
        add_asset(f"aero_{kind}.glb", lambda k=kind: build_aero(k))


def main():
    os.makedirs(OUT, exist_ok=True)
    register_assets()
    written = []
    for filename, builder in ASSETS:
        reset_scene()
        ensure_materials()
        objs = builder()
        path = os.path.join(OUT, filename)
        export_glb(path, objs)
        size = os.path.getsize(path)
        written.append((filename, size))
        print(f"WROTE {filename} {size}")
    print(f"DONE {len(written)} assets")
    if len(written) < 50:
        raise SystemExit("Expected at least 50 GLB assets")


if __name__ == "__main__":
    main()
