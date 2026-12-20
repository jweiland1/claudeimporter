# Builds a test FTC-style robot STEP: chassis, 4 motors, 4 mecanum wheels (hub + 10 rollers), pivoting arm.
# Run: FreeCADCmd make_test_robot.py   (writes test_mecanum_bot.step next to this script)
# With SHOOTER=1 it also adds an intake roller at the front and a flywheel shooter at the back,
# and writes test_shooter_bot.step instead.
import FreeCAD as App, Part, Import, math
from FreeCAD import Vector, Rotation, Placement

import os
SHOOTER = os.environ.get("SHOOTER") == "1"
OUT = os.environ.get("OUT", os.path.join(os.path.dirname(os.path.abspath(__file__)), "test_shooter_bot.step" if SHOOTER else "test_mecanum_bot.step"))
doc = App.newDocument("TestBot")

def feat(name, shape, parent):
    f = doc.addObject("Part::Feature", name)
    f.Shape = shape
    parent.addObject(f)
    return f

def part(name, parent=None):
    p = doc.addObject("App::Part", name)
    if parent: parent.addObject(p)
    return p

robot = part("TestMecanumBot")
chassis = part("Chassis", robot)
feat("BasePlate", Part.makeBox(400, 400, 10, Vector(-200, -200, 90)), chassis)
feat("ArmTower", Part.makeBox(20, 20, 150, Vector(-10, -150, 100)), chassis)
feat("ArmShaft", Part.makeCylinder(4, 60, Vector(-30, -140, 230), Vector(1, 0, 0)), chassis)

R_WHEEL_AXLE_Z = 52
corners = {"FL": (-1, 1), "FR": (1, 1), "BL": (-1, -1), "BR": (1, -1)}
for tag, (sx, sy) in corners.items():
    # motor: 5203 style can, axis along X, coaxial with the wheel
    m = part(f"goBILDA_5203_Motor_{tag}", chassis)
    x0 = sx * 205 - (120 if sx > 0 else 0)
    feat(f"MotorCan_{tag}", Part.makeCylinder(18, 120, Vector(x0 if sx > 0 else -205, sy * 150, R_WHEEL_AXLE_Z), Vector(1, 0, 0)), m)
    # wheel
    w = part(f"Mecanum_Wheel_96mm_{tag}", robot)
    cx = sx * 235
    feat(f"Hub_{tag}", Part.makeCylinder(30, 50, Vector(cx - 25, sy * 150, R_WHEEL_AXLE_Z), Vector(1, 0, 0)), w)
    hand = 1 if tag in ("FL", "BR") else -1
    for i in range(10):
        a = 2 * math.pi * i / 10
        radial = Vector(0, math.cos(a), math.sin(a))
        center = Vector(cx, sy * 150, R_WHEEL_AXLE_Z) + radial * 42
        # roller axis = wheel axis (X) rotated +-45 deg about the radial direction
        axis = Rotation(radial, hand * 45).multVec(Vector(1, 0, 0))
        start = center - axis * 20
        feat(f"Roller_{tag}_{i}", Part.makeCylinder(10, 40, start, axis), w)

arm = part("Arm", robot)
tube = Part.makeCylinder(8, 20, Vector(10, -140, 230), Vector(1, 0, 0)).cut(
    Part.makeCylinder(4.2, 20, Vector(10, -140, 230), Vector(1, 0, 0)))
feat("ArmBearing", tube, arm)
feat("ArmBeam", Part.makeBox(16, 300, 16, Vector(12, -132, 222)), arm)

if SHOOTER:
    # an intake roller across the front edge of the plate, and a flywheel on a tower at the back
    feat("Intake_Roller", Part.makeCylinder(15, 360, Vector(-180, 210, 95), Vector(1, 0, 0)), chassis)
    feat("Shooter_Mount", Part.makeBox(60, 40, 140, Vector(-30, -190, 100)), chassis)
    feat("Shooter_Flywheel", Part.makeCylinder(40, 20, Vector(-10, -170, 270), Vector(1, 0, 0)), chassis)

doc.recompute()
Import.export([robot], OUT)
print("WROTE", OUT)
