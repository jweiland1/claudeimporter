# Embedded in RobotImporter.exe and run by FreeCAD's command line (FreeCADCmd).
# Reads a STEP file, walks its assembly tree and writes, for every solid:
#   parts/part_N.stl  (tessellated, global coordinates, millimetres)
#   parts.json        (names, assembly path, volume, bounding box, inertia axes, cylinder faces)
# Settings come from environment variables because FreeCADCmd does not pass script arguments.
import os, sys, json, math, traceback
import FreeCAD as App
import Part, Import, MeshPart

STEP = os.environ["RI_STEP"]
OUT = os.environ["RI_OUT"]
LIN = float(os.environ.get("RI_LINEAR_DEFLECTION", "0.5"))
ANG = float(os.environ.get("RI_ANGULAR_DEFLECTION", "0.35"))
MAX_CYL = int(os.environ.get("RI_MAX_CYLINDERS", "40"))

os.makedirs(os.path.join(OUT, "parts"), exist_ok=True)
log = open(os.path.join(OUT, "freecad_log.txt"), "w")

def say(*a):
    print(*a)
    log.write(" ".join(str(x) for x in a) + "\n")
    log.flush()

def v(p):
    return [round(p.x, 5), round(p.y, 5), round(p.z, 5)]

doc = App.newDocument("RobotImport")
say("Reading", STEP)
Import.insert(STEP, doc.Name)
doc.recompute()

GROUPS = ("App::Part", "App::DocumentObjectGroup", "Assembly::AssemblyObject")
parts = []

def add_solid(solid, label, path, mat):
    s = solid.copy()
    s.transformShape(mat, True)  # copy=True keeps exact geometry; mat is rigid
    idx = len(parts)
    stl = "part_%d.stl" % idx
    try:
        mesh = MeshPart.meshFromShape(Shape=s, LinearDeflection=LIN, AngularDeflection=ANG, Relative=False)
        mesh.write(os.path.join(OUT, "parts", stl))
        tris = mesh.CountFacets
    except Exception as e:
        say("Could not mesh", label, e)
        return
    bb = s.BoundBox
    info = {
        "id": idx, "label": label, "path": path, "stl": "parts/" + stl, "triangles": tris,
        "volume": round(s.Volume, 3), "area": round(s.Area, 3),
        "bboxMin": [bb.XMin, bb.YMin, bb.ZMin], "bboxMax": [bb.XMax, bb.YMax, bb.ZMax],
        "centerOfMass": v(s.CenterOfMass) if hasattr(s, "CenterOfMass") else v(bb.Center),
    }
    try:
        pp = s.PrincipalProperties
        info["inertiaAxes"] = [v(pp["FirstAxisOfInertia"]), v(pp["SecondAxisOfInertia"]), v(pp["ThirdAxisOfInertia"])]
        info["inertiaMoments"] = [round(x, 3) for x in pp["Moments"]]
    except Exception:
        pass
    cyl = []
    for f in s.Faces:
        try:
            surf = f.Surface
            if isinstance(surf, Part.Cylinder):
                c = {"radius": round(surf.Radius, 4), "axis": v(surf.Axis), "point": v(surf.Center), "area": round(f.Area, 3)}
                # skip duplicates (a cylinder is often split into two half faces)
                if not any(abs(c["radius"] - o["radius"]) < 1e-3 and
                           abs(sum(a * b for a, b in zip(c["axis"], o["axis"]))) > 0.9999 and
                           math.dist(c["point"], o["point"]) < 1e-3 for o in cyl):
                    cyl.append(c)
        except Exception:
            pass
    cyl.sort(key=lambda c: -c["area"])
    info["cylinders"] = cyl[:MAX_CYL]
    parts.append(info)

def shape_of(obj):
    sh = getattr(obj, "Shape", None)
    if sh is None or sh.isNull():
        return None
    return sh

def walk(obj, mat, path, depth=0):
    if depth > 60:
        return
    t = obj.TypeId
    if t == "App::Link" or t == "App::LinkElement":
        target = obj.getLinkedObject(True)
        lp = obj.LinkPlacement.toMatrix() if hasattr(obj, "LinkPlacement") else obj.Placement.toMatrix()
        count = getattr(obj, "ElementCount", 0) or 0
        if count > 0:
            for el in obj.ElementList:
                walk(el, mat * lp, path + [obj.Label], depth + 1)
        elif target is not None and target is not obj:
            # walk the target as if it sat at the link's placement
            inner = target.Placement.toMatrix().inverse() if hasattr(target, "Placement") else App.Matrix()
            walk_target(target, mat * lp * inner, path + [obj.Label], obj.Label, depth + 1)
        return
    walk_target(obj, mat, path, obj.Label, depth)

def walk_target(obj, mat, path, label, depth):
    t = obj.TypeId
    if t in GROUPS or (hasattr(obj, "Group") and not hasattr(obj, "Shape")) or t in GROUPS:
        m = mat * obj.Placement.toMatrix() if hasattr(obj, "Placement") else mat
        for child in getattr(obj, "Group", []):
            if child.TypeId.startswith("App::Origin") or child.TypeId in ("App::Line", "App::Plane", "App::Point"):
                continue
            walk(child, m, path + [label], depth + 1)
        return
    sh = shape_of(obj)
    if sh is None:
        return
    if not getattr(obj, "Visibility", True) and obj.InList:
        pass  # hidden bodies are still part of the robot in a STEP export
    # obj.Shape already includes obj.Placement
    solids = sh.Solids
    if not solids:
        say("No solids in", label, "(skipped: surfaces only)")
        return
    if len(solids) == 1:
        add_solid(solids[0], label, path, mat)
    else:
        for i, so in enumerate(solids):
            add_solid(so, "%s#%d" % (label, i + 1), path + [label], mat)

roots = [o for o in doc.Objects if not o.InList and not o.TypeId.startswith("App::Origin")
         and o.TypeId not in ("App::Line", "App::Plane", "App::Point")]
say("Root objects:", [r.Label for r in roots])
try:
    for r in roots:
        walk(r, App.Matrix(), [])
except Exception:
    say(traceback.format_exc())

result = {"source": STEP, "units": "mm", "freecadVersion": ".".join(App.Version()[:3]), "parts": parts}
with open(os.path.join(OUT, "parts.json"), "w") as f:
    json.dump(result, f, indent=1)
say("DONE", len(parts), "solids")
log.close()
