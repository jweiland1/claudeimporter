using System.Text.RegularExpressions;

namespace RobotImporter;

/// <summary>The robot's own axes, found from the wheels: X forward, Y left, Z up (the URDF convention), origin on the floor between the wheels.</summary>
public sealed class RobotFrame
{
    public Vec3 Forward = Vec3.UnitY, Left = -Vec3.UnitX, Up = Vec3.UnitZ, Origin = Vec3.Zero; // CAD mm
    public Vec3 ToRobot(Vec3 cad) { var d = cad - Origin; return new(d.Dot(Forward), d.Dot(Left), d.Dot(Up)); }
    public Vec3 DirToRobot(Vec3 cad) => new(cad.Dot(Forward), cad.Dot(Left), cad.Dot(Up));
}

/// <summary>Finds wheels, motors, the robot's axes and likely joints in the extracted CAD parts, and writes the first config file.</summary>
public sealed class Analyzer
{
    readonly ExtractResult cad;
    readonly Action<string> log;
    public readonly List<string> Findings = new();

    static readonly Regex WheelName = new(@"wheel|mecanum|omni|roller|traction|grip ?wheel", RegexOptions.IgnoreCase);
    static readonly Regex MecanumName = new(@"mecanum|roller", RegexOptions.IgnoreCase);
    static readonly Regex MotorName = new(@"motor|5202|5203|5204|yellow ?jacket|hd ?hex|core ?hex|ultra ?planetary|neverest|rev-41-|am-?\d{4}|gearmotor", RegexOptions.IgnoreCase);
    static readonly Regex MechanismName = new(@"arm|lift|slide|claw|intake|wrist|elbow|shoulder|pivot|turret|flip|bucket|grip|outtake|linkage|hinge|elevator|extension|viper|cascade|deposit|scoring", RegexOptions.IgnoreCase);
    static readonly Regex SlideName = new(@"slide|lift|elevator|viper|cascade|extension|linear", RegexOptions.IgnoreCase);

    public Analyzer(ExtractResult cad, Action<string> log) { this.cad = cad; this.log = log; }

    // ------------------------------------------------------------------ assembly tree helpers

    /// <summary>Every assembly node (path prefix) with the parts under it.</summary>
    public Dictionary<string, List<CadPart>> Nodes()
    {
        var nodes = new Dictionary<string, List<CadPart>>();
        foreach (var p in cad.Parts)
        {
            var parts = p.Path.Append(p.Label).ToList();
            for (int i = 1; i <= parts.Count; i++)
            {
                var key = string.Join("/", parts.Take(i));
                if (!nodes.TryGetValue(key, out var l)) nodes[key] = l = new();
                l.Add(p);
            }
        }
        return nodes;
    }

    public static bool InGroup(CadPart p, string group) =>
        group == "*" || p.FullPath == group || p.FullPath.StartsWith(group + "/", StringComparison.Ordinal);

    public static Box3 BoxOf(IEnumerable<CadPart> parts) { var b = Box3.None; foreach (var p in parts) b.Add(p.Box); return b; }

    public static Vec3 ParseAxis(string s) => s.Trim().ToUpperInvariant() switch
    {
        "+X" or "X" => Vec3.UnitX, "-X" => -Vec3.UnitX,
        "+Y" or "Y" => Vec3.UnitY, "-Y" => -Vec3.UnitY,
        "+Z" or "Z" => Vec3.UnitZ, "-Z" => -Vec3.UnitZ,
        _ => throw new FormatException($"Axis \"{s}\" must be one of +X -X +Y -Y +Z -Z or auto"),
    };
    public static string AxisName(Vec3 v)
    {
        int k = Math.Abs(v.X) >= Math.Abs(v.Y) && Math.Abs(v.X) >= Math.Abs(v.Z) ? 0 : Math.Abs(v.Y) >= Math.Abs(v.Z) ? 1 : 2;
        return (v[k] >= 0 ? "+" : "-") + "XYZ"[k];
    }
    static Vec3 Basis(int k) => k == 0 ? Vec3.UnitX : k == 1 ? Vec3.UnitY : Vec3.UnitZ;

