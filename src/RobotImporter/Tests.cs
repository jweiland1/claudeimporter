namespace RobotImporter;

public enum Verdict { Pass, Warn, Fail }

public sealed record TestResult(string Area, string Name, Verdict Verdict, string Detail);

/// <summary>Checks the built robot: every joint, the four drive wheels and their motors, and the game's gamepad drive.</summary>
public sealed class RobotTests
{
    readonly Builder b;
    readonly RobotConfig cfg;
    public readonly List<TestResult> Results = new();
    public readonly List<string> GamepadTable = new();
    public readonly List<string> MotorTable = new();
    public readonly List<string> JointTable = new();

    public RobotTests(Builder b, RobotConfig cfg) { this.b = b; this.cfg = cfg; }

    void Add(string area, string name, Verdict v, string detail) => Results.Add(new(area, name, v, detail));

    public void RunAll()
    {
        TestStructure();
        TestJoints();
        TestDrive();
        TestMechanisms();
    }

    // ------------------------------------------------------------------ picking up and shooting

    public readonly List<string> MechanismTable = new();

    void TestMechanisms()
    {
        if (b.Mech == null) b.Urdf();
        var m = b.Mech!;
        foreach (var pr in m.Problems) Add("Pick up / shoot", "Config", Verdict.Fail, pr);
        if (m.Intake == null)
        {
            Add("Pick up / shoot", "Intake", Verdict.Warn, "mechanisms.pickup is none: the robot can't pick up or shoot game pieces.");
            return;
        }
        var lo = m.Intake.Centre - m.Intake.Size / 2; var hi = m.Intake.Centre + m.Intake.Size / 2;
        string side = m.Pickup;
        // along the whole side, from the floor up, and past the robot's edge
        bool across = side is "front" or "back"
            ? lo.X <= m.Lo.X + 0.5 && hi.X >= m.Hi.X - 0.5
            : lo.Z <= m.Lo.Z + 0.5 && hi.Z >= m.Hi.Z - 0.5;
        double past = side switch { "front" => hi.Z - m.Hi.Z, "back" => m.Lo.Z - lo.Z, "left" => hi.X - m.Hi.X, _ => m.Lo.X - lo.X };
        bool floor = Math.Abs(lo.Y) < 0.5 && hi.Y >= 100;
        Add("Pick up / shoot", $"Intake box covers the {side}", across && floor && past >= 100 ? Verdict.Pass : Verdict.Fail,
            $"{m.Intake.Size.X:0} × {m.Intake.Size.Y:0} × {m.Intake.Size.Z:0} mm (left-right × up × front-back): the whole {side} side, from the floor to {hi.Y:0} mm, reaching {past:0} mm past the robot; holds {cfg.Mechanisms.Holds} pieces while motor 4 (intake) runs");
        MechanismTable.Add($"| Intake | {side} | {m.Intake.Size.X:0} × {m.Intake.Size.Y:0} × {m.Intake.Size.Z:0} mm | motor 4 \"intake\" (R / F keys) |");
        if (cfg.Mechanisms.Holds < 1 || cfg.Mechanisms.Holds > 4)
            Add("Pick up / shoot", "Pieces held", Verdict.Warn, $"holds is {cfg.Mechanisms.Holds}; the built-in robots hold 4 and the game can preload at most 4");

        if (m.Shooter == null)
        {
            Add("Pick up / shoot", "Shooter", Verdict.Pass, "no shooter (mechanisms.shoot is none): the robot picks up and carries pieces");
            return;
        }
        bool above = m.Shooter.Centre.Y > m.Hi.Y;
        Add("Pick up / shoot", "Shooter box is above the robot", above ? Verdict.Pass : Verdict.Fail,
            $"launch point {m.Shooter.Centre.Y:0} mm up, the robot is {m.Hi.Y:0} mm tall, so pieces can't hit it on the way out");
        // the box's forward axis must point where the config says, tilted up by the shot angle
        var fwd = Mechanisms.Forward(m.Shooter.Rotation);
        if (m.Shoot == Mechanisms.Turret)
        {
            Add("Pick up / shoot", "Turret aim", fwd.Y < -0.999 && m.ShotPush < 0 ? Verdict.Pass : Verdict.Fail,
                $"box points down with a backward push of {m.ShotPush:0.00000}: the game turns that into a shot at the closer of the team's two bins");
        }
        else
        {
            var want = m.Shoot switch { "front" => new Vec3(0, 0, -1), "back" => new Vec3(0, 0, 1), "left" => new Vec3(1, 0, 0), _ => new Vec3(-1, 0, 0) };
            double flat = Math.Sqrt(fwd.X * fwd.X + fwd.Z * fwd.Z);
            double dir = (fwd.X * want.X + fwd.Z * want.Z) / Math.Max(1e-9, flat);
            double tilt = Math.Atan2(fwd.Y, flat) * 180 / Math.PI;
            Add("Pick up / shoot", $"Shooter points {m.Shoot}", dir > 0.999 && Math.Abs(tilt - m.ShotAngle) < 0.5 ? Verdict.Pass : Verdict.Fail,
                $"shot leaves at {tilt:0.0}° up, towards the robot's {m.Shoot}");
        }
        // fly the ball with the game's own gravity, drag and tick, from the chosen distance and 10 cm nearer or further
        double d = Mechanisms.Distances[m.Distance];
        var misses = new List<string>(); string first = "";
        foreach (var off in new[] { -0.1, 0, 0.1 })
        {
            bool ok = Mechanisms.Scores(d + off, m.LaunchHeightM, m.ShotSpeed, m.ShotAngle, out var why);
            if (off == 0) first = why;
            if (!ok) misses.Add($"{(d + off):0.00} m: {why}");
        }
        Add("Pick up / shoot", $"Shot lands in the raised bin from {d:0.00} m ({m.Distance})", misses.Count == 0 ? Verdict.Pass : Verdict.Fail,
            misses.Count == 0 ? $"{m.ShotSpeed:0.00} m/s at {m.ShotAngle:0.0}°: {first}; also scores from 10 cm nearer and further" : string.Join("; ", misses));
        MechanismTable.Add($"| Shooter | {(m.Shoot == Mechanisms.Turret ? "turret (closer bin)" : m.Shoot)} | {m.ShotSpeed:0.00} m/s at {m.ShotAngle:0.0}° from {m.LaunchHeightM * 1000:0} mm, aimed for {d:0.00} m | motor 5 \"shooter\" (V / C keys) |");
    }

