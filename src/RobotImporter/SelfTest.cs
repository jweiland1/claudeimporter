namespace RobotImporter;

/// <summary>
/// Builds a made-up FTC robot (chassis, four motors, four mecanum wheels with rollers, an arm on a shaft)
/// as if FreeCAD had extracted it, then runs the whole pipeline and its tests. Needs no FreeCAD.
/// </summary>
public static class SelfTest
{
    public static int Run()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RobotImporter-selftest");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var ex = Path.Combine(dir, "extracted");
        Directory.CreateDirectory(Path.Combine(ex, "parts"));
        var cad = new ExtractResult { Source = "selftest", Folder = ex };

        void Add(string label, string[] path, Mesh m, double volume, params CadCylinder[] cyl)
        {
            int id = cad.Parts.Count;
            var stl = $"parts/part_{id}.stl";
            m.WriteBinaryStl(Path.Combine(ex, stl));
            var b = m.Bounds();
            cad.Parts.Add(new CadPart
            {
                Id = id, Label = label, Path = path.ToList(), Stl = stl, Triangles = m.Triangles, Volume = volume,
                BboxMin = b.Min.ToArray(), BboxMax = b.Max.ToArray(), CenterOfMass = b.Center.ToArray(), Cylinders = cyl.ToList(),
            });
        }
        string[] P(params string[] p) => p;
        const string R = "SelfTestBot";
        Add("BasePlate", P(R, "Chassis"), Box(new(-200, -200, 90), new(200, 200, 100)), 400 * 400 * 10);
        Add("ArmTower", P(R, "Chassis"), Box(new(-10, -150, 100), new(10, -130, 250)), 20 * 20 * 150);
        Add("ArmShaft", P(R, "Chassis"), Cyl(new(-30, -140, 230), Vec3.UnitX, 4, 60), Math.PI * 16 * 60, C(4, Vec3.UnitX, new(-30, -140, 230)));
        foreach (var (tag, sx, sy) in new[] { ("FL", -1, 1), ("FR", 1, 1), ("BL", -1, -1), ("BR", 1, -1) })
        {
            var mStart = new Vec3(sx > 0 ? 85 : -205, sy * 150, 52);
            Add($"MotorCan_{tag}", P(R, "Chassis", $"goBILDA_5203_Motor_{tag}"), Cyl(mStart, Vec3.UnitX, 18, 120), Math.PI * 18 * 18 * 120, C(18, Vec3.UnitX, mStart));
            var cx = sx * 235.0;
            var hubStart = new Vec3(cx - 25, sy * 150, 52);
            Add($"Hub_{tag}", P(R, $"Mecanum_Wheel_96mm_{tag}"), Cyl(hubStart, Vec3.UnitX, 30, 50), Math.PI * 900 * 50, C(30, Vec3.UnitX, hubStart));
            int hand = tag is "FL" or "BR" ? 1 : -1;
            for (int i = 0; i < 10; i++)
            {
                double a = 2 * Math.PI * i / 10;
                var radial = new Vec3(0, Math.Cos(a), Math.Sin(a));
                var center = new Vec3(cx, sy * 150, 52) + radial * 42;
                var axis = Vec3.UnitX.RotateAbout(radial, hand * Num.Rad(45));
                Add($"Roller_{tag}_{i}", P(R, $"Mecanum_Wheel_96mm_{tag}"), Cyl(center - axis * 20, axis, 10, 40), Math.PI * 100 * 40, C(10, axis, center - axis * 20));
            }
        }
        Add("ArmBearing", P(R, "Arm"), Cyl(new(10, -140, 230), Vec3.UnitX, 8, 20), Math.PI * (64 - 17.64) * 20,
            C(8, Vec3.UnitX, new(10, -140, 230)), C(4.2, Vec3.UnitX, new(10, -140, 230)));
        Add("ArmBeam", P(R, "Arm"), Box(new(12, -132, 222), new(28, 168, 238)), 16 * 300 * 16);
        Json.Save(Path.Combine(ex, "parts.json"), cad);