    // ------------------------------------------------------------------ wheels

    public sealed class WheelGuess
    {
        public string Node = "";
        public List<CadPart> Parts = new();
        public int AxisIndex;          // CAD axis the wheel turns about
        public Vec3 Center;
        public double Radius, Width;
        public bool Mecanum;
        public double Score;
    }

    WheelGuess? AsWheel(string node, List<CadPart> parts)
    {
        var b = BoxOf(parts);
        var s = b.Size;
        int k = s.X <= s.Y && s.X <= s.Z ? 0 : s.Y <= s.Z ? 1 : 2;
        double w = s[k], a = s[(k + 1) % 3], c = s[(k + 2) % 3];
        double d = Math.Max(a, c);
        bool named = WheelName.IsMatch(node);
        if (d < 40 || d > 220) return null;
        if (Math.Abs(a - c) / d > 0.12) return null;
        if (w > 0.9 * d) return null;
        if (w < (named ? 0.08 : 0.15) * d) return null; // gears and sprockets are thin
        double vol = parts.Sum(p => p.Volume);
        double fill = vol / (Math.PI * d * d / 4 * w);
        if (fill > 1.05 || fill < (named ? 0.05 : 0.12)) return null; // square plates overfill a disc
        // something round about that axis: a cylinder face, many rollers, or a name
        var axis = Basis(k);
        bool round = parts.SelectMany(p => p.Cylinders).Any(cy => Math.Abs(cy.AxisV.Dot(axis)) > 0.99 && cy.Radius > d * 0.15);
        bool rollers = CountSimilar(parts) >= 6;
        if (!round && !rollers && !named) return null;
        return new WheelGuess
        {
            Node = node, Parts = parts, AxisIndex = k, Center = b.Center, Radius = d / 2, Width = w,
            Mecanum = MecanumName.IsMatch(node) || rollers || parts.Any(p => MecanumName.IsMatch(p.Label)),
            Score = (named ? 2 : 0) + (rollers ? 2 : 0) + (round ? 1 : 0),
        };
    }

    /// <summary>Largest number of parts with nearly the same volume (rollers).</summary>
    static int CountSimilar(List<CadPart> parts)
    {
        int best = 0;
        foreach (var p in parts)
        {
            if (p.Volume <= 0) continue;
            int n = parts.Count(q => Math.Abs(q.Volume - p.Volume) / p.Volume < 0.03);
            best = Math.Max(best, n);
        }
        return best;
    }

    public List<WheelGuess> FindWheelCandidates()
    {
        var nodes = Nodes();
        var root = BoxOf(cad.Parts);
        var found = new List<WheelGuess>();
        foreach (var (node, parts) in nodes.OrderBy(n => n.Key.Count(ch => ch == '/')))
        {
            if (parts.Count == cad.Parts.Count && cad.Parts.Count > 1) continue; // the whole robot
            if (found.Any(f => node.StartsWith(f.Node + "/", StringComparison.Ordinal))) continue; // inside a wheel already
            var g = AsWheel(node, parts);
            if (g != null) found.Add(g);
        }
        // Loose parts (flat STEP files): pull in rollers etc. that sit inside each wheel's disc
        foreach (var g in found)
        {
            var axis = Basis(g.AxisIndex);
            foreach (var p in cad.Parts)
            {
                if (g.Parts.Contains(p) || found.Any(o => o != g && o.Parts.Contains(p))) continue;
                var c = p.Box.Center;
                double radial = c.DistanceToLine(g.Center, axis), along = Math.Abs((c - g.Center).Dot(axis));
                var ps = p.Box.Size;
                if (radial < g.Radius * 1.02 && along < g.Width / 2 + 2 && Math.Max(ps.X, Math.Max(ps.Y, ps.Z)) < g.Radius * 2.05
                    && p.Box.DistanceTo(g.Center) < g.Radius && !MotorName.IsMatch(p.FullPath))
                    g.Parts.Add(p);
            }
            var b = BoxOf(g.Parts);
            g.Center = b.Center;
            g.Mecanum |= CountSimilar(g.Parts) >= 6;
        }
        _ = root;
        return found;
    }