    // ------------------------------------------------------------------ structure

    void TestStructure()
    {
        var names = b.Links.Select(l => l.UrdfName).ToList();
        Add("Structure", "Link names are unique", names.Distinct().Count() == names.Count ? Verdict.Pass : Verdict.Fail, string.Join(", ", names));
        var orphan = b.Links.Skip(1).Where(l => !b.Joints.Any(j => j.Child == l)).ToList();
        Add("Structure", "Every link hangs from the base through joints", orphan.Count == 0 ? Verdict.Pass : Verdict.Fail,
            orphan.Count == 0 ? $"{b.Links.Count} links, {b.Joints.Count} joints" : "Not connected: " + string.Join(", ", orphan.Select(o => o.Name)));
        var empty = b.Links.Where(l => !l.IsWheel && l.Mesh.Triangles == 0).ToList();
        Add("Structure", "Every link has a mesh", empty.Count == 0 ? Verdict.Pass : Verdict.Fail,
            empty.Count == 0 ? $"{b.Links.Where(l => !l.IsWheel).Sum(l => l.Mesh.Triangles):N0} triangles in total" : "Empty: " + string.Join(", ", empty.Select(e => e.Name)));
        var basePart = b.Links[0];
        if (basePart.Mesh.Triangles > 0 && cfg.Drive.Wheels.Count > 0)
        {
            double low = basePart.Mesh.V.Min(v => v.Z);
            Add("Structure", "Nothing hangs below the wheels", low > -2 ? Verdict.Pass : Verdict.Warn,
                low > -2 ? $"lowest point of the frame is {low:0.#} mm above the floor" : $"part of the frame is {-low:0.#} mm below the bottom of the wheels; it will drag on the field");
        }
    }

    // ------------------------------------------------------------------ joints

