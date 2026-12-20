using System.Globalization;
using System.Text;

namespace RobotImporter;

public sealed class BuiltLink
{
    public string Name = "";        // name from the config (base, arm…)
    public string UrdfName = "";    // unitycomp_N: the name the game expects
    public Vec3 Origin;             // robot frame, mm
    public Mesh Mesh = new();       // robot frame, mm (not yet moved to the link origin)
    public List<CadPart> Parts = new();
    public WheelConfig? Wheel;
    public double MassKg;
    public Vec3 CenterOfMass;       // robot frame, mm
    public bool IsWheel => Wheel != null;
}

public sealed class BuiltJoint
{
    public string Name = "";
    public string Type = "fixed";
    public BuiltLink Parent = null!, Child = null!;
    public Vec3 Pivot, Axis;        // robot frame (mm, unit)
    public double? Lower, Upper;    // radians or mm
    public double Effort = 5, Velocity = 3;
    public JointConfig? Config;
    public WheelConfig? Wheel;
    public double PivotRadius = 5;
}

/// <summary>Turns the config and the extracted parts into links and joints, tests them and writes the game folder.</summary>
public sealed class Builder
{
    readonly RobotConfig cfg;
    readonly ExtractResult cad;
    readonly Action<string> log;
    public RobotFrame Frame = new();
    public List<BuiltLink> Links = new();
    public List<BuiltJoint> Joints = new();
    public List<string> Warnings = new();
    /// <summary>Pick-up and shooting boxes, worked out by Urdf().</summary>
    public Mechanisms.Plan? Mech;
    readonly Dictionary<int, Mesh> meshCache = new();

    public Builder(RobotConfig cfg, ExtractResult cad, Action<string> log) { this.cfg = cfg; this.cad = cad; this.log = log; }

    Mesh PartMesh(CadPart p)
    {
        if (!meshCache.TryGetValue(p.Id, out var m))
        {
            var path = Path.Combine(cad.Folder, p.Stl);
            m = File.Exists(path) ? Mesh.ReadStl(path) : new Mesh();
            meshCache[p.Id] = m;
        }
        return m;
    }

