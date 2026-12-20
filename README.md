# RobotImporter

A stand-alone C# (.NET 8) program that turns an FTC robot's **STEP file** into a **game folder** for the
Virtual Robot Simulator: <https://robotimporter.vrobotsim.online/configpage.html> → *Choose the folder it made*.

```
robot.step ──FreeCAD──▶ parts + meshes ──▶ find wheels, motors, pivots ──▶ robot.config.json
                                                                              │ (edit if needed)
                              report.md ◀── tests ◀── links + joints ◀────────┘
                                             │
                                             ▼
                          "<Robot> game folder"/robotfile.urdf + unitycomp_N.stl
```

## What it does

| Step | How |
|---|---|
| Start from a STEP file | `StepFile.cs` reads the STEP header, units, part names and assembly tree (no FreeCAD needed for this). |
| Use FreeCAD | `Resources/freecad_extract.py` is embedded in the program. It is run with FreeCAD's command line (`FreeCADCmd`) to turn every solid into a triangle mesh and to list its volume, bounding box, inertia axes and cylindrical faces. Results are cached, so a rebuild after editing the config is instant. |
| Find 4 wheels (usually mecanum) | `Analyzer.cs`: round, disc-shaped assemblies at the bottom of the robot, of equal size, with axles in the same direction. Mecanum wheels are recognised by their rollers (many equal parts) or names. The roller angle is measured from the roller geometry, so a wheel mounted on the wrong side is caught. |
| Find the motors on those wheels | Parts named like motors (goBILDA 5202/5203/5204, REV HD Hex, Core Hex, UltraPlanetary, NeveRest…), or motor-sized cans, whose shaft is on the wheel axle (direct drive) or parallel to it (belt, chain or gears). |
| Check the pivot points / joints | A pivot is where two sub-assemblies share a shaft and its hole/bearing on **one** line. (Bolted parts share several parallel lines: a bolt pattern, so they are not treated as joints.) Sub-assemblies named like arms, lifts or slides with no shaft found are listed in the config, switched off, for you to finish. |
| Make sure the joints work, test them | Every joint is swept through its whole range in small steps and checked for collisions with the rest of the robot. The free range becomes the joint limits. The pivot point must be on the moving part and next to its parent. The link tree must have one root and no loops. |
| Create a config file | `robot.config.json`: everything that was found, in plain words and CAD millimetres, ready to edit. |
| Convert to URDF | `Builder.cs` writes `robotfile.urdf` and one `unitycomp_N.stl` per moving part, in the exact layout the game's importer reads (see below), with the drive motors wired to the game's four drive slots and a motor or servo for each mechanism joint. |
| Test the motors on the four wheels | Each motor is powered alone; the robot's motion is worked out from the wheel positions and the measured roller angles. Every wheel must have its own motor, and each motor must move the robot (diagonally, for mecanum). |
| Pick up and shoot (colliders) | `Mechanisms.cs` (a port of `mechanisms.py` in the Python Robot Importer) adds the game's invisible pick-up and shooting boxes: `<collider>` tags run by motor 4 (intake) and motor 5 (shooter). The intake side and shooting direction come from parts named like an intake or shooter, or from the config. The shot's speed and angle are worked out with the game's own gravity, drag and time step so the piece drops into the raised bin. |
| Run it with a gamepad | The program simulates the game's own gamepad code (`InputActionManager.MecanumMotion` in UPM-RobotConstructorKit): forward, back, strafe both ways, turn both ways, diagonal, arc and stop. Each must move the robot the right way with no unwanted turning or drift. |
| The website's own check | `GameFolder.cs` is a C# port of `readGameFolder()` from the site's `robotFiles.mjs` (embedded in the program), plus the game's wiring rules (motor slots, motor directions, wheel corners, wheel type), the same ones `checks.py` in the Python Robot Importer uses. |

Then you drive it for real on the website with a gamepad (see *Put it in the game*).

## Requirements

* Windows, macOS or Linux.
* **FreeCAD 0.21 or newer** (free): <https://www.freecad.org/downloads.php>. The program finds it in the usual install folders. Otherwise pass `--freecad "C:\Program Files\FreeCAD 1.0\bin\FreeCADCmd.exe"` or set `FREECAD_CMD`.
* To build from source: the .NET 8 SDK. The published `RobotImporter.exe` needs nothing else.

## Build

```
cd src/RobotImporter
dotnet build -c Release
# one self-contained file:
dotnet publish -c Release -r win-x64      # or osx-arm64, osx-x64, linux-x64
```