    void TestJoints()
    {
        var mech = b.Joints.Where(j => j.Wheel == null).ToList();
        if (mech.Count == 0)
        {
            Add("Joints", "Moving parts", Verdict.Warn, "No joints besides the wheels were found or enabled. If the robot has an arm or slide, describe it in \"joints\" in the config.");
            return;
        }
        foreach (var j in mech)
        {
            string n = $"{j.Name} ({j.Type}, {j.Parent.Name} → {j.Child.Name})";
            // 1. The pivot point is on the moving part and next to the part it is attached to
            var childPts = Sample(j.Child.Mesh, 6000);
            double toChild = childPts.Count == 0 ? double.MaxValue : childPts.Min(p => j.Type == "prismatic" ? (p - j.Pivot).Length : p.DistanceToLine(j.Pivot, j.Axis));
            double toParent = j.Parent.Mesh.Triangles == 0 ? 0 : Sample(j.Parent.Mesh, 20000).Min(p => (p - j.Pivot).Length);
            Add("Joints", $"{n}: pivot point", toChild < 15 && toParent < 40 ? Verdict.Pass : Verdict.Fail,
                $"pivot {Mm(j.Pivot)}: {toChild:0.#} mm from the moving part, {toParent:0.#} mm from {j.Parent.Name}" +
                (toChild < 15 && toParent < 40 ? "" : ". The pivot is not where the parts meet: fix pivotMm/axis in the config."));

            // 2. Sweep the joint and find where it hits something
            var (lo, hi, baseline, samples) = Sweep(j, childPts);
            bool prism = j.Type == "prismatic";
            string U(double v) => prism ? $"{v:0} mm" : $"{Num.Deg(v):0}°";
            if (j.Lower == null || j.Upper == null)
            {
                j.Lower ??= lo; j.Upper ??= hi;
                if (j.Type == "revolute" && j.Upper - j.Lower < Num.Rad(1)) { j.Lower = -Math.PI / 2; j.Upper = Math.PI / 2; }
                if (j.Config != null) { j.Config.Lower = Math.Round(prism ? j.Lower.Value : Num.Deg(j.Lower.Value), 1); j.Config.Upper = Math.Round(prism ? j.Upper.Value : Num.Deg(j.Upper.Value), 1); }
            }
            double range = hi - lo;
            var verdict = range > (prism ? 5 : Num.Rad(10)) ? Verdict.Pass : Verdict.Fail;
            Add("Joints", $"{n}: moves freely", verdict,
                verdict == Verdict.Pass ? $"free from {U(lo)} to {U(hi)} before it hits another part ({samples} points checked, {baseline} touching at the start)"
                                        : $"it can only move {U(lo)} to {U(hi)}: the moving part overlaps another part. Check which parts belong to {j.Child.Name}.");
            double tol = prism ? 2 : Num.Rad(1);
            bool inside = j.Type == "continuous" || (j.Lower >= lo - tol && j.Upper <= hi + tol);
            Add("Joints", $"{n}: limits", inside ? Verdict.Pass : Verdict.Warn,
                $"limits {U(j.Lower ?? 0)} to {U(j.Upper ?? 0)}" + (inside ? "" : $"; the parts collide beyond {U(lo)}…{U(hi)}"));
            JointTable.Add($"| {j.Name} | {j.Type} | {j.Parent.Name} → {j.Child.Name} | {Mm(j.Pivot)} | {Num.V3(j.Axis, 3)} | {U(lo)} … {U(hi)} | {U(j.Lower ?? 0)} … {U(j.Upper ?? 0)} |");
        }
    }

    /// <summary>Points spread over the mesh surface (not just its corners), at most max of them.</summary>
    static List<Vec3> Sample(Mesh m, int max)
    {
        var pts = m.V.Distinct().ToList();
        double area = 0;
        for (int i = 0; i < m.V.Count; i += 3) area += (m.V[i + 1] - m.V[i]).Cross(m.V[i + 2] - m.V[i]).Length / 2;
        if (area > 0)
        {
            double perPoint = area / Math.Max(1, max - Math.Min(pts.Count, max / 2));
            var rng = new Random(12345);
            double carry = 0;
            for (int i = 0; i < m.V.Count; i += 3)
            {
                Vec3 a = m.V[i], b = m.V[i + 1], c = m.V[i + 2];
                carry += (b - a).Cross(c - a).Length / 2 / perPoint;
                while (carry >= 1)
                {
                    carry -= 1;
                    double u = rng.NextDouble(), v = rng.NextDouble();
                    if (u + v > 1) { u = 1 - u; v = 1 - v; }
                    pts.Add(a + (b - a) * u + (c - a) * v);
                }
            }
        }
        if (pts.Count <= max) return pts;
        var step = (double)pts.Count / max;
        return Enumerable.Range(0, max).Select(i => pts[(int)(i * step)]).ToList();
    }

