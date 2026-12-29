# RobotImporter

> **This importer has moved.** New versions are at [Virtual-FTC/cs-step-converter](https://github.com/Virtual-FTC/cs-step-converter), and you can [download the newest one there](https://github.com/Virtual-FTC/cs-step-converter/releases/latest). It has a window with buttons, shows your robot in 3D, doesn't need FreeCAD, and comes in Windows, Mac and Linux versions.
>
> This page and version 1.8 stay here for anyone still using them. If a robot with mecanum wheels drives slowly after you convert it with version 1.9, get a newer version, or use 1.8 from this page.

**Want version 1.8?** Download the ready-made Windows program from the [latest release](https://github.com/jweiland1/claudeimporter/releases/latest). You also need [FreeCAD](https://www.freecad.org/downloads.php), but no build tools. It makes robots for the website or for the [offline BioBuzz game](https://github.com/VRS-RobotImporter/RobotImporter/releases/tag/biobuzz-webgl-v0.4.6).

**Prefer windows and buttons to typing commands?** The [Robot Importer app](https://github.com/VRS-RobotImporter/RobotImporter/releases/tag/v0.2.0) (version 0.2.0 or newer) finds the same intake, shooter and moving parts, and doesn't need FreeCAD.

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
| Pick up and shoot (colliders) | `Mechanisms.cs` (a port of `mechanisms.py` in the Python Robot Importer) adds the game's invisible pick-up and shooting boxes: `<collider>` tags run by motor 4 (intake) and motor 5 (shooter). The intake side comes from parts named like an intake, or from the config. The shooting direction comes from which way the shooter's hood leans (`ShootWay.cs`); if it can't tell, the program asks or prints PLEASE CHECK. Held pieces wait inside the robot: in a clear path up to the shooter, in the open space between the intake and the shooter, or in a catapult's tray or a carousel's pockets (`HoldPath.cs`, `Pockets.cs`), or where `--held` puts them (games without `hold_path` support hold them in front of the robot instead). The shot's speed and angle are worked out with the game's own gravity, drag and time step so the piece drops into the raised bin. |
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

It asks these questions first, before it starts on the robot. The first one is **"Will you play this robot on the website
(robotimporter.vrobotsim.online) or in the offline BioBuzz game?"** (`--target website|offline`; Enter means website). Not every robot has all of these parts, so press Enter for the
usual answer:

| Question | Flag | Enter means |
|---|---|---|
| Is this a single shooter (pollen only) or a dual shooter (pollen and nectar)? | `--shooter single\|dual` | single |
| Does it have a flip-down bar at the bottom for knocking pollen off the flower? | `--flipbar yes\|no`, `--flipbar-parts "a;b"`, `--flipbar-degrees <degrees>` | yes when parts are named like one, such as "Intake bar arm"; otherwise no |
| Does it have a blocker device that slides up? | `--blocker yes\|no`, `--blocker-parts "a;b"`, `--blocker-travel <inches>` | no |
| Which way does the robot's front point in the CAD? | `--front +X` (or `-X +Y -Y +Z -Z`) | work it out from the CAD |
| Where is the intake: front, back, left side or right side? | `--intake front\|back\|left\|right\|none` | work it out from the part names |
| What kind of shooter: flywheel or catapult? | `--shooter-kind flywheel\|catapult\|none` | flywheel |
| Does it shoot from a turret or in a fixed direction? (offline) | `--turret none\|360\|180\|-90..45`, `--shoot front\|back\|left\|right` | work it out from the part names |
| Where do held pieces sit? (never asked; only if they look wrong in the game) | `--held "forward,left,up;..."` in mm, first shot first, or `--held auto` | worked out from the CAD; the test report prints the places used |
| Which way should it shoot? If it has a turret, choose the way the turret should point. (website) | `--website-shoot front\|back\|left\|right` | a fixed shooter's own side; the front for a turret |
| What drive wheels does it use: mecanum or plain wheels? | `--wheels mecanum\|plain` | work it out from the CAD |

**For the website** the robot gets one shooter that always shoots the same way, and no turning turret, because the website's older game
can't do more yet. The single/dual, flip-down bar, blocker, turret and "which parts turn" questions are skipped. Aim by turning the robot. The
website's intake picks up pollen, but left nectar on the floor when tested on December 25, 2026, and the shot is set for pollen. What the robot really has stays in
`robot.config.json`, so `build robot.config.json --target offline` (or `website`) switches the same robot over. Both write the same
game folder, so the last one built is the one in it. When only flags are given and `--target` isn't, it builds for the offline game.

**Rule:** a robot holds 4 pieces at most: pollen (single shooter), or pollen and nectar together (dual shooter).

The answers are saved in `robot.config.json`, and `build` reuses them. If you import the same robot again, Enter keeps each saved
answer. In a script, add `--yes` (use the guesses) or any of the flags: then nothing is asked. Flags also work with `build`.
`--pickup` is the older name of `--intake`. `--ask` asks even when the answers are piped in. Your STEP file is never changed.

What the answers do in the game:

* A single shooter takes pollen only (2.8 in); nectar (3.6 in) is kept out. A dual shooter holds up to 4 pieces, pollen and nectar in
  any mix, and has a second shooter for nectar with a push for its weight, run by motor 6 (T / G keys). Tested with a real
  dual-shooter design on December 25, 2026: two launchers side by side each shoot from their own place, the wider one nectar. Older games, and the website, hold 3 pollen and 1 nectar instead (`nectarHolds`).
  The game's Preload menu puts each piece in the right place on a dual. It can still put nectar in a single shooter.
* For a turret there is one more question after the CAD file has been read: **which parts turn with it?** You pick them from a numbered
  list with sizes and places, so odd part names don't matter. If it can't tell which way the turret faces, it asks that too. If nobody
  knows which way a fixed shooter points and no part is named like one, it asks for the shooter's parts the same way.
  Flags: `--turret-parts "name1;name2"`, `--turret-faces back`, `--shooter-parts "name"`. With `--yes`, or answers as flags, nothing is asked.
* A flip-down bar swings in the game on this computer (December 25, 2026 or later) and knocks pollen out of a flower. **N** key or gamepad
  **Back/View** button: down, and again: folded up. Its rollers spin while it is down, and it only pushes pollen and nectar. The importer
  finds its arms, what sits on them, the hinge and the stop, then asks "Which of these parts swing down as the flip-down bar?" and
  "How far does it swing down?". The CAD should show it folded up. Programs can use it as the motor `flipBar` (+ down, - up) when a
  motor is free. On the website it stays folded.
  A belt that runs from the hinge to a roller on the arms swings too, with its pulleys. A round bar pushes pieces like a roller, even
  if it is only named "Intake bar".
* A blocker slides up in the game on this computer (December 25, 2026 or later), and pollen and nectar bounce off it. **B** key or gamepad
  **right trigger**: once to raise it, again to lower it. After the CAD file has been read, you pick the parts that slide and say how many
  inches they go up. The CAD should show it lowered. Programs can use it as the motor `blocker` (+ up, - down) when a motor is free.
  Other robots drive through it: only game pieces hit it. Older games, and the website, leave it down.
* Pollen and nectar drawn in the CAD file (parts named that, the size of one) are left out of the robot.
* A catapult shoots in a higher arc, still one piece at a time. Its arm stays still in the game. In the offline game its pieces sit side by side in the
  tray, when a part of the catapult is named like one (tray, cup, basket, bucket, cradle, scoop...).
* A single shooter with a carousel (a part named carousel, spindexer or revolver) holds one piece in each pocket in the offline game.
* A turret turns and aims by itself at the raised bin in the game on this computer (December 24, 2026 or later), within the range
  you give. To turn it by hand: G / T keys or D-pad right / left (dual shooter: Y / H keys, X button / left trigger); 2 seconds after
  you let go it aims by itself again. Programs can use it as the motor `turret`. The shot leaves the way the turret points, and
  its strength is set for the distance. Only the turret's shape turns: its solid shape for bumping into things stays still.
  Older games, and the website, leave it still and shoot one way: the front, or the side nearest the middle of its range.
  `--turret-aim front` turns this off.
* Plain wheels drive and turn but can't go sideways.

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

### Or play it on your own computer

`webgl-launcher/` runs a WebGL build of the BioBuzz game from a folder on your computer. No AI tools are needed. The game itself is not in this repository: you need a WebGL build of it, plus Python 3.

1. Copy everything in `webgl-launcher/` into the folder of the WebGL build (the one with `index.html`).
2. In that `index.html`, add `<script type="module" src="open-robot.mjs"></script>` just before `</body>`.
3. Make a `robots/` folder there with a `robots.json` that lists the robots to show as buttons, such as `["Shooter Bot"]`, and put each robot's game folder in `robots/<name>/`. For no buttons, use `[]`.
4. Open `Play BioBuzz.bat`, then press a robot's button or choose any game folder.

To import a robot by drag and drop, put `RobotImporter.exe` beside `Import a robot.bat` and drop a STEP file on it. To change a wrong guess, edit `robot.config.json` and drop that on it.

## The config file

Lengths are millimetres in the STEP file's own axes; angles are degrees. The most useful settings:

| Setting | Meaning |
|---|---|
| `robotName` | Name shown in the game (40 characters, no `\ / : * ? " < > \| .`). |
| `upAxis`, `forwardAxis` | `+X -X +Y -Y +Z -Z`. Found from the wheels; if the robot drives backwards in the game, flip the sign of `forwardAxis`. |
| `simplifyGridMm`, `maxTrianglesPerLink` | Mesh size. The browser stores meshes as text, so smaller is faster. |
| `robotMassKg` | Spread over the parts by volume. |
| `drive.motor` | Motor model, free speed, gear ratio, stall torque, encoder ticks (default goBILDA 5203 312 RPM), and what the game's `<motor>` tag gets: `gameBrand` (3), `gameRatio` (20, a whole number) and `gameTorque` (297.4). |
| `drive.wheels[]` | One per wheel: `position` (frontleft, frontright, backleft, backright: the names the game's gamepad code uses), `groups` (the wheel's assembly paths), centre, axle, radius, `mecanum`, `rollerHand`, `gameWheelType` (`2:0` = the game's mecanum wheel, `0:0` = its plain wheel), `motorGroup`. |
| `mechanisms` | `pickup`: front, back, left, right or none (default front). `shoot`: front, back, left, right, `turret` or none. `distance`: near (0.65 m), medium (1.03 m, where the robot starts) or far (1.5 m) from the raised bin. `shooters`: `single` (pollen only) or `dual` (a second shooter for nectar). `shooterKind`: flywheel or catapult. `turret`: none, 360 or from..to in degrees (0 = front, + = left). `turretAim`: auto (it turns and aims), front (one fixed way), or `game` (the older way, for a game that aims by itself). `turretGroups`: the assemblies that turn. `turretPivotMm`: a point on the line they turn about, in CAD axes. `turretRestDegrees`: the way the turret faces in the CAD. `turretDegreesPerSecond`: how fast it turns (180). `flipBar`: true or false (written down only). `holds`: pieces held at once, 4 at most. `nectarHolds`: how many of those are nectar on a dual robot (1). Found from part names such as *intake*, *roller bar*, *claw* and *shooter*, *flywheel*, *launcher*, *turret*. |
| `links[]` | Which assembly paths make up each moving part. `"*"` = everything else (the chassis). |
| `joints[]` | `type` revolute / continuous / prismatic / fixed, `parent`, `child`, `pivotMm`, `axis`, `lower`/`upper` (null = found by the sweep), `enabled`. |

Assembly paths look like `Robot/Drivetrain/Mecanum Wheel FL` (the names in the CAD tree, joined by `/`).

**Roller hand.** Seen from above, with the robot's front at the top: `left` means the roller touching the floor
runs from front-left to back-right, `right` the other way. A correct mecanum drive ("X pattern") has
frontleft and backright `right`, frontright and backleft `left`: the rollers on top of the wheels point to the middle of the
robot. The game puts its own wheels on in that pattern, so a CAD that shows them otherwise only gets a warning.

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
  times the pollen's mass (0.002973 kg). With `turretAim` set to `game`, a turret has a negative push and a box pointing down.
  On a dual, both `<store>` tags have `shared="4"`: the most of both kinds together.
  A turret that turns is one more line, `<turret link triangles pivot rest lower upper speed motor/>`: the last `triangles`
  triangles of that link's STL are the turret. Games that don't know the tag skip it.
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
| `Questions.cs` | The questions, and the command-line flags that answer them. |
| `Pockets.cs` | Where held pieces sit in a catapult's tray or a carousel's pockets. |
| `HoldPath.cs` | Where held pieces sit inside the robot (`hold_path`). `RobotImporter holdpath <game folder>` adds it to a finished folder. |
| `Tests.cs` | Structure, joint sweep, wheel, motor, gamepad, and pick-up/shooting tests. |
| `GameFolder.cs` | The website's folder checks, ported from `Resources/robotFiles.mjs`. |
| `Report.cs` | `report.md`. |
| `SelfTest.cs` | A made-up mecanum robot for `selftest`. |
| `Geometry.cs` | Vectors, boxes, meshes, STL read/write, mesh simplification, voxel grid. |
| `samples/make_test_robot.py` | FreeCAD script that makes `samples/test_mecanum_bot.step` (and, with `SHOOTER=1`, `samples/test_shooter_bot.step`). |
| `samples/expected output/` | What the program makes from each sample STEP file. |

## License

The code in this project is under the [MIT License](LICENSE), except for these three files, which contain or are based on other people's work and are not covered by it:

* `src/RobotImporter/Resources/robotFiles.mjs` (from the Virtual Robot Simulator website)
* `src/RobotImporter/GameFolder.cs` (based on `robotFiles.mjs`)
* `src/RobotImporter/Mechanisms.cs` (based on `mechanisms.py` in [VRS-RobotImporter](https://github.com/VRS-RobotImporter/RobotImporter), mostly by Joshua Chen)

The license does not cover the BioBuzz game, robot models made by others, or FreeCAD, which has its own license.