    // ------------------------------------------------------------------ frame + 4 drive wheels

    public (RobotFrame frame, List<WheelGuess> wheels) FindDrive(RobotConfig cfg)
    {
        var cands = FindWheelCandidates();
        log($"Found {cands.Count} round part(s) that could be wheels.");
        var all = BoxOf(cad.Parts);
        var frame = new RobotFrame();
        List<WheelGuess> drive = new();

        if (cands.Count == 0)
        {
            Findings.Add("PROBLEM: no wheels were found. Check that the wheels are in the STEP file as solids.");
            frame.Up = cfg.UpAxis == "auto" ? Vec3.UnitZ : ParseAxis(cfg.UpAxis);
            frame.Forward = cfg.ForwardAxis == "auto" ? (Math.Abs(frame.Up.Y) > 0.5 ? Vec3.UnitZ : Vec3.UnitY) : ParseAxis(cfg.ForwardAxis);
            frame.Left = frame.Up.Cross(frame.Forward);
            var cc = all.Center;
            frame.Origin = cc - frame.Up * (cc.Dot(frame.Up) - Lowest(all, frame.Up));
            return (frame, drive);
        }

        // Up: the direction in which the most wheels sit at the bottom of the robot
        var ups = new List<Vec3>();
        if (cfg.UpAxis != "auto") ups.Add(ParseAxis(cfg.UpAxis));
        else
            for (int k = 0; k < 3; k++) { ups.Add(Basis(k)); ups.Add(-Basis(k)); }
        Vec3 bestUp = ups[0]; List<WheelGuess> bestFloor = new(); double bestScore = -1;
        foreach (var up in ups)
        {
            double floor = Lowest(all, up);
            var onFloor = cands.Where(c => Math.Abs(Basis(c.AxisIndex).Dot(up)) < 0.1 &&
                                           Math.Abs(Lowest(BoxOf(c.Parts), up) - floor) < Math.Max(3, c.Radius * 0.15)).ToList();
            double score = onFloor.Count * 10 + onFloor.Sum(c => c.Score) + (up == Vec3.UnitZ ? 0.5 : up == Vec3.UnitY ? 0.3 : 0);
            if (onFloor.Count >= 1 && score > bestScore) { bestScore = score; bestUp = up; bestFloor = onFloor; }
        }
        frame.Up = bestUp;
        if (bestFloor.Count == 0) bestFloor = cands;

        // Same size and the most common axle direction
        var groups = bestFloor.GroupBy(c => c.AxisIndex).OrderByDescending(g => g.Count()).First().ToList();
        var typical = groups.OrderBy(c => c.Radius).ElementAt(groups.Count / 2).Radius;
        var same = groups.Where(c => Math.Abs(c.Radius - typical) / typical < 0.12).ToList();
        if (same.Count > 4)
        {
            // keep the four corner wheels
            var mid = BoxOf(same.SelectMany(s => s.Parts)).Center;
            var lat = Basis(same[0].AxisIndex);
            var fwdAxis = frame.Up.Cross(lat);
            var sides = same.GroupBy(c => (c.Center - mid).Dot(lat) > 0);
            same = sides.SelectMany(s => new[] { s.MaxBy(c => (c.Center - mid).Dot(fwdAxis))!, s.MinBy(c => (c.Center - mid).Dot(fwdAxis))! }).Distinct().ToList();
            Findings.Add($"More than four wheels were found; using the four at the corners: {string.Join(", ", same.Select(s => s.Node))}.");
        }
        drive = same;

        var axle = Basis(drive[0].AxisIndex);
        if (cfg.ForwardAxis != "auto") frame.Forward = ParseAxis(cfg.ForwardAxis);
        else
        {
            // Forward is across the axles. Its sign can't be known from the wheels alone: we take the CAD's
            // positive direction, unless a part named like an intake or claw sits clearly at the other end.
            var f = frame.Up.Cross(axle);
            int k = Math.Abs(f.X) > 0.5 ? 0 : Math.Abs(f.Y) > 0.5 ? 1 : 2;
            var fwd = Basis(k);
            var front = cad.Parts.Where(p => Regex.IsMatch(p.FullPath, "intake|claw|grip|front", RegexOptions.IgnoreCase)).ToList();
            if (front.Count > 0)
            {
                double c = BoxOf(front).Center.Dot(fwd) - BoxOf(drive.SelectMany(d => d.Parts)).Center.Dot(fwd);
                if (c < -20) fwd = -fwd;
            }
            frame.Forward = fwd;
        }
        if (Math.Abs(frame.Forward.Dot(frame.Up)) > 0.1) throw new InvalidDataException("forwardAxis and upAxis in the config point the same way");
        frame.Left = frame.Up.Cross(frame.Forward);
        var wc = drive.Select(d => d.Center).Aggregate(Vec3.Zero, (a, b) => a + b) / drive.Count;
        double floorAt = drive.Min(d => Lowest(BoxOf(d.Parts), frame.Up));
        frame.Origin = wc - frame.Up * (wc.Dot(frame.Up) - floorAt);
        return (frame, drive);
    }