    /// <summary>Moves the child through its range in small steps and returns how far it can go each way without passing through other parts.</summary>
    (double lo, double hi, int baseline, int samples) Sweep(BuiltJoint j, List<Vec3> childPts)
    {
        bool prism = j.Type == "prismatic";
        var moving = Descendants(j.Child);
        var grid = new VoxelGrid(3);
        foreach (var l in b.Links.Where(l => !moving.Contains(l) && !l.IsWheel)) grid.AddMesh(l.Mesh);
        // touching right at the shaft or slide rail is expected: ignore points within the bearing zone
        double zone = j.PivotRadius + 12;
        var pts = prism ? childPts : childPts.Where(p => p.DistanceToLine(j.Pivot, j.Axis) > zone).ToList();
        if (pts.Count == 0) return (prism ? 0 : -Math.PI, prism ? 500 : Math.PI, 0, 0);
        int Hits(double q) => pts.Count(p => grid.Hit(prism ? p + j.Axis * q : j.Pivot + (p - j.Pivot).RotateAbout(j.Axis, q)));
        int baseline = Hits(0);
        int allowed = baseline + Math.Max(3, pts.Count / 200);
        // small enough steps that no point jumps over a 3 mm cell between two checks
        double reachMm = prism ? 1 : Math.Max(1, pts.Max(p => p.DistanceToLine(j.Pivot, j.Axis)));
        double step = prism ? 1.5 : Math.Min(Num.Rad(1), 1.5 / reachMm), max = prism ? 1500 : Math.PI;
        double Go(int dir)
        {
            double q = 0;
            while (Math.Abs(q) + step <= max + 1e-9)
            {
                if (Hits(q + dir * step) > allowed) return q;
                q += dir * step;
            }
            return q;
        }
        return (Go(-1), Go(1), baseline, pts.Count);
    }

    HashSet<BuiltLink> Descendants(BuiltLink l)
    {
        var set = new HashSet<BuiltLink> { l };
        bool grew = true;
        while (grew) { grew = false; foreach (var j in b.Joints) if (set.Contains(j.Parent) && set.Add(j.Child)) grew = true; }
        return set;
    }

    // ------------------------------------------------------------------ drive

    sealed record WheelModel(string Pos, Vec3 P, Vec3 Roller, double R);