    public void Build()
    {
        // ---- robot axes
        var analyzer = new Analyzer(cad, log);
        if (cfg.UpAxis == "auto" || cfg.ForwardAxis == "auto")
        {
            var (f, _) = analyzer.FindDrive(cfg);
            if (cfg.UpAxis == "auto") cfg.UpAxis = Analyzer.AxisName(f.Up);
            if (cfg.ForwardAxis == "auto") cfg.ForwardAxis = Analyzer.AxisName(f.Forward);
        }
        Frame.Up = Analyzer.ParseAxis(cfg.UpAxis);
        Frame.Forward = Analyzer.ParseAxis(cfg.ForwardAxis);
        if (Math.Abs(Frame.Up.Dot(Frame.Forward)) > 0.1) throw new InvalidDataException("upAxis and forwardAxis must be different axes");
        Frame.Left = Frame.Up.Cross(Frame.Forward);
        var wheels = cfg.Drive.Wheels;
        if (wheels.Count > 0)
        {
            var c = wheels.Select(w => Vec3.From(w.CenterMm)).Aggregate(Vec3.Zero, (a, b) => a + b) / wheels.Count;
            double floor = wheels.Min(w => Vec3.From(w.CenterMm).Dot(Frame.Up) - w.RadiusMm);
            Frame.Origin = c - Frame.Up * (c.Dot(Frame.Up) - floor);
        }
        else
        {
            var all = Analyzer.BoxOf(cad.Parts); var c = all.Center;
            Frame.Origin = c - Frame.Up * (c.Dot(Frame.Up) - Math.Min(all.Min.Dot(Frame.Up), all.Max.Dot(Frame.Up)));
        }

        // ---- which link each part belongs to. Disabled joints keep their child fixed to the parent.
        var alias = new Dictionary<string, string>();
        foreach (var j in cfg.Joints.Where(j => !j.Enabled || j.Type == "fixed")) alias[j.Child] = j.Parent;
        string Resolve(string n) { int guard = 0; while (alias.TryGetValue(n, out var p) && guard++ < 50) n = p; return n; }

        var linkByName = new Dictionary<string, BuiltLink>();
        BuiltLink GetLink(string name)
        {
            name = Resolve(name);
            if (!linkByName.TryGetValue(name, out var l)) linkByName[name] = l = new BuiltLink { Name = name };
            return l;
        }
        GetLink("base");
        var claims = new List<(string group, BuiltLink link, WheelConfig? wheel)>();
        foreach (var w in wheels)
        {
            var wl = new BuiltLink { Name = w.Position, Wheel = w };
            linkByName["wheel:" + w.Position] = wl;
            foreach (var g in w.Groups) claims.Add((g, wl, w));
        }
        foreach (var l in cfg.Links)
            foreach (var g in l.Groups.Where(g => g != "*")) claims.Add((g, GetLink(l.Name), null));
        var star = cfg.Links.FirstOrDefault(l => l.Groups.Contains("*"))?.Name ?? "base";
        foreach (var p in cad.Parts)
        {
            // the most specific (longest) group wins
            var claim = claims.Where(c => Analyzer.InGroup(p, c.group)).OrderByDescending(c => c.group.Length).FirstOrDefault();
            (claim.link ?? GetLink(star)).Parts.Add(p);
        }
        foreach (var (group, link, _) in claims)
            if (!cad.Parts.Any(p => Analyzer.InGroup(p, group)))
                Warnings.Add($"\"{group}\" (link {link.Name}) matches no part in the STEP file.");

        // ---- joints
        var ordered = new List<BuiltLink> { linkByName["base"] };
        foreach (var j in cfg.Joints.Where(j => j.Enabled && j.Type != "fixed"))
        {
            if (!linkByName.ContainsKey(Resolve(j.Child)) || Resolve(j.Child) != j.Child) { Warnings.Add($"Joint {j.Name}: child link {j.Child} has no parts or is fixed."); continue; }
            var child = linkByName[j.Child];
            var parent = GetLink(j.Parent);
            var axis = DirToRobot(Vec3.From(j.Axis)).Normalized();
            if (axis.Length < 0.5) { Warnings.Add($"Joint {j.Name}: axis is zero; it was made fixed."); continue; }
            var bj = new BuiltJoint
            {
                Name = Safe(j.Name), Type = j.Type, Parent = parent, Child = child, Pivot = Frame.ToRobot(Vec3.From(j.PivotMm)), Axis = axis,
                Lower = j.Lower is double lo ? (j.Type == "prismatic" ? lo : Num.Rad(lo)) : null,
                Upper = j.Upper is double hi ? (j.Type == "prismatic" ? hi : Num.Rad(hi)) : null,
                Effort = j.EffortNm, Velocity = j.VelocityRadS, Config = j,
            };
            child.Origin = bj.Pivot;
            Joints.Add(bj);
        }
        foreach (var w in wheels)
        {
            var wl = linkByName["wheel:" + w.Position];
            var axle = DirToRobot(Vec3.From(w.Axis)).Normalized();
            if (axle.Y < 0) axle = -axle; // positive spin rolls the robot forward
            var center = Frame.ToRobot(Vec3.From(w.CenterMm));
            wl.Origin = center;
            Joints.Add(new BuiltJoint
            {
                Name = w.Position, Type = "continuous", Parent = linkByName["base"], Child = wl, Pivot = center, Axis = axle,
                Effort = cfg.Drive.Motor.StallTorqueNm, Velocity = cfg.Drive.Motor.FreeSpeedRpm * 2 * Math.PI / 60, Wheel = w,
            });
        }
        // order: base, then joints' children in tree order
        Links = new List<BuiltLink> { linkByName["base"] };
        void AddChildren(BuiltLink parent)
        {
            foreach (var j in Joints.Where(j => j.Parent == parent && !j.Child.IsWheel)) { if (!Links.Contains(j.Child)) { Links.Add(j.Child); AddChildren(j.Child); } }
        }
        AddChildren(Links[0]);
        foreach (var l in linkByName.Values.Where(l => !l.IsWheel && !Links.Contains(l)))
        {
            if (l.Parts.Count > 0) Warnings.Add($"Link {l.Name} is not connected by any joint; its parts were added to the base.");
            Links[0].Parts.AddRange(l.Parts);
        }
        Links.AddRange(wheels.Select(w => linkByName["wheel:" + w.Position]));
        for (int i = 0; i < Links.Count; i++) Links[i].UrdfName = "unitycomp_" + i;

        // ---- meshes and masses
        double totalVol = Links.Sum(l => l.Parts.Sum(p => p.Volume));
        foreach (var l in Links)
        {
            if (l.IsWheel)
            {
                l.MassKg = Math.Max(0.05, cfg.RobotMassKg * l.Parts.Sum(p => p.Volume) / Math.Max(totalVol, 1));
                l.CenterOfMass = l.Origin;
                continue; // the game draws its own wheels
            }
            var m = new Mesh();
            foreach (var p in l.Parts) m.Append(PartMesh(p).Transformed(Frame.ToRobot));
            int before = m.Triangles;
            double grid = cfg.SimplifyGridMm;
            var simple = m.Simplified(grid);
            while (simple.Triangles > cfg.MaxTrianglesPerLink && grid < 50) { grid *= 1.5; simple = m.Simplified(grid); }
            if (grid > cfg.SimplifyGridMm && cfg.SimplifyGridMm > 0) Warnings.Add($"{l.Name}: mesh simplified on a {grid:0.#} mm grid to stay under {cfg.MaxTrianglesPerLink} triangles.");
            l.Mesh = simple;
            double vol = l.Parts.Sum(p => p.Volume);
            l.MassKg = Math.Max(0.01, cfg.RobotMassKg * vol / Math.Max(totalVol, 1));
            l.CenterOfMass = vol > 0 ? l.Parts.Aggregate(Vec3.Zero, (a, p) => a + Frame.ToRobot(p.Center) * p.Volume) / vol : l.Mesh.Bounds().Center;
            log($"  link {l.UrdfName} ({l.Name}): {l.Parts.Count} solids, {before:N0} → {simple.Triangles:N0} triangles, {l.MassKg:0.00} kg");
        }
        foreach (var j in Joints.Where(j => j.Config != null))
        {
            // radius of the shaft, for the joint test's "touching at the pivot is fine" zone
            var cyl = j.Child.Parts.SelectMany(p => p.Cylinders).Where(c => Frame.ToRobot(c.PointV).DistanceToLine(j.Pivot, j.Axis) < 1 && Math.Abs(DirToRobot(c.AxisV).Dot(j.Axis)) > 0.999).OrderBy(c => c.Radius).FirstOrDefault();
            if (cyl != null) j.PivotRadius = cyl.Radius;
        }
    }

