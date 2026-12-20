using System.Text.RegularExpressions;
using System.Xml;

namespace RobotImporter;

/// <summary>
/// The same checks the website runs when you drop a game folder on configpage.html
/// (readGameFolder and cleanName in robotFiles.mjs, embedded in this program), plus a few more.
/// </summary>
public static class GameFolder
{
    public sealed record Result(string Name, int Wheels, List<string> Parts, double Megabytes, List<string> Problems, List<string> Warnings)
    {
        public bool Ok => Problems.Count == 0;
    }

    /// <summary>Port of cleanName(): the game uses the robot name as a folder name.</summary>
    public static string CleanName(string? name)
    {
        var s = Regex.Replace(name ?? "", "[\\\\/:*?\"<>|.\\x00-\\x1f]+", " ");
        s = Regex.Replace(s, "\\s+", " ").Trim();
        if (s.Length > 40) s = s[..40];
        s = s.Trim();
        return s == "" ? "My Robot" : s;
    }

    public static Result Check(string folder)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : Array.Empty<string>();
        var urdfs = files.Where(f => Path.GetFileName(f).Equals("robotfile.urdf", StringComparison.OrdinalIgnoreCase)).ToList();
        if (urdfs.Count == 0) return new("", 0, new(), 0, new() { "No robotfile.urdf in there." }, warnings);
        if (urdfs.Count > 1) return new("", 0, new(), 0, new() { "That folder holds more than one robot." }, warnings);

        var doc = new XmlDocument();
        try { doc.Load(urdfs[0]); }
        catch (XmlException e) { return new("", 0, new(), 0, new() { "robotfile.urdf is damaged: " + e.Message }, warnings); }
        var robot = doc.DocumentElement;
        if (robot == null || robot.Name != "robot") return new("", 0, new(), 0, new() { "robotfile.urdf has no <robot> element." }, warnings);

        var here = files.Where(f => Path.GetDirectoryName(f) == Path.GetDirectoryName(urdfs[0])).ToDictionary(f => Path.GetFileName(f), f => f);
        var joints = robot.GetElementsByTagName("joint").Cast<XmlElement>().ToList();
        var wheels = joints.Where(j => j["wheel"] != null).Select(j => j["child"]?.GetAttribute("link")).Where(n => n != null).ToHashSet();
        var links = robot.GetElementsByTagName("link").Cast<XmlElement>().Select(l => l.GetAttribute("name")).ToList();
        var all = new HashSet<string>(links);
        foreach (var j in joints) { var c = j["child"]?.GetAttribute("link"); if (!string.IsNullOrEmpty(c)) all.Add(c); }
        var needed = all.Where(l => l != "" && !wheels.Contains(l)).Select(l => l + ".stl").ToList();
        var missing = needed.Where(n => !here.ContainsKey(n)).ToList();
        if (needed.Count == 0) problems.Add("robotfile.urdf has no robot parts in it.");
        if (missing.Count > 0) problems.Add("Missing " + string.Join(", ", missing));