    void TestDrive()
    {
        var wheels = b.Joints.Where(j => j.Wheel != null).ToList();
        Add("Wheels", "Four drive wheels", wheels.Count == 4 ? Verdict.Pass : Verdict.Fail,
            wheels.Count == 4 ? string.Join(", ", wheels.Select(w => $"{w.Name} {Mm(w.Pivot)}")) : $"found {wheels.Count}. Add the missing wheels to drive.wheels in the config.");
        if (wheels.Count == 0) return;
        var pos = wheels.Select(w => w.Name).ToHashSet();
        var expected = new[] { "frontleft", "frontright", "backleft", "backright" };
        Add("Wheels", "Named for the game's gamepad drive", expected.All(pos.Contains) ? Verdict.Pass : Verdict.Fail,
            "the game drives frontleft, frontright, backleft and backright; this robot has " + string.Join(", ", pos));
        foreach (var w in wheels)
        {
            var r = w.Pivot.Y >= 0 ? "left" : "right"; var f = w.Pivot.X >= 0 ? "front" : "back";
            if (f + r != w.Name) Add("Wheels", $"{w.Name} is where its name says", Verdict.Fail, $"it sits at the {f}-{r} of the robot");
        }
        var radii = wheels.Select(w => w.Wheel!.RadiusMm).ToList();
        Add("Wheels", "Same size", radii.Max() - radii.Min() < 0.03 * radii.Max() ? Verdict.Pass : Verdict.Fail,
            "radius " + string.Join(" / ", radii.Select(r => $"{r:0.#} mm")));
        var bottoms = wheels.Select(w => w.Pivot.Z - w.Wheel!.RadiusMm).ToList();
        Add("Wheels", "All four touch the floor", bottoms.Max() - bottoms.Min() < 2 ? Verdict.Pass : Verdict.Fail,
            bottoms.Max() - bottoms.Min() < 2 ? "level within 2 mm" : $"one wheel is {bottoms.Max() - bottoms.Min():0.#} mm higher: the robot would rock");
        var axles = wheels.Select(w => w.Axis).ToList();
        Add("Wheels", "Axles line up across the robot", axles.All(a => Math.Abs(a.Y) > 0.999) ? Verdict.Pass : Verdict.Fail,
            axles.All(a => Math.Abs(a.Y) > 0.999) ? "every axle points left-right" : "an axle is not left-right: check upAxis/forwardAxis");
        if (wheels.Count == 4 && expected.All(pos.Contains))
        {
            Vec3 P(string n) => wheels.First(w => w.Name == n).Pivot;
            double sym = Math.Max(Math.Abs(P("frontleft").X - P("frontright").X), Math.Abs(P("backleft").X - P("backright").X));
            double track = Math.Max(Math.Abs(P("frontleft").Y + P("frontright").Y), Math.Abs(P("backleft").Y + P("backright").Y));
            Add("Wheels", "Wheels form a rectangle", sym < 5 && track < 5 ? Verdict.Pass : Verdict.Warn,
                $"wheelbase {P("frontleft").X - P("backleft").X:0} mm, track {P("frontleft").Y - P("frontright").Y:0} mm" + (sym < 5 && track < 5 ? "" : " (not symmetric: the robot will drift a little when strafing)"));
        }
        bool mecanum = wheels.All(w => w.Wheel!.Mecanum);
        Add("Wheels", "Mecanum wheels", mecanum ? Verdict.Pass : Verdict.Warn, mecanum
            ? "rollers: " + string.Join(", ", wheels.Select(w => $"{w.Name} {w.Wheel!.RollerHand}"))
            : "not all wheels look like mecanum wheels; the gamepad test assumes they are. Set mecanum: true in the config if they are.");
        var hands = wheels.ToDictionary(w => w.Name, w => w.Wheel!.RollerHand);
        if (hands.Values.All(h => h is "left" or "right") && expected.All(hands.ContainsKey))
        {
            bool x = hands["frontleft"] == "left" && hands["backright"] == "left" && hands["frontright"] == "right" && hands["backleft"] == "right";
            Add("Wheels", "Rollers in an X pattern (seen from above)", x ? Verdict.Pass : Verdict.Fail,
                x ? "front-left and back-right rollers run one way, front-right and back-left the other: strafing works"
                  : "the rollers are not in an X pattern (" + string.Join(", ", expected.Select(e => $"{e} {hands[e]}")) + "). Swap the left and right wheels in CAD, or strafing and turning will fight each other.");
        }
        else Add("Wheels", "Rollers in an X pattern (seen from above)", Verdict.Warn, "roller direction could not be read from the CAD; the tests assume the usual X pattern");

        TestMotors(wheels);
        if (wheels.Count == 4 && expected.All(pos.Contains)) TestGamepad(wheels);
    }

    void TestMotors(List<BuiltJoint> wheels)
    {
        var m = cfg.Drive.Motor;
        foreach (var w in wheels)
        {
            var wc = w.Wheel!;
            bool has = wc.MotorGroup != "";
            Add("Motors", $"{w.Name} has a motor", has ? Verdict.Pass : Verdict.Fail,
                has ? $"{wc.MotorGroup.Split('/').Last()}: {wc.MotorCoupling}" : "no motor was found next to this wheel. Set motorGroup in the config to the motor's assembly path.");
        }
        var groups = wheels.Select(w => w.Wheel!.MotorGroup).Where(g => g != "").ToList();
        if (groups.Count != groups.Distinct().Count()) Add("Motors", "One motor per wheel", Verdict.Fail, "two wheels use the same motor");
        double speed = m.FreeSpeedRpm / 60 * 2 * Math.PI * wheels.Average(w => w.Wheel!.RadiusMm) / 1000;
        Add("Motors", "Motor model", Verdict.Pass, $"{m.Model}: {m.FreeSpeedRpm} rpm free speed, {m.StallTorqueNm} N·m stall, {m.EncoderTicksPerRev} ticks/rev → top speed about {speed:0.00} m/s");

        // Spin each motor alone and see which way the robot goes
        var model = Model(wheels);
        double rate = m.FreeSpeedRpm / 60 * 2 * Math.PI;
        foreach (var w in wheels)
        {
            var speeds = wheels.Select(o => o == w ? rate : 0.0).ToArray();
            var t = Twist(model, speeds);
            MotorTable.Add($"| {w.Name} | +1 | {Dir(t)} | {t.vx:0.00} | {t.vy:0.00} | {Num.Deg(t.wz):0} |");
            bool moves = Math.Abs(t.vx) > 0.02;
            bool diagonal = !wheels.All(x => x.Wheel!.Mecanum) || Math.Abs(t.vy) > 0.02;
            Add("Motors", $"{w.Name} motor turns its wheel", moves && diagonal ? Verdict.Pass : Verdict.Fail,
                $"power on this motor alone moves the robot {Dir(t)}");
        }
    }

