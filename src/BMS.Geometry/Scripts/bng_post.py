# Copyright (c) 2026 Trey Hartle (NTFZ Games). All Rights Reserved.

# Headless Blender 4.5 post: turn the Hunyuan mesh into a BeamNG-ready showroom car.
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector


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


def bake_world(obj):
    mesh = obj.data
    mesh.transform(obj.matrix_world)
    obj.matrix_world = Matrix.Identity(4)
    mesh.update()


def ensure_material(name, color, metallic, roughness, alpha, coat=0.0, coat_rough=0.04):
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
            bsdf.inputs["Coat Weight"].default_value = coat
        if "Coat Roughness" in bsdf.inputs:
            bsdf.inputs["Coat Roughness"].default_value = coat_rough
    if alpha < 0.99:
        mat.blend_method = "BLEND"
        if hasattr(mat, "shadow_method"):
            mat.shadow_method = "HASHED"
    else:
        mat.blend_method = "OPAQUE"
        if "Alpha" in (bsdf.inputs if bsdf else {}):
            bsdf.inputs["Alpha"].default_value = 1.0
    return mat


def assign(obj, mat):
    obj.data.materials.clear()
    obj.data.materials.append(mat)


def place_flush_lamp(body, name, x, z, size, mat, front):
    mins, maxs = world_bounds([body])
    start_y = (mins.y - 0.35) if front else (maxs.y + 0.35)
    direction = Vector((0.0, 1.0, 0.0)) if front else Vector((0.0, -1.0, 0.0))
    depsgraph = bpy.context.evaluated_depsgraph_get()
    hit, loc, normal, _index, obj, _matrix = bpy.context.scene.ray_cast(
        depsgraph, Vector((x, start_y, z)), direction
    )
    if not hit or obj != body:
        print("BMS_LAMP_SKIP " + name)
        return None
    # Outer face sits on the hit point. The housing stays inside the paint with zero gap.
    center = loc - normal.normalized() * (size[1] * 0.5)
    print("BMS_LAMP_FLUSH %s at %.3f %.3f %.3f" % (name, center.x, center.y, center.z))
    return add_cube(name, (center.x, center.y, center.z), size, mat)


def add_cube(name, loc, scale, mat):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(scale=True)
    assign(obj, mat)
    return obj


def add_cylinder(name, loc, radius, depth, mat, rot=(0.0, 0.0, 0.0)):
    bpy.ops.mesh.primitive_cylinder_add(radius=radius, depth=depth, location=loc, rotation=rot, vertices=24)
    obj = bpy.context.active_object
    obj.name = name
    assign(obj, mat)
    return obj


def mesh_object(name, verts, faces, mat):
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    assign(obj, mat)
    return obj


def revolve_profile(name, center, profile, mat, segments=36, close_profile=False):
    """Revolve a (axial, radial) profile around the wheel X axis. Open profiles stay hollow."""
    cx, cy, cz = center
    count = len(profile)
    verts = []
    for i in range(segments):
        angle = i * math.tau / segments
        cyaw, syaw = math.cos(angle), math.sin(angle)
        for axial, radial in profile:
            verts.append((cx + axial, cy + cyaw * radial, cz + syaw * radial))
    faces = []
    ring_count = segments if close_profile else segments
    steps = count if close_profile else count - 1
    for i in range(ring_count):
        i2 = (i + 1) % segments
        for j in range(steps):
            j2 = (j + 1) % count
            a = i * count + j
            b = i2 * count + j
            c = i2 * count + j2
            d = i * count + j2
            faces.append((a, b, c, d))
    return mesh_object(name, verts, faces, mat)


def strip_vertex_colors(obj):
    mesh = obj.data
    colors = getattr(mesh, "color_attributes", None)
    if colors is None:
        return
    while len(colors) > 0:
        colors.remove(colors[0])


