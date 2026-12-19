using System.Text;

namespace RobotImporter;

public static class Program
{
    const string Usage = """
        RobotImporter: turns a robot's STEP file into a game folder for the Virtual Robot Simulator
        (https://robotimporter.vrobotsim.online/configpage.html → "Choose the folder it made").

        Usage:
          RobotImporter <robot.step>                Do everything: read, find wheels/motors/joints, write the config, build, test.
          RobotImporter init  <robot.step>          Read the STEP file and write robot.config.json (no game folder yet).
          RobotImporter build <robot.config.json>   Build and test the game folder from an edited config.
          RobotImporter check <game folder>         Run the website's folder checks on a game folder.
          RobotImporter inspect <robot.step>        Show the STEP file's parts and assemblies (no FreeCAD needed).
          RobotImporter selftest                    Build and test a made-up mecanum robot (no FreeCAD needed).

        Options:
          --name "Robot Name"     name shown in the game (default: the STEP file's top assembly)
          --out <folder>          where to put the work folder (default: next to the STEP file)
          --freecad <path>        FreeCADCmd(.exe) to use (default: searched for; or set FREECAD_CMD)

        Needs FreeCAD 0.21 or newer to read STEP geometry: https://www.freecad.org/downloads.php
        """;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try { return Run(args); }
        catch (Exception e) when (e is FileNotFoundException or InvalidDataException or FormatException or InvalidOperationException or IOException)
        {
            Console.Error.WriteLine("ERROR: " + e.Message);
            return 1;
        }
    }

    static int Run(string[] args)
    {
        var opts = new Dictionary<string, string>();
        var pos = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--") && i + 1 < args.Length) opts[args[i][2..]] = args[++i];
            else if (args[i] is "-h" or "--help" or "/?") { Console.WriteLine(Usage); return 0; }
            else pos.Add(args[i]);
        }
        if (pos.Count == 0) { Console.WriteLine(Usage); return 0; }
        string cmd = pos[0].ToLowerInvariant();
        if (cmd is "init" or "build" or "check" or "inspect" or "run") { if (pos.Count < 2) { Console.WriteLine(Usage); return 1; } }
        else if (cmd == "selftest") return SelfTest.Run();
        else { pos.Insert(0, "run"); cmd = "run"; }

        string target = pos[1];
        switch (cmd)
        {
            case "inspect":
            {
                var s = StepFile.Read(target);
                Console.WriteLine($"{Path.GetFileName(target)}: {s.Schema}, made by {(s.OriginatingSystem == "" ? "unknown" : s.OriginatingSystem)}, units {s.LengthUnit}");
                Console.WriteLine($"{s.EntityCount:N0} entities, {s.SolidCount} solids, {s.ProductNames.Count} parts/assemblies");
                Console.WriteLine(s.TreeText());
                return 0;
            }
            case "check":
            {
                var r = GameFolder.Check(target);
                PrintCheck(r);
                return r.Ok ? 0 : 2;
            }
            case "init":
            {
                var (cfg, path) = Init(target, opts, overwrite: true);
                Console.WriteLine($"Wrote {path}. Look it over, then run: RobotImporter build \"{path}\"");
                return 0;
            }
            case "build":
                return Build(target, opts);
            default: // run
            {
                var work = WorkFolder(target, opts);
                var cfgPath = Path.Combine(work, "robot.config.json");
                if (File.Exists(cfgPath)) Console.WriteLine($"Using the existing {cfgPath} (delete it to start over).");
                else Init(target, opts, overwrite: false);
                return Build(cfgPath, opts);
            }
        }
    }

    static string WorkFolder(string step, Dictionary<string, string> opts)
    {
        var root = opts.TryGetValue("out", out var o) ? o : Path.GetDirectoryName(Path.GetFullPath(step))!;
        var dir = Path.Combine(root, Path.GetFileNameWithoutExtension(step) + " import");
        Directory.CreateDirectory(dir);
        return dir;
    }

    static (RobotConfig, string) Init(string step, Dictionary<string, string> opts, bool overwrite)
    {
        if (!File.Exists(step)) throw new FileNotFoundException("No such file: " + step);
        var info = StepFile.Read(step);
        Console.WriteLine($"STEP file: {info.SolidCount} solids, {info.ProductNames.Count} parts/assemblies, units {info.LengthUnit}, from {(info.OriginatingSystem == "" ? "unknown CAD" : info.OriginatingSystem)}");
        if (info.SolidCount == 0) Console.WriteLine("WARNING: the STEP file has no solid bodies listed; FreeCAD may find only surfaces.");
        var work = WorkFolder(step, opts);
        var seed = new RobotConfig();
        if (opts.TryGetValue("freecad", out var fc)) seed.FreecadPath = fc;
        var cad = FreeCad.Extract(step, Path.Combine(work, "extracted"), seed, Console.WriteLine);
        var analyzer = new Analyzer(cad, Console.WriteLine);
        var name = opts.TryGetValue("name", out var n) ? n : info.RootName();
        var cfg = analyzer.MakeConfig(step, GameFolder.CleanName(name), work);
        cfg.FreecadPath = seed.FreecadPath;
        var path = Path.Combine(work, "robot.config.json");
        Json.Save(path, cfg);
        Console.WriteLine($"Wheels: {string.Join(", ", cfg.Drive.Wheels.Select(w => $"{w.Position} (r {w.RadiusMm:0.#} mm, {(w.Mecanum ? "mecanum " + w.RollerHand : "plain")}, motor: {(w.MotorGroup == "" ? "none found" : w.MotorGroup.Split('/').Last())})"))}");
        Console.WriteLine($"Joints: {(cfg.Joints.Count == 0 ? "none found" : string.Join(", ", cfg.Joints.Select(j => $"{j.Name} ({j.Type}{(j.Enabled ? "" : ", disabled")})")))}");
        foreach (var note in cfg.Notes) Console.WriteLine("  * " + note);
        Console.WriteLine("Config: " + path);
        return (cfg, path);
    }

    static int Build(string cfgPath, Dictionary<string, string> opts)
    {
        var cfg = Json.Load<RobotConfig>(cfgPath);
        if (opts.TryGetValue("freecad", out var fc)) cfg.FreecadPath = fc;
        if (opts.TryGetValue("name", out var n)) cfg.RobotName = n;
        var work = Path.GetDirectoryName(Path.GetFullPath(cfgPath))!;
        if (string.IsNullOrWhiteSpace(cfg.OutputFolder)) cfg.OutputFolder = work;
        var cad = FreeCad.Extract(cfg.StepFile, Path.Combine(work, "extracted"), cfg, Console.WriteLine);

        Console.WriteLine("Building links and joints…");
        var b = new Builder(cfg, cad, Console.WriteLine);
        b.Build();
        Console.WriteLine("Testing joints, wheels, motors and the gamepad drive…");
        var t = new RobotTests(b, cfg);
        t.RunAll();
        var folder = b.Write();
        var check = GameFolder.Check(folder);
        Json.Save(cfgPath, cfg); // keeps the joint limits the sweep found
        var report = Report.Write(Path.Combine(work, "report.md"), cfg, b, t, check, folder);

        Console.WriteLine();
        foreach (var r in t.Results) Console.WriteLine($"  [{r.Verdict.ToString().ToUpperInvariant(),-4}] {r.Area}: {r.Name} — {r.Detail}");
        PrintCheck(check);
        int fails = t.Results.Count(r => r.Verdict == Verdict.Fail) + check.Problems.Count;
        Console.WriteLine();
        Console.WriteLine($"Game folder: {folder}");
        Console.WriteLine($"Report:      {report}");
        Console.WriteLine(fails == 0
            ? "All tests passed. Open https://robotimporter.vrobotsim.online/configpage.html, choose the game folder, press Import, and drive it with a gamepad."
            : $"{fails} test(s) failed: see the report, fix robot.config.json, and run build again.");
        return fails == 0 ? 0 : 2;
    }

    static void PrintCheck(GameFolder.Result r)
    {
        Console.WriteLine(r.Ok
            ? $"  [PASS] Website folder check: \"Ready: {r.Wheels} wheels, {r.Megabytes:0.0} MB\" (robot name \"{r.Name}\", {r.Parts.Count} part files)"
            : "  [FAIL] Website folder check: " + string.Join(" ", r.Problems));
        foreach (var w in r.Warnings) Console.WriteLine("  [WARN] Website folder check: " + w);
    }
}