    /// <summary>Height of the lowest point of a box, measured along up (up is a ± CAD axis).</summary>
    static double Lowest(Box3 b, Vec3 up) => Math.Min(b.Min.Dot(up), b.Max.Dot(up));

    public static string PositionName(RobotFrame f, Vec3 centerCad)
    {
        var r = f.ToRobot(centerCad);
        return (r.X >= 0 ? "front" : "back") + (r.Y >= 0 ? "left" : "right");
    }

    /// <summary>Roller handedness from the roller parts' axes: "left" when the roller touching the floor runs front-left to back-right… see README.</summary>
    public static (string hand, int votes) RollerHand(List<CadPart> parts, Vec3 wheelCenter, Vec3 axleLeft, RobotFrame frame)
    {
        if (parts.Count < 6) return ("unknown", 0);
        // rollers: the biggest set of parts with the same volume
        var rollers = parts.GroupBy(p => Math.Round(Math.Log(Math.Max(p.Volume, 1e-6)) * 30)).OrderByDescending(g => g.Count()).First().ToList();
        if (rollers.Count < 6) return ("unknown", 0);
        int plus = 0, minus = 0;
        foreach (var r in rollers)
        {
            Vec3 e;
            var cyl = r.Cylinders.OrderByDescending(c => c.Area).FirstOrDefault();
            if (cyl != null) e = cyl.AxisV;
            else if (r.InertiaAxes != null && r.InertiaMoments != null)
            {
                int i = Array.IndexOf(r.InertiaMoments, r.InertiaMoments.Min());
                e = Vec3.From(r.InertiaAxes[i]).Normalized();
            }
            else continue;
            var radial = r.Center - wheelCenter;
            radial = (radial - axleLeft * radial.Dot(axleLeft)).Normalized();
            if (radial.Length < 0.5) continue;
            double sin = e.Dot(radial.Cross(axleLeft)), cos = e.Dot(axleLeft);
            if (Math.Abs(sin) < 0.2 || Math.Abs(cos) < 0.2) continue; // not a tilted roller
            if (sin * cos > 0) plus++; else minus++;
        }
        if (plus + minus < 4) return ("unknown", plus + minus);
        // floor roller axis = L cos + F sin  (see README): sin*cos>0 -> runs front-left / back-right
        return (plus > minus ? "left" : "right", Math.Max(plus, minus));
    }

    // ------------------------------------------------------------------ motors

    public sealed class MotorGuess { public string Node = ""; public List<CadPart> Parts = new(); public Vec3 AxisPoint; public Vec3 Axis; public double Radius; }