    public Vec3 DirToRobot(Vec3 cadDir) => Frame.DirToRobot(cadDir);

    static string Safe(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_');
        return sb.Length == 0 ? "joint" : sb.ToString();
    }

    // ------------------------------------------------------------------ writing

    public string GameFolderPath()
    {
        var name = GameFolder.CleanName(cfg.RobotName);
        var root = string.IsNullOrWhiteSpace(cfg.OutputFolder) ? Path.GetDirectoryName(Path.GetFullPath(cfg.StepFile))! : cfg.OutputFolder;
        return Path.Combine(root, name + " game folder");
    }

    /// <summary>
    /// Robot frame (x forward, y left, z up, mm) to the game's frame: y up, front = −z, left = −x
    /// (the game turns the robot half way round when it loads it).
    /// </summary>
    public static Vec3 ToGame(Vec3 r) => new(-r.Y, r.Z, -r.X);

    public string Write()
    {
        var dir = GameFolderPath();
        if (Directory.Exists(dir))
            foreach (var f in Directory.GetFiles(dir).Where(f => f.EndsWith(".stl", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".urdf", StringComparison.OrdinalIgnoreCase)))
                File.Delete(f);
        Directory.CreateDirectory(dir);
        // Every STL is in millimetres in the robot's own frame (not the link's): that is what the game reads.
        foreach (var l in Links.Where(l => !l.IsWheel))
            l.Mesh.Transformed(ToGame).WriteBinaryStl(Path.Combine(dir, l.UrdfName + ".stl"), $"STLB RobotImporter {l.Name}");
        File.WriteAllText(Path.Combine(dir, "robotfile.urdf"), Urdf(), new UTF8Encoding(false));
        return dir;
    }

    /// <summary>The game's drive slots. Its names are for a robot facing the other way, so "frontLeft" is the real back-right wheel.</summary>
    public static readonly Dictionary<string, int> DriveSlot = new() { ["frontLeft"] = 0, ["backLeft"] = 1, ["frontRight"] = 2, ["backRight"] = 3 };

    /// <summary>The game's name for the wheel at this corner (robot frame).</summary>
    public static string GameCorner(Vec3 robotPos)
    {
        var g = ToGame(robotPos);
        return (g.Z > 0 ? "front" : "back") + (g.X > 0 ? "Left" : "Right");
    }

    public string Urdf()
    {
        string F(double v) => Num.F(v, 4);
        string V(Vec3 v) => $"{F(v.X)} {F(v.Y)} {F(v.Z)}";
        string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" ?>\n");
        sb.Append($"<robot name=\"{Esc(GameFolder.CleanName(cfg.RobotName))}\">\n");
        foreach (var l in Links.Where(l => !l.IsWheel))
            sb.Append($"\t<link name=\"{l.UrdfName}\">\n\t\t<mass value=\"{l.MassKg:0.000}\"/>\n\t</link>\n");