`build-all.ps1` / `build-all.sh` publish for Windows, macOS and Linux at once.

## Use

```
RobotImporter MyRobot.step --name "Team 1234 Bot"
```

This makes a work folder **`MyRobot import`** next to the STEP file:

| File | What it is |
|---|---|
| `Team 1234 Bot game folder/` | Give this folder to the website. |
| `robot.config.json` | What was found. Edit it, then run `RobotImporter build "MyRobot import/robot.config.json"`. |
| `report.md` | Every test with PASS / WARN / FAIL, the joint table, the motor test and the gamepad test. |
| `extracted/` | FreeCAD's output (cached). Delete it to make FreeCAD read the STEP file again. |

Other commands:

```
RobotImporter init    MyRobot.step                     only find things and write robot.config.json
RobotImporter build   "MyRobot import/robot.config.json"
RobotImporter check   "MyRobot import/Team 1234 Bot game folder"   the website's checks
RobotImporter inspect MyRobot.step                     parts and assemblies, no FreeCAD needed
RobotImporter selftest                                 a built-in test robot, no FreeCAD needed
```

The exit code is 0 when every test passed and 2 when one failed, so it can be used in scripts.

### Put it in the game

1. Open <https://robotimporter.vrobotsim.online/configpage.html> (home page → **My Robots**).
2. Under **2 Choose the folder it made**, choose or drop the game folder. The page says *Ready: 4 wheels, … MB*.
3. Press **Import into the game**. The game opens the robot on the field you chose.
4. Plug in a gamepad (press a button so the browser sees it): left stick drives and strafes, right stick turns.
5. On the keyboard, **R** / **F** run the intake (motor 4) and **V** / **C** the shooter (motor 5).

## The config file

Lengths are millimetres in the STEP file's own axes; angles are degrees. The most useful settings:

| Setting | Meaning |
|---|---|
| `robotName` | Name shown in the game (40 characters, no `\ / : * ? " < > \| .`). |
| `upAxis`, `forwardAxis` | `+X -X +Y -Y +Z -Z`. Found from the wheels; if the robot drives backwards in the game, flip the sign of `forwardAxis`. |
| `simplifyGridMm`, `maxTrianglesPerLink` | Mesh size. The browser stores meshes as text, so smaller is faster. |
| `robotMassKg` | Spread over the parts by volume. |
| `drive.motor` | Motor model, free speed, gear ratio, stall torque, encoder ticks (default goBILDA 5203 312 RPM), and what the game's `<motor>` tag gets: `gameBrand` (3), `gameRatio` (20, a whole number) and `gameTorque` (297.4). |
| `drive.wheels[]` | One per wheel: `position` (frontleft, frontright, backleft, backright: the names the game's gamepad code uses), `groups` (the wheel's assembly paths), centre, axle, radius, `mecanum`, `rollerHand`, `gameWheelType` (`2:0` = the game's mecanum wheel), `motorGroup`. |
| `mechanisms` | `pickup`: front, back, left, right or none (default front). `shoot`: front, back, left, right, `turret` (the game aims at the closer bin) or none. `distance`: near (0.65 m), medium (1.03 m, where the robot starts) or far (1.5 m) from the raised bin. `holds`: pieces held at once (4). Found from part names such as *intake*, *roller bar*, *claw* and *shooter*, *flywheel*, *launcher*, *turret*. |
| `links[]` | Which assembly paths make up each moving part. `"*"` = everything else (the chassis). |
| `joints[]` | `type` revolute / continuous / prismatic / fixed, `parent`, `child`, `pivotMm`, `axis`, `lower`/`upper` (null = found by the sweep), `enabled`. |

Assembly paths look like `Robot/Drivetrain/Mecanum Wheel FL` (the names in the CAD tree, joined by `/`).

**Roller hand.** Seen from above, with the robot's front at the top: `left` means the roller touching the floor
runs from front-left to back-right, `right` the other way. A correct mecanum drive ("X pattern") has
frontleft and backright `left`, frontright and backleft `right`.

## The game folder format

The website (`robotFiles.mjs`) and the game's importer read this. It matches what the Python Robot Importer
(`to_vrs.py` in VRS-RobotImporter/RobotImporter) writes, which has been tested in the game:

* `robotfile.urdf` and, beside it, `unitycomp_N.stl` for every link that is not a wheel. `unitycomp_0` is the chassis.
  A link is just `<link name="unitycomp_N"><mass value="…"/></link>`: the game loads the STL with the link's name.
* Every STL is binary, in **millimetres**, in the **robot's** frame (not the link's). Joint origins are in
  **centimetres**, also in the robot's frame (not relative to the parent). Axes: **y up, front = −z, left = −x**
  (the game turns the robot half way round). The origin is on the floor between the drive wheels, so each wheel is in
  its own quadrant: the game picks each wheel's roller direction from that.