    public List<MotorGuess> FindMotors(Vec3 axle)
    {
        var nodes = Nodes();
        var named = nodes.Where(n => MotorName.IsMatch(n.Key.Split('/').Last())).Select(n => n.Key).ToList();
        named = named.Where(n => !named.Any(o => o != n && n.StartsWith(o + "/", StringComparison.Ordinal))).ToList();
        var motors = new List<MotorGuess>();
        foreach (var n in named)
        {
            var m = MotorFrom(n, nodes[n], axle);
            if (m != null) motors.Add(m);
        }
        if (motors.Count >= 4) return motors;
        // No names: motor-sized cans (radius 14–25 mm, 50–200 mm long) lying along the axle direction
        foreach (var p in cad.Parts)
        {
            if (motors.Any(m => m.Parts.Contains(p))) continue;
            var cyl = p.Cylinders.Where(c => c.Radius >= 14 && c.Radius <= 25 && Math.Abs(c.AxisV.Dot(axle)) > 0.99).OrderByDescending(c => c.Area).FirstOrDefault();
            if (cyl == null) continue;
            double len = Math.Abs(p.Box.Size.Dot(axle));
            if (len < 50 || len > 200) continue;
            if (cyl.Area < 2 * Math.PI * cyl.Radius * len * 0.4) continue; // the can is mostly that cylinder
            motors.Add(new MotorGuess { Node = p.FullPath, Parts = new() { p }, Axis = cyl.AxisV, AxisPoint = cyl.PointV, Radius = cyl.Radius });
        }
        return motors;
    }

    static MotorGuess? MotorFrom(string node, List<CadPart> parts, Vec3 axle)
    {
        var cyl = parts.SelectMany(p => p.Cylinders).Where(c => c.Radius >= 8 && c.Radius <= 40).OrderByDescending(c => c.Area).FirstOrDefault();
        var b = BoxOf(parts);
        if (cyl != null) return new MotorGuess { Node = node, Parts = parts, Axis = cyl.AxisV, AxisPoint = cyl.PointV, Radius = cyl.Radius };
        var s = b.Size;
        int k = s.X >= s.Y && s.X >= s.Z ? 0 : s.Y >= s.Z ? 1 : 2;
        return new MotorGuess { Node = node, Parts = parts, Axis = Basis(k), AxisPoint = b.Center, Radius = Math.Min(s[(k + 1) % 3], s[(k + 2) % 3]) / 2 };
    }

    // ------------------------------------------------------------------ mechanisms (joints)

    public sealed class Component { public string Node = ""; public List<CadPart> Parts = new(); public double Volume => Parts.Sum(p => p.Volume); }

    public List<Component> Components(IEnumerable<CadPart> exclude)
    {
        var ex = exclude.ToHashSet();
        var parts = cad.Parts.Where(p => !ex.Contains(p)).ToList();
        if (parts.Count == 0) return new();
        // common prefix of all paths
        var prefix = cad.Parts[0].Path.ToList();
        foreach (var p in cad.Parts)
        {
            int i = 0;
            while (i < prefix.Count && i < p.Path.Count && prefix[i] == p.Path[i]) i++;
            prefix = prefix.Take(i).ToList();
        }
        int depth = prefix.Count;
        var comps = parts.GroupBy(p => string.Join("/", p.Path.Append(p.Label).Take(depth + 1)))
            .Select(g => new Component { Node = g.Key, Parts = g.ToList() }).ToList();
        // a single sub-assembly holding everything: look one level further down
        if (comps.Count == 1 && parts.Any(p => p.Path.Count > depth + 1))
            comps = parts.GroupBy(p => string.Join("/", p.Path.Append(p.Label).Take(depth + 2)))
                .Select(g => new Component { Node = g.Key, Parts = g.ToList() }).ToList();
        return comps;
    }

    public sealed class Pivot { public Vec3 Point, Axis; public double Radius; public int Matches; public string Other = ""; }