        // ---- extra checks the website doesn't do but the game needs
        if (links.Count != links.Distinct().Count()) problems.Add("Two links have the same name.");
        var children = new Dictionary<string, string>();
        foreach (var j in joints)
        {
            var name = j.GetAttribute("name");
            var p = j["parent"]?.GetAttribute("link"); var c = j["child"]?.GetAttribute("link");
            if (string.IsNullOrEmpty(p) || string.IsNullOrEmpty(c)) { problems.Add($"Joint {name} needs a parent and a child link."); continue; }
            if (!links.Contains(p) || (!links.Contains(c) && j["wheel"] == null)) problems.Add($"Joint {name} names a link that does not exist.");
            if (children.ContainsKey(c)) problems.Add($"Link {c} has two parent joints.");
            children[c] = p;
            var elems = j.ChildNodes.OfType<XmlElement>().ToList();
            if (elems.Count < 2 || elems[1].Name != "child") problems.Add($"Joint {name}: <child> must be the second tag (the game reads it there).");
            if (j["wheel"] != null && j.LastChild is not XmlElement { Name: "wheel" }) problems.Add($"Joint {name}: <wheel> must be the last tag (the game reads it there).");
            if (j["wheel"] is XmlElement w && string.IsNullOrWhiteSpace(w.GetAttribute("type"))) problems.Add($"Joint {name}: the wheel has no type; the game's importer would crash.");
            var type = j.GetAttribute("type");
            if (type is "revolute" or "prismatic")
            {
                var lim = j["limit"];
                if (lim == null) problems.Add($"Joint {name}: a {type} joint needs a <limit>.");
                else if (lim.GetAttribute("lower") == "" && lim.GetAttribute("upper") == "") { /* free spin */ }
                else if (double.TryParse(lim.GetAttribute("lower"), System.Globalization.CultureInfo.InvariantCulture, out var lo)
                      && double.TryParse(lim.GetAttribute("upper"), System.Globalization.CultureInfo.InvariantCulture, out var hi) && lo >= hi)
                    warnings.Add($"Joint {name}: lower limit is not below the upper limit, so it cannot move.");
            }
        }
        var roots = links.Where(l => !children.ContainsKey(l)).ToList(); // wheel links are not declared: the game makes them
        if (roots.Count != 1) problems.Add($"The robot must have exactly one root link; it has {roots.Count} ({string.Join(", ", roots)}).");
        foreach (var l in links)
        {
            var seen = new HashSet<string>(); var n = l;
            while (children.TryGetValue(n, out var p)) { if (!seen.Add(n)) { problems.Add($"Joints form a loop at {l}."); break; } n = p; }
        }
        // ---- the game's drive wiring (same rules as checks.py in the Python Robot Importer)
        var corners = new Dictionary<string, string>();
        foreach (var j in joints.Where(j => j["wheel"] != null))
        {
            var xyz = (j["origin"]?.GetAttribute("xyz") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (xyz.Length != 3) { problems.Add($"Wheel joint {j.GetAttribute("name")} has no origin."); continue; }
            double x = double.Parse(xyz[0], System.Globalization.CultureInfo.InvariantCulture), z = double.Parse(xyz[2], System.Globalization.CultureInfo.InvariantCulture);
            var corner = (z > 0 ? "front" : "back") + (x > 0 ? "Left" : "Right");
            if (corners.ContainsValue(corner)) problems.Add($"Two wheels are at the game's {corner} corner, so their mecanum rollers won't make an X.");
            corners[j.GetAttribute("name")] = corner;
        }
        var motors = robot.GetElementsByTagName("motor").Cast<XmlElement>().ToList();
        foreach (var (mname, index) in Builder.DriveSlot)
        {
            var m = motors.FirstOrDefault(e => e.GetAttribute("name") == mname);
            if (m == null) { if (wheels.Count > 0) problems.Add($"The {mname} drive motor is missing."); continue; }
            var pw = (m["powered"]?.GetAttribute("joints") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (m.GetAttribute("index") != index.ToString()) problems.Add($"The {mname} motor is in slot {m.GetAttribute("index")} instead of {index}.");
            if (pw.Length != 3) { problems.Add($"The {mname} motor's powered joints can't be read."); continue; }
            if (corners.GetValueOrDefault(pw[0]) != mname) problems.Add($"The {mname} motor turns the wrong wheel.");
            if (pw[1] != (mname.EndsWith("Right") ? "-" : "+")) problems.Add($"The {mname} motor turns the wrong way.");
        }
        foreach (var m in motors)
            if (!int.TryParse(m.GetAttribute("ratio"), out _)) problems.Add($"Motor {m.GetAttribute("name")}: ratio must be a whole number.");
        var slots = motors.Select(m => m.GetAttribute("index")).ToList();
        if (slots.Count != slots.Distinct().Count()) problems.Add("Two motors share a slot, so one control would run both.");
        // ---- pick-up and shooting boxes (rules from mechanisms.py)
        var motorNames = motors.Select(m => m.GetAttribute("name")).ToHashSet();
        foreach (var c in robot.GetElementsByTagName("collider").Cast<XmlElement>())
        {
            var cn = c.GetAttribute("name");
            var pl = c["parent"]?.GetAttribute("link");
            if (string.IsNullOrEmpty(pl) || !links.Contains(pl)) problems.Add($"Collider {cn}: its parent link doesn't exist.");
            var sc = (c["origin"]?.GetAttribute("scale") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (sc.Length != 3 || sc.Any(v => !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) || d <= 0))
                problems.Add($"Collider {cn}: <origin> needs a scale with three sizes in mm.");
            var tags = c.ChildNodes.OfType<XmlElement>().Select(e => e.Name).ToList();
            int si = tags.IndexOf("store"), ii = tags.IndexOf("intake");
            if (ii >= 0 && (si < 0 || si > ii)) problems.Add($"Collider {cn}: <store> must come before <intake>, or the game holds only one piece.");
            foreach (var cond in c.GetElementsByTagName("condition").Cast<XmlElement>())
            {
                if (!cond.HasAttribute("condition")) problems.Add($"Collider {cn}: a <condition> has no condition attribute; the robot won't open.");
                if (cond.GetAttribute("type") == "motor" && !motorNames.Contains(cond.GetAttribute("name")))
                    problems.Add($"Collider {cn}: it is run by motor \"{cond.GetAttribute("name")}\", which the robot doesn't have.");
            }
        }
        if (here.Keys.Any(k => Regex.IsMatch(k, @"^unitycomp_\d+cm\d+\.stl$", RegexOptions.IgnoreCase)))
            problems.Add("The folder has unitycomp_NcmM.stl colour meshes; they make the game's importer crash. Delete them.");

        long bytes = 0;
        double lowest = double.MaxValue;
        foreach (var n in needed.Where(here.ContainsKey))
        {
            var fi = new FileInfo(here[n]);
            bytes += fi.Length;
            if (fi.Length < 84) { problems.Add($"{n} is empty."); continue; }
            var mesh = Mesh.ReadStl(here[n]);
            if (mesh.Triangles == 0) problems.Add($"{n} has no triangles.");
            else lowest = Math.Min(lowest, mesh.V.Min(v => v.Y));
        }
        if (lowest < -10) problems.Add($"Parts of the robot are {-lowest:0} mm below the floor. It may be upside down.");
        if (bytes > 60e6) warnings.Add($"The meshes are {bytes / 1e6:0} MB. The browser stores them as text: raise simplifyGridMm to make them smaller.");
        if (wheels.Count != 4) warnings.Add($"The robot has {wheels.Count} wheels; the game's mecanum drive expects 4.");
        return new(CleanName(robot.GetAttribute("name")), wheels.Count, needed, bytes / 1e6, problems, warnings);
    }
}
