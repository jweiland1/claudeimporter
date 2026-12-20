# Shooter Bot: import report

Made 2026-12-20 01:08 by RobotImporter 1.0.0 from `test_shooter_bot.step`.

**All tests passed** (0 warning(s)).

Game folder: `/tmp/work/fixtures/test_shooter_bot import/Shooter Bot game folder`

## Put it in the game
1. Open https://robotimporter.vrobotsim.online/configpage.html (My Robots on the home page).
2. Under **Choose the folder it made**, choose or drop the game folder above. The page should say *Ready: 4 wheels, 0.1 MB*.
3. Press **Import into the game**, connect a gamepad, and drive: left stick moves, right stick turns.

## Robot
- Axes: up = CAD +Z, forward = CAD +Y. The game folder uses the game's own format: STL in mm, joint origins in cm, y up, front = -z, left = -x.
- Drive: mecanum, 4 wheels, motor goBILDA 5203 Yellow Jacket 19.2:1 (312 RPM).

| URDF link | Name | Solids | Triangles | Mass (kg) |
|---|---|---|---|---|
| unitycomp_0 | base | 10 | 944 | 8.55 |
| unitycomp_1 | arm | 2 | 224 | 0.24 |
| unitycomp_2 | frontleft (wheel: drawn by the game) | 11 | - | 0.80 |
| unitycomp_3 | frontright (wheel: drawn by the game) | 11 | - | 0.80 |
| unitycomp_4 | backleft (wheel: drawn by the game) | 11 | - | 0.80 |
| unitycomp_5 | backright (wheel: drawn by the game) | 11 | - | 0.80 |

## Joints
| Joint | Type | Parent → child | Pivot (robot axes) | Axis | Free range | Limits written |
|---|---|---|---|---|---|---|
| arm_joint | revolute | base → arm | (-140, 10, 232) mm | 0 -1 0 | -23° … 57° | -23° … 57° |

## Motor test: one motor at a time
| Motor | Power | Robot moves | vx (m/s) | vy (m/s) | turn (°/s) |
|---|---|---|---|---|---|
| frontleft | +1 | forward + right + turning right | 0.44 | -0.44 | -66 |
| frontright | +1 | forward + left + turning left | 0.44 | 0.44 | 66 |
| backleft | +1 | forward + left + turning right | 0.44 | 0.44 | -66 |
| backright | +1 | forward + right + turning left | 0.44 | -0.44 | 66 |

## Gamepad test (simulated)
Stick to wheel power: frontleft = y + x + r, frontright = y − x − r, backleft = y − x + r, backright = y + x − r (x = left stick right, y = left stick up, r = right stick right). Robot motion is worked out from the wheel positions and roller angles. vx > 0 is forward, vy > 0 is left, turn > 0 is to the left.

| Input | x / y / r | Powers FL FR BL BR | Robot moves | vx (m/s) | vy (m/s) | turn (°/s) | Result |
|---|---|---|---|---|---|---|---|
| Left stick up | 0.0 / 1.0 / 0.0 | 1.00 1.00 1.00 1.00 | forward | 1.77 | 0.00 | 0 | PASS |
| Left stick down | 0.0 / -1.0 / 0.0 | -1.00 -1.00 -1.00 -1.00 | backward | -1.77 | 0.00 | 0 | PASS |
| Left stick right | 1.0 / 0.0 / 0.0 | 1.00 -1.00 -1.00 1.00 | right | 0.00 | -1.77 | 0 | PASS |
| Left stick left | -1.0 / 0.0 / 0.0 | -1.00 1.00 1.00 -1.00 | left | 0.00 | 1.77 | 0 | PASS |
| Right stick right | 0.0 / 0.0 / 1.0 | 1.00 -1.00 1.00 -1.00 | turning right | 0.00 | 0.00 | -263 | PASS |
| Right stick left | 0.0 / 0.0 / -1.0 | -1.00 1.00 -1.00 1.00 | turning left | 0.00 | 0.00 | 263 | PASS |
| Left stick up-right | 0.7 / 0.7 / 0.0 | 1.40 0.00 0.00 1.40 | forward + right | 0.88 | -0.88 | 0 | PASS | power over 1 is clipped by the motor
| Up + right stick right | 0.0 / 0.6 / 0.4 | 1.00 0.20 1.00 0.20 | forward + turning right | 1.06 | 0.00 | -105 | PASS |
| Sticks released | 0.0 / 0.0 / 0.0 | 0.00 0.00 0.00 0.00 | stays still | 0.00 | 0.00 | 0 | PASS |

## Picking up and shooting
The game does both with invisible boxes (`<collider>` tags in the URDF). While motor 4 runs, a game piece that touches the intake box is held; while motor 5 runs, held pieces are pushed out of the shooter box along its forward axis. The shot is worked out with the game's own gravity, drag and time step to drop into the raised bin.

| Box | Side | Size / shot | Run by |
|---|---|---|---|
| Intake | front | 510 × 200 × 210 mm | motor 4 "intake" (R / F keys) |
| Shooter | back | 5.37 m/s at 70.2° from 372 mm, aimed for 1.03 m | motor 5 "shooter" (V / C keys) |