    /// <summary>Shafts and holes on one line shared by two components. Bolted parts share several parallel lines (a bolt pattern); a pivot shares one.</summary>
    public static Pivot? FindPivot(Component a, Component b)
    {
        var ca = a.Parts.SelectMany(p => p.Cylinders.Where(c => c.Radius is >= 1.5 and <= 25)).ToList();
        var cb = b.Parts.SelectMany(p => p.Cylinders.Where(c => c.Radius is >= 1.5 and <= 25)).ToList();
        if (ca.Count == 0 || cb.Count == 0 || ca.Count * cb.Count > 4_000_000) return null;
        var boxB = BoxOf(b.Parts);
        var lines = new List<(Vec3 p, Vec3 d, double r, int n)>();
        foreach (var x in ca)
        {
            if (boxB.DistanceTo(x.PointV) > 200) continue;
            foreach (var y in cb)
            {
                if (Math.Abs(x.AxisV.Dot(y.AxisV)) < 0.9995) continue;
                if (y.PointV.DistanceToLine(x.PointV, x.AxisV) > 0.3) continue;
                if (Math.Abs(x.Radius - y.Radius) > 1.5) continue; // a shaft in its own hole or bearing
                // and they overlap along the axis (near each other)
                if (Math.Abs((y.PointV - x.PointV).Dot(x.AxisV)) > 150) continue;
                int i = lines.FindIndex(l => Math.Abs(l.d.Dot(x.AxisV)) > 0.9995 && x.PointV.DistanceToLine(l.p, l.d) < 0.5);
                if (i < 0) lines.Add((x.PointV, x.AxisV, Math.Min(x.Radius, y.Radius), 1));
                else lines[i] = (lines[i].p, lines[i].d, Math.Min(lines[i].r, x.Radius), lines[i].n + 1);
            }
        }
        if (lines.Count != 1) return null;
        var l0 = lines[0];
        // put the pivot point at the middle of the shared section
        var pts = ca.Concat(cb).Where(c => c.PointV.DistanceToLine(l0.p, l0.d) < 0.5).Select(c => (c.PointV - l0.p).Dot(l0.d)).ToList();
        var mid = l0.p + l0.d * ((pts.Min() + pts.Max()) / 2);
        return new Pivot { Point = mid, Axis = l0.d, Radius = l0.r, Matches = l0.n, Other = b.Node };
    }

    // ------------------------------------------------------------------ first config

    static readonly Regex IntakeName = new(@"intake|collector|sweeper|scoop|claw|grip|gripper|pincher|roller ?bar|spinner|brush", RegexOptions.IgnoreCase);
    static readonly Regex ShooterName = new(@"shoot|launch|flywheel|catapult|cannon|turret|outtake|hood|kicker", RegexOptions.IgnoreCase);

    /// <summary>Which side picks up and which way it shoots, from the names and places of the parts. With no intake found, the front picks up.</summary>
    void DetectMechanisms(RobotConfig cfg, RobotFrame frame, List<CadPart> wheelParts)
    {
        var m = cfg.Mechanisms;
        var wheelSet = wheelParts.ToHashSet();
        var all = cad.Parts.Where(p => !wheelSet.Contains(p)).ToList();
        if (all.Count == 0) return;
        var rb = BoxOf(all);
        Vec3 lo = frame.ToRobot(rb.Min), hi = frame.ToRobot(rb.Max);
        double halfF = Math.Max(1, Math.Abs(hi.X - lo.X) / 2), halfL = Math.Max(1, Math.Abs(hi.Y - lo.Y) / 2);
        var mid = (lo + hi) / 2;
        // the side a group of parts sits on, or null when it is in the middle of the robot
        string? SideOf(List<CadPart> ps)
        {
            var c = frame.ToRobot(BoxOf(ps).Center) - mid;
            double f = c.X / halfF, l = c.Y / halfL;
            if (Math.Max(Math.Abs(f), Math.Abs(l)) < 0.25) return null;
            return Math.Abs(f) >= Math.Abs(l) ? (f > 0 ? "front" : "back") : (l > 0 ? "left" : "right");
        }
        var intake = all.Where(p => IntakeName.IsMatch(p.FullPath) && !ShooterName.IsMatch(p.FullPath)).ToList();
        var shooter = all.Where(p => ShooterName.IsMatch(p.FullPath)).ToList();
        m.IntakeParts = intake.Select(p => p.FullPath).Distinct().Take(20).ToList();
        m.ShooterParts = shooter.Select(p => p.FullPath).Distinct().Take(20).ToList();
        m.Pickup = intake.Count > 0 ? SideOf(intake) ?? "front" : "front";
        Findings.Add(intake.Count > 0
            ? $"Intake: {intake.Count} part(s) named like an intake sit at the robot's {m.Pickup}, so it picks up there."
            : "Intake: no part is named like an intake, so the robot picks up at its front. Change mechanisms.pickup in the config if that's wrong.");
        if (shooter.Count > 0)
        {
            bool turret = shooter.Any(p => Regex.IsMatch(p.FullPath, "turret", RegexOptions.IgnoreCase));
            m.Shoot = turret ? Mechanisms.Turret : SideOf(shooter) ?? "front";
            Findings.Add($"Shooter: {shooter.Count} part(s) named like a shooter; it shoots {(turret ? "from a turret at the closer bin" : "to the " + m.Shoot)}.");
        }
        else
        {
            m.Shoot = "none";
            Findings.Add("Shooter: no part is named like a shooter, so the robot only picks up. Set mechanisms.shoot to front, back, left, right or turret to add one.");
        }
    }