    // Standard mecanum mixing: left stick = move (y forward, x right), right stick x = turn right.
    // The game does its own mixing; in the live game W/S, A/D and Q/E (and the sticks) map to these moves.
    static (double fl, double fr, double bl, double br) GameMix(double x, double y, double r) =>
        (y + x + r, y - x - r, y - x + r, y + x - r);

    void TestGamepad(List<BuiltJoint> wheels)
    {
        var model = Model(wheels);
        double rate = cfg.Drive.Motor.FreeSpeedRpm / 60 * 2 * Math.PI; // rad/s at full power
        var cases = new (string name, double x, double y, double r, string expect)[]
        {
            ("Left stick up", 0, 1, 0, "forward"),
            ("Left stick down", 0, -1, 0, "backward"),
            ("Left stick right", 1, 0, 0, "sideways (right)"),
            ("Left stick left", -1, 0, 0, "sideways (left)"),
            ("Right stick right", 0, 0, 1, "turn right"),
            ("Right stick left", 0, 0, -1, "turn left"),
            ("Left stick up-right", 0.7, 0.7, 0, "diagonal"),
            ("Up + right stick right", 0, 0.6, 0.4, "arc"),
            ("Sticks released", 0, 0, 0, "stop"),
        };
        double fwd = Twist(model, Speeds(GameMix(0, 1, 0), wheels, rate)).vx;
        foreach (var c in cases)
        {
            var mix = GameMix(c.x, c.y, c.r);
            // the game does not scale powers down; a real motor tops out at full power
            double peak = new[] { mix.fl, mix.fr, mix.bl, mix.br }.Max(Math.Abs);
            var t = Twist(model, Speeds(mix, wheels, rate));
            double v = Math.Sqrt(t.vx * t.vx + t.vy * t.vy);
            double reach = wheels.Max(w => Math.Sqrt(w.Pivot.X * w.Pivot.X + w.Pivot.Y * w.Pivot.Y)) / 1000;
            double spin = Math.Abs(t.wz) * reach; // m/s at the corners
            bool ok = c.expect switch
            {
                "forward" => t.vx > 0.05 && Math.Abs(t.vy) < 0.05 * Math.Abs(t.vx) && spin < 0.05 * Math.Abs(t.vx),
                "backward" => t.vx < -0.05 && Math.Abs(t.vy) < 0.05 * Math.Abs(t.vx) && spin < 0.05 * Math.Abs(t.vx),
                "sideways (right)" or "sideways (left)" => Math.Abs(t.vy) > 0.3 * Math.Abs(fwd) && Math.Abs(t.vx) < 0.05 * Math.Abs(t.vy) && spin < 0.05 * Math.Abs(t.vy),
                "turn right" or "turn left" => Math.Abs(t.wz) > 0.1 && v < 0.05 * spin,
                "diagonal" => t.vx > 0.05 && Math.Abs(t.vy) > 0.05 && spin < 0.1 * v,
                "arc" => t.vx > 0.05 && Math.Abs(t.wz) > 0.05,
                "stop" => v < 1e-9 && Math.Abs(t.wz) < 1e-9,
                _ => false,
            };
            // stick right must go right (vy < 0), right stick right must turn right (clockwise, wz < 0)
            if (c.expect.StartsWith("sideways") && ok && Math.Sign(t.vy) != -Math.Sign(c.x)) ok = false;
            if (c.expect.StartsWith("turn") && ok && Math.Sign(t.wz) != -Math.Sign(c.r)) ok = false;
            if (c.expect == "diagonal" && ok && t.vy > 0) ok = false;
            GamepadTable.Add($"| {c.name} | {c.x:0.0} / {c.y:0.0} / {c.r:0.0} | {mix.fl:0.00} {mix.fr:0.00} {mix.bl:0.00} {mix.br:0.00} | {Dir(t)} | {t.vx:0.00} | {t.vy:0.00} | {Num.Deg(t.wz):0} | {(ok ? "PASS" : "FAIL")} |"
                + (peak > 1 ? " power over 1 is clipped by the motor" : ""));
            Add("Gamepad", $"{c.name} → {c.expect}", ok ? Verdict.Pass : Verdict.Fail, $"robot moves {Dir(t)} (vx {t.vx:0.00} m/s, vy {t.vy:0.00} m/s, turn {Num.Deg(t.wz):0}°/s)");
        }
    }