def shade_body(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    mesh = obj.data
    for poly in mesh.polygons:
        poly.use_smooth = True
    try:
        bpy.ops.object.shade_smooth()
    except Exception:
        pass
    if hasattr(mesh, "use_auto_smooth"):
        mesh.use_auto_smooth = True
        mesh.auto_smooth_angle = math.radians(60.0)
    try:
        bpy.ops.object.modifier_add(type="WEIGHTED_NORMAL")
        mod = obj.modifiers[-1]
        mod.keep_sharp = False
        mod.weight = 50
        bpy.ops.object.modifier_apply(modifier=mod.name)
    except Exception:
        pass
    obj.select_set(False)


def apply_modifier(obj, modifier):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    try:
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        return True
    except Exception:
        try:
            obj.modifiers.remove(modifier)
        except Exception:
            pass
        return False
    finally:
        obj.select_set(False)


def keep_largest_island(obj):
    """Drop every disconnected island and keep only the largest body shell."""
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    visited = set()
    islands = []
    for face in bm.faces:
        if face.index in visited:
            continue
        stack = [face]
        visited.add(face.index)
        island = []
        while stack:
            current = stack.pop()
            island.append(current)
            for edge in current.edges:
                for linked in edge.link_faces:
                    if linked.index not in visited:
                        visited.add(linked.index)
                        stack.append(linked)
        islands.append(island)
    removed = 0
    if len(islands) > 1:
        islands.sort(key=len, reverse=True)
        drop = [face for island in islands[1:] for face in island]
        removed = len(islands) - 1
        bmesh.ops.delete(bm, geom=drop, context="FACES")
    loose = [vert for vert in bm.verts if not vert.link_faces]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    print(
        "BMS_ISLANDS removed=%d kept_islands=1 verts=%d faces=%d"
        % (removed, len(obj.data.vertices), len(obj.data.polygons))
    )
    return removed


def fair_body(obj):
    """Voxel remesh, Laplacian smooth, then length-weighted corrective smooth."""
    print("BMS_SMOOTH voxel_size=0.014 laplacian_iterations=25 laplacian_factor=0.5 corrective_iterations=10 corrective_factor=0.6")
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    remesh = obj.modifiers.new("ClassARemesh", "REMESH")
    remesh.mode = "VOXEL"
    remesh.voxel_size = 0.014
    if hasattr(remesh, "adaptivity"):
        remesh.adaptivity = 0.0
    apply_modifier(obj, remesh)
    print("BMS_SMOOTH after_remesh verts=%d faces=%d" % (len(obj.data.vertices), len(obj.data.polygons)))

    laplacian = obj.modifiers.new("ClassALaplacian", "LAPLACIANSMOOTH")
    laplacian.iterations = 25
    if hasattr(laplacian, "lambda_factor"):
        laplacian.lambda_factor = 0.5
    if hasattr(laplacian, "use_volume_preserve"):
        laplacian.use_volume_preserve = True
    apply_modifier(obj, laplacian)

    corrective = obj.modifiers.new("ClassACorrective", "CORRECTIVE_SMOOTH")
    corrective.iterations = 10
    corrective.factor = 0.6
    if hasattr(corrective, "smooth_type"):
        corrective.smooth_type = "LENGTH_WEIGHTED"
    apply_modifier(obj, corrective)
    obj.select_set(False)
    fix_outward_normals(obj)
    print("BMS_SMOOTH done verts=%d faces=%d" % (len(obj.data.vertices), len(obj.data.polygons)))


def signed_volume(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    volume = 0.0
    for face in bm.faces:
        verts = [v.co for v in face.verts]
        for i in range(1, len(verts) - 1):
            volume += verts[0].dot(verts[i].cross(verts[i + 1]))
    bm.free()
    return volume / 6.0


def outward_score(obj):
    mins, maxs = world_bounds([obj])
    center = (mins + maxs) * 0.5
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.normal_update()
    total = 0.0
    count = 0
    for face in bm.faces:
        point = obj.matrix_world @ face.calc_center_median()
        normal = (obj.matrix_world.to_3x3() @ face.normal).normalized()
        total += normal.dot(point - center)
        count += 1
    bm.free()
    return total / max(count, 1)


def fix_outward_normals(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    try:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.normals_make_consistent(inside=False)
        bpy.ops.object.mode_set(mode="OBJECT")
    except Exception:
        try:
            bpy.ops.object.mode_set(mode="OBJECT")
        except Exception:
            pass
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    if signed_volume(obj) < 0.0 or outward_score(obj) < 0.0:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.flip_normals()
        bpy.ops.object.mode_set(mode="OBJECT")
    obj.select_set(False)


def symmetrize(obj):
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    try:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.symmetrize(direction="NEGATIVE_X")
        bpy.ops.object.mode_set(mode="OBJECT")
    except Exception:
        try:
            bpy.ops.object.mode_set(mode="OBJECT")
        except Exception:
            pass
    obj.select_set(False)
    fix_outward_normals(obj)


def recenter_body(body):
    mins, maxs = world_bounds([body])
    body.location.x -= (mins.x + maxs.x) * 0.5
    body.location.y -= (mins.y + maxs.y) * 0.5
    body.location.z -= mins.z
    apply_all([body])


def lock_blueprint_proportions(body, meta):
    """Rescale the faired body back to the blueprint length, width, and height."""
    mins, maxs = world_bounds([body])
    size = maxs - mins
    length_m = max(float(meta.get("lengthMm", 4600)) / 1000.0, 2.4)
    width_m = max(float(meta.get("widthMm", 1820)) / 1000.0, 1.4)
    height_m = max(float(meta.get("heightMm", 1460)) / 1000.0, 1.1)
    body.scale = (
        width_m / max(size.x, 0.05),
        length_m / max(size.y, 0.05),
        height_m / max(size.z, 0.05),
    )
    apply_all([body])
    recenter_body(body)


def remove_floor_sheet(body):
    """Drop a Hunyuan ground sheet that sits under the car and reads as a beige slab."""
    mesh = body.data
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    if not bm.verts:
        bm.free()
        return
    zs = [(body.matrix_world @ v.co).z for v in bm.verts]
    min_z = min(zs)
    max_z = max(zs)
    height = max(max_z - min_z, 1e-4)
    mid_z = min_z + height * 0.45
    bottom = []
    mid_x = []
    mid_y = []
    for vert in bm.verts:
        point = body.matrix_world @ vert.co
        if point.z <= min_z + max(0.012, height * 0.02):
            bottom.append(point)
        if abs(point.z - mid_z) < height * 0.08:
            mid_x.append(point.x)
            mid_y.append(point.y)
    if len(bottom) < 8 or len(mid_x) < 8:
        bm.free()
        return
    bottom_span_x = max(p.x for p in bottom) - min(p.x for p in bottom)
    bottom_span_y = max(p.y for p in bottom) - min(p.y for p in bottom)
    mid_span_x = max(mid_x) - min(mid_x)
    mid_span_y = max(mid_y) - min(mid_y)
    if bottom_span_x < mid_span_x * 1.06 and bottom_span_y < mid_span_y * 1.06:
        bm.free()
        return
    kill = []
    for face in bm.faces:
        points = [body.matrix_world @ v.co for v in face.verts]
        if all(p.z <= min_z + max(0.012, height * 0.02) for p in points):
            kill.append(face)
    if kill:
        bmesh.ops.delete(bm, geom=kill, context="FACES")
        bm.to_mesh(mesh)
        mesh.update()
    bm.free()
    fix_outward_normals(body)


def open_wheel_clearance(body, centers, radius, width):
    """Push only the vertices inside each wheel cylinder. The body shell stays closed."""
    mesh = body.data
    limit = radius * 1.04
    for vert in mesh.vertices:
        point = body.matrix_world @ vert.co
        for cx, cy, cz in centers:
            if abs(point.x - cx) > width * 0.72:
                continue
            dy = point.y - cy
            dz = point.z - cz
            dist = math.hypot(dy, dz)
            if 1e-5 < dist < limit:
                scale = limit / dist
                point.y = cy + dy * scale
                point.z = cz + dz * scale
                vert.co = body.matrix_world.inverted() @ point
    mesh.update()
    fix_outward_normals(body)


def solid_paint(rgb, mode="blueprint"):
    showroom = (27 / 255.0, 59 / 255.0, 111 / 255.0)
    if mode == "blueprint":
        return showroom
    r, g, b = [max(0.0, min(1.0, c / 255.0)) for c in rgb]
    mx = max(r, g, b)
    mn = min(r, g, b)
    sat = 0.0 if mx < 1e-6 else (mx - mn) / mx
    lum = 0.2126 * r + 0.7152 * g + 0.0722 * b
    warm = r > b + 0.06 and g > b + 0.03
    # Cream paper, white backdrop, beige line-art fills, and gold paper are not car paint.
    if sat < 0.18 or lum > 0.82 or lum < 0.08 or warm:
        return showroom
    scale = 0.78 / max(lum, 1e-3) if lum > 0.62 else 1.0
    return (min(1.0, r * scale), min(1.0, g * scale), min(1.0, b * scale))


def face_frame(body, face):
    center = body.matrix_world @ face.calc_center_median()
    normal = (body.matrix_world.to_3x3() @ face.normal).normalized()
    return center, normal


def cabin_metrics(body):
    mins, maxs = world_bounds([body])
    return mins, maxs, maxs.y - mins.y, maxs.x - mins.x, maxs.z - mins.z


def is_window_face(body, face, mins, length, width, height):
    center, normal = face_frame(body, face)
    # Hood, roof, and trunk stay body paint. Flat upward panels are never glass.
    if normal.z > 0.80:
        return False
    mid_y = mins.y + length * 0.5
    front_from_center = mid_y - center.y
    rear_from_center = center.y - mid_y
    z_rel = (center.z - mins.z) / max(height, 1e-4)
    inset = width * 0.07
    inside_pillars = abs(center.x) <= width * 0.5 - inset
    windshield = (
        0.05 * length <= front_from_center <= 0.34 * length
        and 0.56 <= z_rel <= 0.94
        and 0.22 <= normal.z <= 0.78
        and normal.y <= -0.25
        and inside_pillars
    )
    rear = (
        0.05 * length <= rear_from_center <= 0.34 * length
        and 0.58 <= z_rel <= 0.94
        and 0.22 <= normal.z <= 0.78
        and normal.y >= 0.25
        and inside_pillars
    )
    # One continuous side strip from the A-pillar to the C-pillar. No mid-window paint break.
    a_pillar = mid_y - 0.05 * length
    c_pillar = mid_y + 0.28 * length
    side = (
        0.58 <= z_rel <= 0.91
        and abs(normal.x) >= 0.55
        and abs(center.x) >= width * 0.28
        and a_pillar <= center.y <= c_pillar
    )
    return windshield or rear or side


def is_grille_face(body, face, mins, length, width, height):
    center, normal = face_frame(body, face)
    y_t = (center.y - mins.y) / max(length, 1e-4)
    return y_t < 0.09 and normal.y < -0.22 and center.z < mins.z + height * 0.44 and abs(center.x) < width * 0.26


def is_intake_face(body, face, mins, length, width, height, side):
    center, normal = face_frame(body, face)
    y_t = (center.y - mins.y) / max(length, 1e-4)
    on_side = center.x > width * 0.20 if side > 0 else center.x < -width * 0.20
    return y_t < 0.12 and on_side and center.z < mins.z + height * 0.34 and normal.y < 0.15


def is_diffuser_face(body, face, mins, length, width, height):
    center, normal = face_frame(body, face)
    y_t = (center.y - mins.y) / max(length, 1e-4)
    return y_t > 0.90 and center.z < mins.z + height * 0.30 and abs(center.x) < width * 0.42 and normal.y > 0.05


def inset_matching_faces(body, predicate, distance):
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bm.faces.ensure_lookup_table()
    bm.normal_update()
    moved = set()
    count = 0
    for face in bm.faces:
        if not predicate(face):
            continue
        count += 1
        normal = face.normal.normalized()
        for vert in face.verts:
            if vert.index in moved:
                continue
            vert.co -= normal * distance
            moved.add(vert.index)
    bm.to_mesh(body.data)
    bm.free()
    body.data.update()
    return count


def separate_matching_faces(body, predicate, name, mat):
    mesh = body.data
    selected = 0
    for poly in mesh.polygons:
        # Predicates expect a bmesh-like face with calc_center_median and normal.
        poly.select = False
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    bm.normal_update()
    chosen = set()
    for face in bm.faces:
        if predicate(face):
            chosen.add(face.index)
    bm.free()
    if not chosen:
        return None
    for poly in mesh.polygons:
        poly.select = poly.index in chosen
        if poly.select:
            selected += 1
    if selected == 0:
        return None
    # Earlier edit ops leave every vertex selected. Entering edit mode and
    # switching to face select would then mark the whole shell, so separate
    # must apply the chosen faces on the edit bmesh after a full deselect.
    for vert in mesh.vertices:
        vert.select = False
    for edge in mesh.edges:
        edge.select = False
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_mode(type="FACE")
    bpy.ops.mesh.select_all(action="DESELECT")
    edit = bmesh.from_edit_mesh(mesh)
    edit.faces.ensure_lookup_table()
    for face in edit.faces:
        face.select_set(face.index in chosen)
    edit.select_flush_mode()
    bmesh.update_edit_mesh(mesh, loop_triangles=False, destructive=False)
    bpy.ops.mesh.separate(type="SELECTED")
    bpy.ops.object.mode_set(mode="OBJECT")
    created = [obj for obj in bpy.context.selected_objects if obj != body and obj.type == "MESH"]
    if not created:
        created = [obj for obj in mesh_objects() if obj != body and obj.name.startswith(body.name + ".")]
    if not created:
        return None
    obj = created[0]
    obj.name = name
    assign(obj, mat)
    for poly in obj.data.polygons:
        poly.use_smooth = True
    return obj


def restore_body_if_glass_ate_shell(body, glass, paint_mat):
    if glass is None:
        return None
    body_faces = len(body.data.polygons)
    glass_faces = len(glass.data.polygons)
    if body_faces >= 32 and glass_faces <= max(24, int((body_faces + glass_faces) * 0.34)):
        return glass
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    glass.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.join()
    body.name = "Body"
    assign(body, paint_mat)
    return None


def split_body_surfaces(body, glass_mat, trim_mat, paint_mat):
    mins, maxs, length, width, height = cabin_metrics(body)
    glass_pred = lambda face: is_window_face(body, face, mins, length, width, height)
    inset_matching_faces(body, glass_pred, 0.010)
    glass = separate_matching_faces(body, glass_pred, "Glass", glass_mat)
    glass = restore_body_if_glass_ate_shell(body, glass, paint_mat)
    glass_faces = 0 if glass is None else len(glass.data.polygons)
    print("BMS_GLASS_FACES %d body_faces=%d" % (glass_faces, len(body.data.polygons)))

    mins, maxs, length, width, height = cabin_metrics(body)
    separate_matching_faces(body, lambda face: is_grille_face(body, face, mins, length, width, height), "Grille", trim_mat)
    mins, maxs, length, width, height = cabin_metrics(body)
    separate_matching_faces(body, lambda face: is_intake_face(body, face, mins, length, width, height, 1), "IntakeL", trim_mat)
    mins, maxs, length, width, height = cabin_metrics(body)
    separate_matching_faces(body, lambda face: is_intake_face(body, face, mins, length, width, height, -1), "IntakeR", trim_mat)
    mins, maxs, length, width, height = cabin_metrics(body)
    separate_matching_faces(body, lambda face: is_diffuser_face(body, face, mins, length, width, height), "Diffuser", trim_mat)
    return glass


def assert_wheel_inside(parts, center, tire_radius, rim_radius):
    limit = tire_radius * 1.1
    hub = Vector(center)
    for obj in parts:
        if obj.name.endswith("_Well"):
            continue
        spoke = "_Spoke" in obj.name
        for vert in obj.data.vertices:
            point = obj.matrix_world @ vert.co
            radial = Vector((0.0, point.y - hub.y, point.z - hub.z)).length
            if (point - hub).length > limit or radial > tire_radius * 1.02:
                raise RuntimeError(
                    obj.name + " has a vertex outside its wheel. Floating spokes are not allowed."
                )
            if spoke and radial > rim_radius:
                raise RuntimeError(
                    obj.name + " has a spoke vertex outside the rim barrel."
                )


def assert_hollow_tire(tire, center, tire_radius, rim_radius):
    hub = Vector(center)
    radials = []
    for vert in tire.data.vertices:
        point = tire.matrix_world @ vert.co
        radials.append(Vector((0.0, point.y - hub.y, point.z - hub.z)).length)
    if not radials:
        raise RuntimeError(tire.name + " has no vertices.")
    if min(radials) > rim_radius * 1.12:
        raise RuntimeError(tire.name + " is a closed disk. The center bore must stay open.")
    if max(radials) < tire_radius * 0.90:
        raise RuntimeError(tire.name + " tread radius is too small.")


def assert_rim_outboard(parts, center):
    outward = 1.0 if center[0] >= 0.0 else -1.0
    for obj in parts:
        if "_Spoke" not in obj.name and not obj.name.endswith("_Rim") and "_Lug" not in obj.name:
            continue
        xs = [(obj.matrix_world @ vert.co).x for vert in obj.data.vertices]
        if not xs:
            continue
        mean_x = sum(xs) / len(xs)
        if outward > 0.0 and mean_x < center[0] - 0.01:
            raise RuntimeError(obj.name + " rim face is not on the outermost visible side.")
        if outward < 0.0 and mean_x > center[0] + 0.01:
            raise RuntimeError(obj.name + " rim face is not on the outermost visible side.")


def add_wheel(corner, center, radius, width, rubber, alloy, rotor, caliper, well):
    rim_radius = min(0.24, max(0.21, radius * 0.68))
    cx, cy, cz = center
    outward = 1.0 if cx >= 0.0 else -1.0
    half = width * 0.5
    parts = []

    def keep(obj):
        bake_world(obj)
        fix_outward_normals(obj)
        parts.append(obj)
        return obj

    # Hollow revolved tire ring. The center bore stays open from the rim bead to the tread.
    tire_profile = [
        (-half * 0.70, rim_radius * 0.98),
        (-half * 0.96, rim_radius * 1.02),
        (-half, radius * 0.90),
        (-half * 0.78, radius),
        (half * 0.78, radius),
        (half, radius * 0.90),
        (half * 0.96, rim_radius * 1.02),
        (half * 0.70, rim_radius * 0.98),
    ]
    tire = keep(revolve_profile("Wheel" + corner + "_Tire", center, tire_profile, rubber, segments=40, close_profile=False))
    assert_hollow_tire(tire, center, radius, rim_radius)

    # Dark inboard well sits behind the rim and does not cap the outer face.
    well_x = cx - outward * width * 0.28
    keep(add_cylinder("Wheel" + corner + "_Well", (well_x, cy, cz), rim_radius * 0.90, width * 0.08, well, rot=(0.0, math.radians(90.0), 0.0)))

    barrel_profile = [
        (-half * 0.42, rim_radius * 0.90),
        (-half * 0.42, rim_radius * 0.98),
        (half * 0.18, rim_radius * 0.98),
        (half * 0.18, rim_radius * 0.90),
    ]
    barrel_center = (cx + outward * width * 0.04, cy, cz)
    keep(revolve_profile("Wheel" + corner + "_RimBarrel", barrel_center, barrel_profile, alloy, segments=32, close_profile=True))

    face_x = cx + outward * width * 0.24
    lip_profile = [
        (-0.012, rim_radius * 0.92),
        (-0.012, rim_radius * 1.01),
        (0.012, rim_radius * 1.01),
        (0.012, rim_radius * 0.92),
    ]
    keep(revolve_profile("Wheel" + corner + "_Rim", (face_x, cy, cz), lip_profile, alloy, segments=36, close_profile=True))
    keep(add_cylinder("Wheel" + corner + "_Hub", (face_x, cy, cz), rim_radius * 0.22, 0.028, alloy, rot=(0.0, math.radians(90.0), 0.0)))

    rotor_x = cx + outward * width * 0.08
    keep(add_cylinder("Wheel" + corner + "_Rotor", (rotor_x, cy, cz), radius * 0.40, width * 0.08, rotor, rot=(0.0, math.radians(90.0), 0.0)))
    drill_mat = ensure_material("bms_drill", (0.04, 0.04, 0.045), 0.2, 0.55, 1.0)
    for hole in range(8):
        hole_angle = hole * math.tau / 8.0
        hy = cy + math.cos(hole_angle) * radius * 0.24
        hz = cz + math.sin(hole_angle) * radius * 0.24
        keep(add_cylinder(
            "Wheel" + corner + "_Drill" + str(hole),
            (rotor_x, hy, hz),
            radius * 0.032,
            width * 0.09,
            drill_mat,
            rot=(0.0, math.radians(90.0), 0.0),
        ))
    keep(add_cube(
        "Wheel" + corner + "_Caliper",
        (rotor_x, cy + radius * 0.18, cz + radius * 0.16),
        (width * 0.14, radius * 0.13, radius * 0.18),
        caliper,
    ))

    spoke_len = rim_radius * 0.62
    spoke_mid = rim_radius * 0.42
    for spoke in range(10):
        angle = spoke * math.tau / 10.0
        blade = add_cube(
            "Wheel" + corner + "_Spoke" + str(spoke),
            (0.0, 0.0, 0.0),
            (0.018, spoke_len, rim_radius * 0.075),
            alloy,
        )
        rot = Matrix.Rotation(angle, 4, "X")
        offset = Vector((face_x, cy + math.cos(angle) * spoke_mid, cz + math.sin(angle) * spoke_mid))
        blade.matrix_world = Matrix.Translation(offset) @ rot
        keep(blade)

    for lug in range(5):
        angle = lug * math.tau / 5.0 + math.radians(18.0)
        lug_y = cy + math.cos(angle) * rim_radius * 0.16
        lug_z = cz + math.sin(angle) * rim_radius * 0.16
        keep(add_cylinder(
            "Wheel" + corner + "_Lug" + str(lug),
            (face_x + outward * 0.012, lug_y, lug_z),
            0.012,
            0.016,
            alloy,
            rot=(0.0, math.radians(90.0), 0.0),
        ))

    assert_wheel_inside(parts, center, radius, rim_radius * 1.02)
    assert_rim_outboard(parts, center)
    return parts


def ground_on_tires(objects):
    tires = [obj for obj in objects if obj.name.endswith("_Tire")]
    source = tires or objects
    min_z = min((obj.matrix_world @ vert.co).z for obj in source for vert in obj.data.vertices)
    if abs(min_z) < 1e-5:
        return 0.0
    for obj in objects:
        obj.location.z -= min_z
    apply_all(objects)
    return min_z


def write_dae(path, objects):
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
        for v in mesh.vertices:
            p = obj.matrix_world @ v.co
            positions.extend((p.x, p.y, p.z))
        indices = []
        for tri in mesh.loop_triangles:
            indices.extend(tri.vertices)
        lines.append(f'    <geometry id="{gid}-mesh" name="{gid}"><mesh>')
        lines.append(f'      <source id="{gid}-pos"><float_array id="{gid}-pos-array" count="{len(positions)}">{" ".join(f"{v:.6f}" for v in positions)}</float_array>')
        lines.append('        <technique_common><accessor source="#' + gid + '-pos-array" count="' + str(len(mesh.vertices)) + '" stride="3"><param name="X" type="float"/><param name="Y" type="float"/><param name="Z" type="float"/></accessor></technique_common></source>')
        lines.append(f'      <vertices id="{gid}-verts"><input semantic="POSITION" source="#{gid}-pos"/></vertices>')
        lines.append(f'      <triangles count="{len(mesh.loop_triangles)}"><input semantic="VERTEX" source="#{gid}-verts" offset="0"/><p>{" ".join(str(i) for i in indices)}</p></triangles>')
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
    meta_path = arg(args, "--meta")
    out = arg(args, "--out")
    if not src or not out:
        raise RuntimeError("bng_post.py needs --input and --out")
    os.makedirs(out, exist_ok=True)
    meta = {
        "paintRgb": [27, 59, 111],
        "mode": "blueprint",
        "lengthMm": 4600,
        "widthMm": 1820,
        "heightMm": 1460,
        "wheelbaseMm": 2700,
        "wheelRadiusMm": 330,
        "wheelWidthMm": 245,
    }
    if meta_path and os.path.isfile(meta_path):
        with open(meta_path, encoding="utf-8") as handle:
            meta.update(json.load(handle))

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=src)
    objects = mesh_objects()
    if not objects:
        raise RuntimeError("Hunyuan3D did not produce a mesh.")
    body = max(objects, key=lambda o: len(o.data.vertices))
    for obj in objects:
        if obj != body:
            bpy.data.objects.remove(obj, do_unlink=True)
    body.name = "Body"
    strip_vertex_colors(body)
    apply_all([body])
    print("BMS_RAW_MESH verts=%d faces=%d" % (len(body.data.vertices), len(body.data.polygons)))

    mins, maxs = world_bounds([body])
    size = maxs - mins
    if size.x > size.y * 1.12:
        body.rotation_euler[2] = math.radians(90.0)
        apply_all([body])
        mins, maxs = world_bounds([body])
        size = maxs - mins

    length_m = max(meta["lengthMm"] / 1000.0, 2.4)
    width_m = max(meta["widthMm"] / 1000.0, 1.4)
    height_m = max(meta["heightMm"] / 1000.0, 1.1)
    sx = width_m / max(size.x, 0.05)
    sy = length_m / max(size.y, 0.05)
    sz = height_m / max(size.z, 0.05)
    body.scale = (sx, sy, sz)
    apply_all([body])

    mins, maxs = world_bounds([body])
    mid_y = (mins.y + maxs.y) * 0.5
    front_w = 0.0
    rear_w = 0.0
    for corner in body.bound_box:
        p = body.matrix_world @ Vector(corner)
        if p.y < mid_y:
            front_w = max(front_w, abs(p.x))
        else:
            rear_w = max(rear_w, abs(p.x))
    if front_w > rear_w * 1.04:
        body.rotation_euler[2] = math.radians(180.0)
        apply_all([body])

    mins, maxs = world_bounds([body])
    body.location.x -= (mins.x + maxs.x) * 0.5
    body.location.z -= mins.z
    apply_all([body])
    remove_floor_sheet(body)
    mins, maxs = world_bounds([body])
    body.location.z -= mins.z
    apply_all([body])
    symmetrize(body)
    keep_largest_island(body)
    fair_body(body)
    keep_largest_island(body)
    lock_blueprint_proportions(body, meta)
    recenter_body(body)
    fix_outward_normals(body)
    shade_body(body)

    paint = solid_paint(meta.get("paintRgb", [27, 59, 111]), meta.get("mode", "blueprint"))
    print("BMS_PAINT_RGB %d %d %d" % tuple(int(round(c * 255.0)) for c in paint))
    paint_mat = ensure_material("bms_body", paint, 0.75, 0.22, 1.0, coat=1.0, coat_rough=0.04)
    glass_mat = ensure_material("bms_glass", (0.03, 0.045, 0.07), 0.08, 0.07, 1.0, coat=1.0, coat_rough=0.04)
    trim_mat = ensure_material("bms_trim", (20 / 255.0, 22 / 255.0, 26 / 255.0), 0.12, 0.42, 1.0)
    rubber = ensure_material("bms_rubber", (0.045, 0.045, 0.048), 0.0, 0.90, 1.0)
    alloy = ensure_material("bms_alloy", (0.62, 0.64, 0.67), 0.90, 0.22, 1.0)
    rotor = ensure_material("bms_rotor", (0.55, 0.56, 0.58), 0.85, 0.32, 1.0)
    caliper = ensure_material("bms_caliper", (200 / 255.0, 29 / 255.0, 37 / 255.0), 0.35, 0.28, 1.0)
    well = ensure_material("bms_well", (0.03, 0.03, 0.032), 0.0, 0.82, 1.0)
    light = ensure_material("bms_light", (0.92, 0.95, 0.98), 0.1, 0.06, 0.55, coat=1.0)
    interior = ensure_material("bms_interior", (0.08, 0.08, 0.09), 0.0, 0.7, 1.0)
    assign(body, paint_mat)

    mins, maxs = world_bounds([body])
    length = maxs.y - mins.y
    width = maxs.x - mins.x
    height = maxs.z - mins.z
    radius = max(meta["wheelRadiusMm"] / 1000.0, 0.28)
    tire_w = max(meta["wheelWidthMm"] / 1000.0, 0.18)
    wheelbase = max(meta["wheelbaseMm"] / 1000.0, length * 0.5)
    track = width * 0.82
    front_t = float(meta.get("frontAxleT", 0.20))
    rear_t = float(meta.get("rearAxleT", 0.78))
    front_t = min(0.36, max(0.10, front_t))
    rear_t = min(0.90, max(0.62, rear_t))
    # Axle T is measured from the nose. Front faces -Y after orientation.
    front_y = mins.y + length * front_t
    rear_y = mins.y + length * rear_t
    if rear_y - front_y < length * 0.40:
        front_y = -wheelbase * 0.5
        rear_y = wheelbase * 0.5
    centers = {
        "FL": (track * 0.5, front_y, radius),
        "FR": (-track * 0.5, front_y, radius),
        "RL": (track * 0.5, rear_y, radius),
        "RR": (-track * 0.5, rear_y, radius),
    }
    open_wheel_clearance(body, list(centers.values()), radius, tire_w)
    split_body_surfaces(body, glass_mat, trim_mat, paint_mat)
    shade_body(body)
    assign(body, paint_mat)

    wheels = []
    for corner, center in centers.items():
        add_wheel(corner, center, radius, tire_w, rubber, alloy, rotor, caliper, well)
        wheels.append({"corner": corner, "x": center[0], "y": center[1], "z": center[2], "radius": radius})

    # Cabin furniture stays inside the shell. Windows are the body glass faces, not floating cards.
    add_cube("UnderbodyPan", (0.0, 0.0, max(0.04, radius * 0.18)), (width * 0.28, max(0.4, wheelbase * 0.42), 0.02), well)
    add_cube("CabinFloor", (0.0, mins.y + length * 0.52, mins.z + height * 0.28), (width * 0.32, length * 0.20, 0.03), interior)
    add_cube("Dashboard", (0.0, mins.y + length * 0.36, mins.z + height * 0.48), (width * 0.30, 0.08, 0.08), interior)
    add_cube("SeatL", (width * 0.16, mins.y + length * 0.52, mins.z + height * 0.40), (0.16, 0.18, 0.16), interior)
    add_cube("SeatR", (-width * 0.16, mins.y + length * 0.52, mins.z + height * 0.40), (0.16, 0.18, 0.16), interior)
    add_cube("Headliner", (0.0, mins.y + length * 0.52, mins.z + height * 0.86), (width * 0.28, length * 0.16, 0.02), interior)
    add_cylinder("SteeringWheel", (width * 0.16, mins.y + length * 0.40, mins.z + height * 0.52), 0.16, 0.03, trim_mat, rot=(math.radians(70.0), 0.0, 0.0))

    # Lamps are projected onto the fascia. A miss skips the lamp instead of leaving a floating shard.
    tail_mat = ensure_material("bms_tail", (0.55, 0.05, 0.05), 0.1, 0.12, 1.0)
    place_flush_lamp(body, "HeadlightL", width * 0.33, mins.z + height * 0.37, (0.10, 0.012, 0.036), light, front=True)
    place_flush_lamp(body, "HeadlightR", -width * 0.33, mins.z + height * 0.37, (0.10, 0.012, 0.036), light, front=True)
    place_flush_lamp(body, "TaillightL", width * 0.33, mins.z + height * 0.40, (0.10, 0.012, 0.032), tail_mat, front=False)
    place_flush_lamp(body, "TaillightR", -width * 0.33, mins.z + height * 0.40, (0.10, 0.012, 0.032), tail_mat, front=False)
    add_cube("MirrorL", (width * 0.48, mins.y + length * 0.36, mins.z + height * 0.62), (0.06, 0.08, 0.04), paint_mat)
    add_cube("MirrorR", (-width * 0.48, mins.y + length * 0.36, mins.z + height * 0.62), (0.06, 0.08, 0.04), paint_mat)
    add_cube("BadgeFront", (0.0, mins.y + 0.01, mins.z + height * 0.46), (0.04, 0.01, 0.04), alloy)
    add_cube("BadgeRear", (0.0, maxs.y - 0.01, mins.z + height * 0.48), (0.05, 0.01, 0.03), alloy)

    keep_largest_island(body)
    objects = mesh_objects()
    ground_on_tires(objects)
    objects = mesh_objects()
    for obj in objects:
        mat_name = obj.data.materials[0].name if obj.data.materials else "none"
        print("BMS_PART %s material=%s faces=%d verts=%d" % (obj.name, mat_name, len(obj.data.polygons), len(obj.data.vertices)))
    print("BMS_FINAL_MESH body_verts=%d body_faces=%d" % (len(body.data.vertices), len(body.data.polygons)))
    mins, maxs = world_bounds(objects)
    for wheel in wheels:
        tire = bpy.data.objects.get("Wheel" + wheel["corner"] + "_Tire")
        if tire is None:
            continue
        tb_min, tb_max = world_bounds([tire])
        wheel["x"] = (tb_min.x + tb_max.x) * 0.5
        wheel["y"] = (tb_min.y + tb_max.y) * 0.5
        wheel["z"] = (tb_min.z + tb_max.z) * 0.5

    blend = os.path.join(out, "car_project.blend")
    glb = os.path.join(out, "car_final.glb")
    dae = os.path.join(out, "car_beamng.dae")
    bpy.ops.wm.save_as_mainfile(filepath=blend)
    bpy.ops.export_scene.gltf(filepath=glb, export_format="GLB", export_apply=True)
    write_dae(dae, objects)

    paint_hex = "#%02X%02X%02X" % tuple(int(round(c * 255.0)) for c in paint)
    def beam_mat(name, color, metallic, roughness, alpha=1.0):
        rgb = [int(color[i:i + 2], 16) / 255.0 for i in (1, 3, 5)]
        return {
            "name": name,
            "mapTo": name,
            "class": "Material",
            "Stages": [
                {"baseColorFactor": [rgb[0], rgb[1], rgb[2], alpha], "roughnessFactor": roughness, "metallicFactor": metallic},
                {}, {}, {},
            ],
            "dynamicCubemap": True,
            "materialTag0": "beamng",
            "materialTag1": "vehicle",
            "version": 1.5,
        }
    materials = {
        "bms_body": beam_mat("bms_body", paint_hex, 0.75, 0.22),
        "bms_glass": beam_mat("bms_glass", "#080B12", 0.08, 0.07, 1.0),
        "bms_interior": beam_mat("bms_interior", "#1A1C20", 0.0, 0.7),
        "bms_light": beam_mat("bms_light", "#F2F6F8", 0.1, 0.08, 0.7),
        "bms_rubber": beam_mat("bms_rubber", "#1A1A1A", 0.0, 0.90),
        "bms_alloy": beam_mat("bms_alloy", "#9EA3AA", 0.90, 0.22),
        "bms_caliper": beam_mat("bms_caliper", "#C81D25", 0.35, 0.28),
        "bms_trim": beam_mat("bms_trim", "#14161A", 0.12, 0.42),
        "bms_well": beam_mat("bms_well", "#080808", 0.0, 0.82),
    }
    with open(os.path.join(out, "main.materials.json"), "w", encoding="utf-8") as handle:
        json.dump(materials, handle, indent=2)

    glass_names = [obj.name for obj in objects if "glass" in obj.name.lower() or "windshield" in obj.name.lower()]
    rig = {
        "length": maxs.y - mins.y,
        "width": maxs.x - mins.x,
        "height": maxs.z - mins.z,
        "wheelbase": wheelbase,
        "frontTrack": track,
        "rearTrack": track,
        "wheelRadius": radius,
        "wheelWidth": tire_w,
        "wheels": wheels,
        "paintRgb": [int(round(c * 255.0)) for c in paint],
        "parts": {
            "body": ["Body"],
            "glass": glass_names or ["Glass"],
            "interior": ["CabinFloor", "Dashboard", "SeatL", "SeatR", "Headliner"],
            "light": ["HeadlightL", "HeadlightR", "TaillightL", "TaillightR"],
            "wheel": ["WheelFL_Tire", "WheelFR_Tire", "WheelRL_Tire", "WheelRR_Tire"],
        },
        "blend": blend,
        "glb": glb,
        "dae": dae,
    }
    with open(os.path.join(out, "car_rig_meta.json"), "w", encoding="utf-8") as handle:
        json.dump(rig, handle, indent=2)
    print("BMS_POST_OK " + glb)


if __name__ == "__main__":
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        raise