## All tests
| Result | Area | Test | Detail |
|---|---|---|---|
| PASS | Structure | Link names are unique | unitycomp_0, unitycomp_1, unitycomp_2, unitycomp_3, unitycomp_4, unitycomp_5 |
| PASS | Structure | Every link hangs from the base through joints | 6 links, 5 joints |
| PASS | Structure | Every link has a mesh | 1,168 triangles in total |
| PASS | Structure | Nothing hangs below the wheels | lowest point of the frame is 36.1 mm above the floor |
| PASS | Joints | arm_joint (revolute, base → arm): pivot point | pivot (-140, 10, 232) mm: 4.1 mm from the moving part, 0.6 mm from base |
| PASS | Joints | arm_joint (revolute, base → arm): moves freely | free from -23° to 57° before it hits another part (5224 points checked, 0 touching at the start) |
| PASS | Joints | arm_joint (revolute, base → arm): limits | limits -23° to 57° |
| PASS | Wheels | Four drive wheels | frontleft (150, 235, 54) mm, frontright (150, -235, 54) mm, backleft (-150, 235, 54) mm, backright (-150, -235, 54) mm |
| PASS | Wheels | Named for the game's gamepad drive | the game drives frontleft, frontright, backleft and backright; this robot has frontleft, frontright, backleft, backright |
| PASS | Wheels | Same size | radius 54.1 mm / 54.1 mm / 54.1 mm / 54.1 mm |
| PASS | Wheels | All four touch the floor | level within 2 mm |
| PASS | Wheels | Axles line up across the robot | every axle points left-right |
| PASS | Wheels | Wheels form a rectangle | wheelbase 300 mm, track 470 mm |
| PASS | Wheels | Mecanum wheels | rollers: frontleft left, frontright right, backleft right, backright left |
| PASS | Wheels | Rollers in an X pattern (seen from above) | front-left and back-right rollers run one way, front-right and back-left the other: strafing works |
| PASS | Motors | frontleft has a motor | goBILDA_5203_Motor_FL: direct (motor shaft on the wheel axle) |
| PASS | Motors | frontright has a motor | goBILDA_5203_Motor_FR: direct (motor shaft on the wheel axle) |
| PASS | Motors | backleft has a motor | goBILDA_5203_Motor_BL: direct (motor shaft on the wheel axle) |
| PASS | Motors | backright has a motor | goBILDA_5203_Motor_BR: direct (motor shaft on the wheel axle) |
| PASS | Motors | Motor model | goBILDA 5203 Yellow Jacket 19.2:1 (312 RPM): 312 rpm free speed, 2.38 N·m stall, 537.7 ticks/rev → top speed about 1.77 m/s |
| PASS | Motors | frontleft motor turns its wheel | power on this motor alone moves the robot forward + right + turning right |
| PASS | Motors | frontright motor turns its wheel | power on this motor alone moves the robot forward + left + turning left |
| PASS | Motors | backleft motor turns its wheel | power on this motor alone moves the robot forward + left + turning right |
| PASS | Motors | backright motor turns its wheel | power on this motor alone moves the robot forward + right + turning left |
| PASS | Gamepad | Left stick up → forward | robot moves forward (vx 1.77 m/s, vy 0.00 m/s, turn 0°/s) |
| PASS | Gamepad | Left stick down → backward | robot moves backward (vx -1.77 m/s, vy 0.00 m/s, turn 0°/s) |
| PASS | Gamepad | Left stick right → sideways (right) | robot moves right (vx 0.00 m/s, vy -1.77 m/s, turn 0°/s) |
| PASS | Gamepad | Left stick left → sideways (left) | robot moves left (vx 0.00 m/s, vy 1.77 m/s, turn 0°/s) |
| PASS | Gamepad | Right stick right → turn right | robot moves turning right (vx 0.00 m/s, vy 0.00 m/s, turn -263°/s) |
| PASS | Gamepad | Right stick left → turn left | robot moves turning left (vx 0.00 m/s, vy 0.00 m/s, turn 263°/s) |
| PASS | Gamepad | Left stick up-right → diagonal | robot moves forward + right (vx 0.88 m/s, vy -0.88 m/s, turn 0°/s) |
| PASS | Gamepad | Up + right stick right → arc | robot moves forward + turning right (vx 1.06 m/s, vy 0.00 m/s, turn -105°/s) |
| PASS | Gamepad | Sticks released → stop | robot moves stays still (vx 0.00 m/s, vy 0.00 m/s, turn 0°/s) |
| PASS | Pick up / shoot | Intake box covers the front | 510 × 200 × 210 mm (left-right × up × front-back): the whole front side, from the floor to 200 mm, reaching 130 mm past the robot; holds 4 pieces while motor 4 (intake) runs |
| PASS | Pick up / shoot | Shooter box is above the robot | launch point 372 mm up, the robot is 312 mm tall, so pieces can't hit it on the way out |
| PASS | Pick up / shoot | Shooter points back | shot leaves at 70.2° up, towards the robot's back |
| PASS | Pick up / shoot | Shot lands in the raised bin from 1.03 m (medium) | 5.37 m/s at 70.2°: enters the bin opening 20 cm up its 36 cm face; also scores from 10 cm nearer and further |
| PASS | Website | Folder check (same as configpage.html) | Ready: 4 wheels, 0.1 MB |

## Notes
- Robot axes: up is the CAD's +Z axis and forward is +Y. If the robot drives backwards in the game, change forwardAxis to the opposite sign.
- Intake: 1 part(s) named like an intake sit at the robot's front, so it picks up there.
- Shooter: 2 part(s) named like a shooter; it shoots to the back.