* A drive wheel is a `revolute` joint with `<limit lower="" upper=""/>` and, last, `<wheel type="2:0" offset="+/0" …/>`.
  Its axis points inward, its child link has no STL (the game draws its own wheel), and all wheels sit at the height of
  the lowest one. The tag order is parent, child, axis, origin, limit, wheel.
* Drive motors: `<motor name="frontLeft" index="0" brand="3" ratio="20"><override rpm=… torque=… encoder=…/><powered joints="unityjoint_N + 1"/></motor>`.
  The game's names are for a robot facing the other way: its frontLeft (slot 0) is the real **back-right** wheel,
  backLeft (1) the real front-right, frontRight (2) the real back-left, backRight (3) the real front-left. Its "Right"
  wheels are powered `- 1`. Slot 4 is the intake and 5 the shooter; other joint motors take the free slots up to 6, and limited revolute joints get a `<servo>`.
* Mechanism joint limits are radians (revolute) or cm (prismatic).
* Picking up and shooting are `<collider name="Intake|Shooter" group="0">` boxes on `unitycomp_0`. Box positions and
  sizes are in mm and use their own frame: +Z is the robot's back (as above) but **+X is its left**. The intake box
  spans the whole chosen side, from the floor to 200 mm and 130 mm past the robot, and holds pieces while motor
  `intake` (slot 4) runs. `<store limit="4" type="pile" …/>` must come **before** `<intake>`, and every `<condition>`
  needs a `condition` attribute or the robot won't open. The shooter is a 50 mm box 60 mm above the robot, turned (its
  `rpy` is a quaternion x y z w) to point the shot; only the first `velocity` number is used, the push: speed in m/s
  times the pollen's mass (0.002973 kg). A turret has a negative push and a box pointing down.
  The robot's body collisions need nothing in the URDF: the game makes convex colliders from each `unitycomp_N.stl`.

## Tested

* `RobotImporter selftest` and the sample STEP (`samples/test_mecanum_bot.step`, made in FreeCAD with
  `samples/make_test_robot.py`): 4 mecanum wheels found with the right roller directions, a motor on each axle,
  the arm's pivot found on its shaft, the arm sweep stops where it hits the chassis, all tests pass.
* On the live site in a browser: the website accepts the sample game folder (*Ready: 4 wheels*), the game imports and
  saves the robot with its arm, and in a Tele-Op match the keyboard drives it forward (W), strafes it (D) and turns it (E).
  A real gamepad still needs to be tried by a person.
* Pick-up and shooting: for front, left and turret shooters the `<collider>` output is identical to the Python
  `mechanisms.py`. In the live game, `samples/test_shooter_bot.step` (intake roller at the front, flywheel at the back;
  shooting set to front) imported and saved; with 4 pollen preloaded, the shooter (V) put them in the blue bin
  (score 10 → 32), and the intake (R) picked 3 pollen off the floor, which it then shot back at the bin.

## Source files

| File | |
|---|---|
| `Program.cs` | Command line. |
| `StepFile.cs` | STEP (ISO 10303-21) reader: header, units, part names, assembly tree. |
| `FreeCad.cs` + `Resources/freecad_extract.py` | Finds FreeCAD and runs the embedded script. |
| `Analyzer.cs` | Finds the robot's axes, wheels, roller angles, motors, sub-assemblies and pivots; writes the first config. |
| `Builder.cs` | Links, joints, meshes, masses; writes the URDF and STL files. |
| `Mechanisms.cs` | Pick-up and shooting boxes, the shot's path, and their `<collider>` tags. |
| `Tests.cs` | Structure, joint sweep, wheel, motor, gamepad, and pick-up/shooting tests. |
| `GameFolder.cs` | The website's folder checks, ported from `Resources/robotFiles.mjs`. |
| `Report.cs` | `report.md`. |
| `SelfTest.cs` | A made-up mecanum robot for `selftest`. |
| `Geometry.cs` | Vectors, boxes, meshes, STL read/write, mesh simplification, voxel grid. |
| `samples/make_test_robot.py` | FreeCAD script that makes `samples/test_mecanum_bot.step` (and, with `SHOOTER=1`, `samples/test_shooter_bot.step`). |
| `samples/expected output/` | What the program makes from each sample STEP file. |