    public RobotConfig MakeConfig(string stepPath, string robotName, string outputFolder)
    {
        var cfg = new RobotConfig { RobotName = robotName, StepFile = Path.GetFullPath(stepPath), OutputFolder = outputFolder };
        var (frame, wheels) = FindDrive(cfg);
        cfg.UpAxis = AxisName(frame.Up);
        cfg.ForwardAxis = AxisName(frame.Forward);
        Findings.Add($"Robot axes: up is the CAD's {cfg.UpAxis} axis and forward is {cfg.ForwardAxis}. If the robot drives backwards in the game, change forwardAxis to the opposite sign.");

        var wheelParts = wheels.SelectMany(w => w.Parts).ToList();
        var motors = wheels.Count > 0 ? FindMotors(frame.Left) : new();
        var used = new HashSet<MotorGuess>();
        foreach (var w in wheels.OrderBy(w => w.Node))
        {
            var pos = PositionName(frame, w.Center);
            var axle = Basis(w.AxisIndex);
            var (hand, votes) = w.Mecanum ? RollerHand(w.Parts, w.Center, frame.Left, frame) : ("none", 0);
            var wc = new WheelConfig
            {
                Position = pos,
                Groups = GroupsFor(w),
                CenterMm = w.Center.ToArray(3),
                Axis = (axle.Dot(frame.Left) >= 0 ? axle : -axle).ToArray(3),
                RadiusMm = Math.Round(w.Radius, 2),
                WidthMm = Math.Round(w.Width, 2),
                Mecanum = w.Mecanum,
                RollerHand = hand,
                GameWheelType = "2:0",
            };
            // the motor that drives this wheel: on the axle line, else the nearest one parallel to it
            var best = motors.Where(m => !used.Contains(m) && Math.Abs(m.Axis.Dot(axle)) > 0.99)
                .Select(m => (m, off: w.Center.DistanceToLine(m.AxisPoint, m.Axis), dist: (BoxOf(m.Parts).Center - w.Center).Length))
                .Where(x => x.dist < 300)
                .OrderBy(x => x.off < 3 ? 0 : 1).ThenBy(x => x.dist).FirstOrDefault();
            if (best.m != null)
            {
                used.Add(best.m);
                wc.MotorGroup = best.m.Node;
                wc.MotorCoupling = best.off < 3 ? "direct (motor shaft on the wheel axle)" : $"offset {best.off:0} mm from the axle (belt, chain or gears)";
            }
            cfg.Drive.Wheels.Add(wc);
        }
        // order FL FR BL BR, and make positions unique
        var order = new[] { "frontleft", "frontright", "backleft", "backright" };
        cfg.Drive.Wheels = cfg.Drive.Wheels.OrderBy(w => Array.IndexOf(order, w.Position)).ToList();
        if (cfg.Drive.Wheels.Select(w => w.Position).Distinct().Count() != cfg.Drive.Wheels.Count)
            Findings.Add("PROBLEM: two wheels got the same position name. Fix \"position\" in the config.");
        cfg.Drive.Type = cfg.Drive.Wheels.Count > 0 && cfg.Drive.Wheels.All(w => w.Mecanum) ? "mecanum" : "tank";

        // Mechanisms
        var comps = Components(wheelParts);
        double total = comps.Sum(c => c.Volume);
        var motorParts = cfg.Drive.Wheels.Where(w => w.MotorGroup != "").SelectMany(w => cad.Parts.Where(p => InGroup(p, w.MotorGroup))).ToHashSet();
        var baseComp = comps.OrderByDescending(c => c.Parts.Count(motorParts.Contains)).ThenByDescending(c => c.Volume).FirstOrDefault();
        var links = new List<LinkConfig> { new() { Name = "base", Groups = new() { "*" } } };
        int jn = 0;
        if (baseComp != null)
        {
            var linkOf = new Dictionary<Component, string> { [baseComp] = "base" };
            var pending = comps.Where(c => c != baseComp && (c.Volume >= total * 0.01 || MechanismName.IsMatch(c.Node))).ToList();
            // breadth first from the base, so an arm on a lift gets the lift as its parent
            var frontier = new List<Component> { baseComp };
            while (frontier.Count > 0 && pending.Count > 0)
            {
                var next = new List<Component>();
                foreach (var parent in frontier)
                    foreach (var c in pending.ToList())
                    {
                        var pv = FindPivot(c, parent);
                        if (pv == null) continue;
                        pending.Remove(c);
                        var name = LinkName(c.Node, links);
                        links.Add(new LinkConfig { Name = name, Groups = new() { c.Node } });
                        linkOf[c] = name;
                        cfg.Joints.Add(new JointConfig
                        {
                            Name = $"{name}_joint", Type = "revolute", Parent = linkOf[parent], Child = name, Enabled = true,
                            PivotMm = pv.Point.ToArray(3), Axis = pv.Axis.ToArray(5),
                            DetectedBy = $"{pv.Matches} matching shaft/hole surface(s) of radius {pv.Radius:0.##} mm shared with {parent.Node}",
                        });
                        jn++;
                        next.Add(c);
                    }
                frontier = next;
            }
            foreach (var c in pending.Where(c => MechanismName.IsMatch(c.Node)))
            {
                var name = LinkName(c.Node, links);
                bool slide = SlideName.IsMatch(c.Node);
                var b = BoxOf(c.Parts); var s = b.Size;
                int k = s.X >= s.Y && s.X >= s.Z ? 0 : s.Y >= s.Z ? 1 : 2;
                links.Add(new LinkConfig { Name = name, Groups = new() { c.Node } });
                cfg.Joints.Add(new JointConfig
                {
                    Name = $"{name}_joint", Type = slide ? "prismatic" : "revolute", Parent = "base", Child = name, Enabled = false,
                    PivotMm = b.Center.ToArray(3), Axis = Basis(k).ToArray(), Lower = 0, Upper = slide ? Math.Round(s[k] * 0.9) : 90,
                    DetectedBy = "name only: no shaft found. Set pivotMm and axis, then set enabled to true.",
                });
            }
        }
        cfg.Links = links;
        DetectMechanisms(cfg, frame, wheelParts);
        cfg.Notes = Findings.ToList();
        return cfg;
    }

    List<string> GroupsFor(WheelGuess w)
    {
        // the wheel's node, plus loose parts that were pulled in
        var nodeParts = cad.Parts.Where(p => InGroup(p, w.Node)).ToHashSet();
        var groups = new List<string> { w.Node };
        groups.AddRange(w.Parts.Where(p => !nodeParts.Contains(p)).Select(p => p.FullPath));
        return groups;
    }

    static string LinkName(string node, List<LinkConfig> existing)
    {
        var last = node.Split('/').Last();
        var name = Regex.Replace(last.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
        if (name == "" || name == "base") name = "part";
        var n = name; int i = 2;
        while (existing.Any(l => l.Name == n)) n = $"{name}_{i++}";
        return n;
    }
}