        // wheels all sit at the height of the lowest one: the game's wheels are rigid
        var wheelJoints = Joints.Where(j => j.Wheel != null).ToList();
        double wheelZ = wheelJoints.Count > 0 ? wheelJoints.Min(j => j.Pivot.Z) : 0;
        var motors = new List<(int slot, string xml)>();
        var servos = new List<string>();
        var mechMotors = new List<string>();
        int n = 0;
        var gm = cfg.Drive.Motor;
        string Motor(string name, int index, string powered) =>
            $"\t<motor name=\"{Esc(name)}\" index=\"{index}\" brand=\"{gm.GameBrand}\" ratio=\"{gm.GameRatio}\"><override rpm=\"{F(gm.FreeSpeedRpm)}\" torque=\"{F(gm.GameTorque)}\" encoder=\"{F(gm.EncoderTicksPerRev)}\"/><powered joints=\"{powered}\"/></motor>\n";
        var used = new HashSet<string>();
        foreach (var j in Joints)
        {
            j.Name = "unityjoint_" + n++;
            var origin = j.Pivot;
            if (j.Wheel != null) origin = new Vec3(origin.X, origin.Y, wheelZ);
            var g = ToGame(origin) / 10; // cm
            sb.Append($"\t<joint name=\"{j.Name}\" type=\"{(j.Type == "prismatic" ? "prismatic" : "revolute")}\">\n");
            sb.Append($"\t\t<parent link=\"{j.Parent.UrdfName}\"/>\n\t\t<child link=\"{j.Child.UrdfName}\"/>\n");
            if (j.Wheel is { } w)
            {
                var axis = new Vec3(g.X > 0 ? -1 : 1, 0, 0); // points inward
                sb.Append($"\t\t<axis xyz=\"{V(axis)}\"/>\n\t\t<origin xyz=\"{V(g)}\"/>\n");
                sb.Append($"\t\t<limit lower=\"\" upper=\"\"/>\n\t\t<wheel type=\"{Esc(w.GameWheelType)}\" offset=\"+/0\" color=\"#5A88FF/#231F20\"/>\n");
                var corner = GameCorner(origin);
                if (used.Add(corner))
                    motors.Add((DriveSlot[corner], Motor(corner, DriveSlot[corner], $"{j.Name} {(corner.EndsWith("Right") ? "-" : "+")} 1")));
                else Warnings.Add($"Two wheels are at the game's {corner} corner; {w.Position} gets no motor.");
            }
            else
            {
                var axis = ToGame(j.Axis).Normalized();
                sb.Append($"\t\t<axis xyz=\"{V(axis)}\"/>\n\t\t<origin xyz=\"{V(g)}\"/>\n");
                bool limited = j.Type != "continuous" && j.Lower != null && j.Upper != null;
                // limits: radians for revolute, cm for prismatic
                string lo = limited ? F(j.Type == "prismatic" ? j.Lower!.Value / 10 : j.Lower!.Value) : "";
                string hi = limited ? F(j.Type == "prismatic" ? j.Upper!.Value / 10 : j.Upper!.Value) : "";
                sb.Append($"\t\t<limit lower=\"{lo}\" upper=\"{hi}\"/>\n");
                var label = j.Config?.Name ?? j.Child.Name;
                if (j.Type == "revolute" && limited) servos.Add($"\t<servo name=\"{Esc(label)}\" index=\"{servos.Count}\" brand=\"0\" ratio=\"0\" continuous=\"false\"><override rpm=\"0.5\" torque=\"13.5\"/><powered joints=\"{j.Name} + 1\"/></servo>\n");
                else mechMotors.Add(label + "\u0001" + j.Name);
            }
            sb.Append("\t</joint>\n");
        }
        foreach (var (_, xml) in motors.OrderBy(m => m.slot)) sb.Append(xml);

        // picking up and shooting: invisible boxes run by motors 4 (intake) and 5 (shooter)
        var shapePoints = Links.Where(l => !l.IsWheel).SelectMany(l => l.Mesh.V);
        var wheelCentres = wheelJoints.Select(j => new Vec3(j.Pivot.X, j.Pivot.Y, wheelZ));
        Mech = Mechanisms.Make(cfg.Mechanisms ?? new(), shapePoints, wheelCentres,
            (name, slot) => $"\t<motor name=\"{name}\" index=\"{slot}\" brand=\"3\" ratio=\"20\"><override rpm=\"300\" torque=\"297.4\" encoder=\"560\"/><powered joints=\"\"/></motor>\n");
        foreach (var pr in Mech.Problems) Warnings.Add(pr);
        foreach (var mx in Mech.Motors) sb.Append(mx);
        var taken = new HashSet<int>(Mech.Motors.Count switch { 0 => new int[0], 1 => new[] { 4 }, _ => new[] { 4, 5 } });
        int k = 4;
        foreach (var mm in mechMotors)
        {
            var parts = mm.Split('\u0001');
            while (taken.Contains(k)) k++;
            if (k >= 7) { Warnings.Add($"No motor slot left for {parts[0]} (the game has 7; 4 and 5 are the intake and shooter)."); continue; }
            sb.Append(Motor(parts[0], k++, $"{parts[1]} + 1"));
        }
        foreach (var s in servos) sb.Append(s);
        sb.Append(Mechanisms.Xml(Mech));
        sb.Append("</robot>\n");
        return sb.ToString();
    }
}