    static double[] Speeds((double fl, double fr, double bl, double br) mix, List<BuiltJoint> wheels, double rate)
    {
        double Clip(double v) => Math.Clamp(v, -1, 1) * rate;
        return wheels.Select(w => w.Name switch
        {
            "frontleft" => Clip(mix.fl), "frontright" => Clip(mix.fr), "backleft" => Clip(mix.bl), _ => Clip(mix.br),
        }).ToArray();
    }

    List<WheelModel> Model(List<BuiltJoint> wheels) => wheels.Select(w =>
    {
        var wc = w.Wheel!;
        Vec3 e; // axis of the roller touching the floor, seen from above
        if (!wc.Mecanum) e = new Vec3(0, 1, 0); // plain wheel: no sideways slip
        else
        {
            var hand = wc.RollerHand;
            if (hand is not ("left" or "right")) hand = w.Name is "frontleft" or "backright" ? "left" : "right"; // usual X pattern
            e = hand == "left" ? new Vec3(1, 1, 0).Normalized() : new Vec3(1, -1, 0).Normalized();
        }
        return new WheelModel(w.Name, w.Pivot / 1000, e, wc.RadiusMm / 1000);
    }).ToList();

    /// <summary>
    /// Robot motion from wheel speeds (rad/s). Each wheel only pushes across its floor roller:
    /// (wheel rim speed · forward) · n = (v + ω × p) · n, with n perpendicular to the roller. Solved by least squares.
    /// </summary>
    static (double vx, double vy, double wz) Twist(List<WheelModel> wheels, double[] omega)
    {
        int n = wheels.Count;
        var A = new double[n, 3]; var bb = new double[n];
        for (int i = 0; i < n; i++)
        {
            var w = wheels[i];
            var nrm = new Vec3(-w.Roller.Y, w.Roller.X, 0); // perpendicular to the roller
            double dn = nrm.X;                             // wheel pushes along +x
            A[i, 0] = nrm.X; A[i, 1] = nrm.Y; A[i, 2] = w.P.X * nrm.Y - w.P.Y * nrm.X;
            bb[i] = omega[i] * w.R * dn;
        }
        // normal equations 3x3
        var M = new double[3, 3]; var r = new double[3];
        for (int i = 0; i < n; i++)
            for (int a = 0; a < 3; a++) { r[a] += A[i, a] * bb[i]; for (int c = 0; c < 3; c++) M[a, c] += A[i, a] * A[i, c]; }
        var x = Solve3(M, r);
        return (x[0], x[1], x[2]);
    }

    static double[] Solve3(double[,] M, double[] r)
    {
        double D(double[,] m) => m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        double det = D(M);
        if (Math.Abs(det) < 1e-14) return new double[3];
        var res = new double[3];
        for (int k = 0; k < 3; k++)
        {
            var c = (double[,])M.Clone();
            for (int i = 0; i < 3; i++) c[i, k] = r[i];
            res[k] = D(c) / det;
        }
        return res;
    }

    static string Dir((double vx, double vy, double wz) t)
    {
        var parts = new List<string>();
        double v = Math.Sqrt(t.vx * t.vx + t.vy * t.vy);
        if (Math.Abs(t.vx) > 0.02 && Math.Abs(t.vx) > 0.2 * v) parts.Add(t.vx > 0 ? "forward" : "backward");
        if (Math.Abs(t.vy) > 0.02 && Math.Abs(t.vy) > 0.2 * v) parts.Add(t.vy > 0 ? "left" : "right");
        if (Math.Abs(t.wz) > 0.1) parts.Add(t.wz > 0 ? "turning left" : "turning right");
        return parts.Count == 0 ? "stays still" : string.Join(" + ", parts);
    }

    static string Mm(Vec3 v) => $"({v.X:0}, {v.Y:0}, {v.Z:0}) mm";
}