        var log = new List<string>();
        var analyzer = new Analyzer(cad, log.Add);
        var cfg = analyzer.MakeConfig(Path.Combine(dir, "selftest.step"), "Self Test Bot", dir);
        var b = new Builder(cfg, cad, log.Add);
        b.Build();
        var t = new RobotTests(b, cfg);
        t.RunAll();
        var folder = b.Write();
        var check = GameFolder.Check(folder);
        Report.Write(Path.Combine(dir, "report.md"), cfg, b, t, check, folder);

        var expect = new List<(string, bool)>
        {
            ("four wheels found", cfg.Drive.Wheels.Count == 4),
            ("wheel names", string.Join(",", cfg.Drive.Wheels.Select(w => w.Position)) == "frontleft,frontright,backleft,backright"),
            ("all mecanum, X pattern", cfg.Drive.Wheels.All(w => w.Mecanum) && cfg.Drive.Wheels.Select(w => w.RollerHand).SequenceEqual(new[] { "left", "right", "right", "left" })),
            ("a motor on each wheel axle", cfg.Drive.Wheels.All(w => w.MotorCoupling.StartsWith("direct"))),
            ("arm joint found on the shaft", cfg.Joints.Count == 1 && cfg.Joints[0].Enabled && Math.Abs(cfg.Joints[0].Axis[0]) > 0.99),
            ("arm sweep stops at the base plate", cfg.Joints.Count == 1 && Math.Min(Math.Abs(cfg.Joints[0].Lower ?? 180), Math.Abs(cfg.Joints[0].Upper ?? 180)) < 60),
            ("no failed tests", t.Results.All(r => r.Verdict != Verdict.Fail)),
            ("website folder check passes", check.Ok && check.Wheels == 4),
        };
        foreach (var (name, ok) in expect) Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}");
        foreach (var r in t.Results.Where(r => r.Verdict == Verdict.Fail)) Console.WriteLine($"     failed: {r.Area}: {r.Name} — {r.Detail}");
        Console.WriteLine($"Self-test output: {dir}");
        return expect.All(e => e.Item2) ? 0 : 2;
    }

    static CadCylinder C(double r, Vec3 axis, Vec3 p) => new() { Radius = r, Axis = axis.ToArray(6), Point = p.ToArray(6), Area = 2 * Math.PI * r * 10 };

    public static Mesh Box(Vec3 a, Vec3 b)
    {
        var m = new Mesh();
        Vec3[] c = { new(a.X, a.Y, a.Z), new(b.X, a.Y, a.Z), new(b.X, b.Y, a.Z), new(a.X, b.Y, a.Z), new(a.X, a.Y, b.Z), new(b.X, a.Y, b.Z), new(b.X, b.Y, b.Z), new(a.X, b.Y, b.Z) };
        int[][] f = { new[] { 0, 2, 1, 0, 3, 2 }, new[] { 4, 5, 6, 4, 6, 7 }, new[] { 0, 1, 5, 0, 5, 4 }, new[] { 1, 2, 6, 1, 6, 5 }, new[] { 2, 3, 7, 2, 7, 6 }, new[] { 3, 0, 4, 3, 4, 7 } };
        foreach (var face in f) foreach (var i in face) m.V.Add(c[i]);
        return m;
    }

    public static Mesh Cyl(Vec3 start, Vec3 axis, double r, double len, int seg = 24)
    {
        axis = axis.Normalized();
        var u = (Math.Abs(axis.X) < 0.9 ? Vec3.UnitX : Vec3.UnitY).Cross(axis).Normalized();
        var v = axis.Cross(u);
        var m = new Mesh();
        var end = start + axis * len;
        for (int i = 0; i < seg; i++)
        {
            double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
            var p0 = (u * Math.Cos(a0) + v * Math.Sin(a0)) * r; var p1 = (u * Math.Cos(a1) + v * Math.Sin(a1)) * r;
            m.V.AddRange(new[] { start + p0, start + p1, end + p1 }); m.V.AddRange(new[] { start + p0, end + p1, end + p0 });
            m.V.AddRange(new[] { start, start + p1, start + p0 }); m.V.AddRange(new[] { end, end + p0, end + p1 });
        }
        return m;
    }
}
