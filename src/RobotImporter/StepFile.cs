using System.Text;
using System.Text.RegularExpressions;

namespace RobotImporter;

/// <summary>
/// A small reader for STEP (ISO 10303-21) files. It does not build geometry (FreeCAD does that);
/// it checks that the file is a real STEP file and reads its header, length unit, part names and
/// assembly tree, so the importer can name things and report problems before FreeCAD runs.
/// </summary>
public sealed class StepFile
{
    public string Path = "";
    public string Schema = "";
    public string OriginatingSystem = "";
    public string LengthUnit = "unknown";
    public int EntityCount;
    public int SolidCount;
    public Dictionary<int, string> ProductNames = new();      // product_definition id -> product name
    public List<(int parent, int child, string instance)> Uses = new();

    static readonly Regex EntityRx = new(@"^#(\d+)\s*=\s*([A-Z0-9_]*)\s*\((.*)\)\s*$", RegexOptions.Singleline | RegexOptions.Compiled);

    public static StepFile Read(string path)
    {
        var text = File.ReadAllText(path, Encoding.Latin1);
        if (!text.TrimStart().StartsWith("ISO-10303-21", StringComparison.Ordinal))
            throw new InvalidDataException($"{System.IO.Path.GetFileName(path)} is not a STEP file (it must start with ISO-10303-21). Export the robot from your CAD program as STEP (.step or .stp).");
        var f = new StepFile { Path = path };

        int dataAt = text.IndexOf("DATA;", StringComparison.Ordinal);
        var header = dataAt > 0 ? text[..dataAt] : "";
        var m = Regex.Match(header, @"FILE_SCHEMA\s*\(\s*\(\s*'([^']*)'");
        if (m.Success) f.Schema = m.Groups[1].Value;
        m = Regex.Match(header, @"FILE_NAME\s*\((.*?)\);", RegexOptions.Singleline);
        if (m.Success)
        {
            var args = SplitArgs(m.Groups[1].Value);
            if (args.Count > 5) f.OriginatingSystem = Unquote(args[5]);
        }

        var entities = new Dictionary<int, (string type, string args)>();
        foreach (var stmt in Statements(dataAt > 0 ? text[dataAt..] : text))
        {
            var em = EntityRx.Match(stmt);
            if (!em.Success) { if (stmt.StartsWith('#')) f.EntityCount++; continue; }
            f.EntityCount++;
            entities[int.Parse(em.Groups[1].Value)] = (em.Groups[2].Value, em.Groups[3].Value);
            if (em.Groups[2].Value == "") // complex entity: (A(..) B(..)); look for units inside
            {
                var body = em.Groups[3].Value;
                if (body.Contains("LENGTH_UNIT"))
                {
                    if (body.Contains(".MILLI.") && body.Contains(".METRE.")) f.LengthUnit = "mm";
                    else if (body.Contains(".CENTI.") && body.Contains(".METRE.")) f.LengthUnit = "cm";
                    else if (body.Contains("'INCH'")) f.LengthUnit = "inch";
                    else if (body.Contains(".METRE.")) f.LengthUnit = "m";
                }
            }
        }
        // multi-line simple entities are handled by Statements; count solids
        foreach (var (_, e) in entities)
            if (e.type is "MANIFOLD_SOLID_BREP" or "BREP_WITH_VOIDS") f.SolidCount++;

        string Ref(string a) => a.Trim().TrimStart('#');
        var productOfFormation = new Dictionary<int, string>();
        foreach (var (id, e) in entities)
            if (e.type is "PRODUCT_DEFINITION_FORMATION" or "PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE")
            {
                var a = SplitArgs(e.args);
                if (a.Count >= 3 && int.TryParse(Ref(a[2]), out var pid) && entities.TryGetValue(pid, out var prod))
                {
                    var pa = SplitArgs(prod.args);
                    var name = pa.Count > 1 ? Unquote(pa[1]) : "";
                    if (name == "" && pa.Count > 0) name = Unquote(pa[0]);
                    productOfFormation[id] = name;
                }
            }
        foreach (var (id, e) in entities)
            if (e.type == "PRODUCT_DEFINITION")
            {
                var a = SplitArgs(e.args);
                if (a.Count >= 3 && int.TryParse(Ref(a[2]), out var fid) && productOfFormation.TryGetValue(fid, out var name))
                    f.ProductNames[id] = name;
            }
        foreach (var (_, e) in entities)
            if (e.type == "NEXT_ASSEMBLY_USAGE_OCCURRENCE")
            {
                var a = SplitArgs(e.args);
                if (a.Count >= 5 && int.TryParse(Ref(a[3]), out var p) && int.TryParse(Ref(a[4]), out var c))
                    f.Uses.Add((p, c, Unquote(a[1])));
            }
        return f;
    }

    /// <summary>Top-level product name, a good default robot name.</summary>
    public string RootName()
    {
        var children = Uses.Select(u => u.child).ToHashSet();
        var roots = ProductNames.Keys.Where(k => !children.Contains(k) && Uses.Any(u => u.parent == k)).ToList();
        if (roots.Count == 1) return ProductNames[roots[0]];
        return System.IO.Path.GetFileNameWithoutExtension(Path);
    }

    public string TreeText(int maxLines = 200)
    {
        var sb = new StringBuilder();
        var children = Uses.Select(u => u.child).ToHashSet();
        var roots = ProductNames.Keys.Where(k => !children.Contains(k)).ToList();
        int lines = 0;
        void Walk(int id, int depth)
        {
            if (lines++ > maxLines) return;
            sb.Append(new string(' ', depth * 2)).Append("- ").AppendLine(ProductNames.GetValueOrDefault(id, "#" + id));
            if (depth > 30) return;
            foreach (var u in Uses.Where(u => u.parent == id)) Walk(u.child, depth + 1);
        }
        foreach (var r in roots) Walk(r, 0);
        if (lines > maxLines) sb.AppendLine("  …");
        return sb.ToString();
    }

    /// <summary>Splits the DATA section into statements ending with ';' outside of strings.</summary>
    static IEnumerable<string> Statements(string data)
    {
        var sb = new StringBuilder();
        bool inStr = false;
        for (int i = 0; i < data.Length; i++)
        {
            char c = data[i];
            if (c == '\'') inStr = !inStr; // '' inside a string toggles twice: fine
            if (!inStr && c == '/' && i + 1 < data.Length && data[i + 1] == '*')
            {
                int end = data.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? data.Length : end + 1;
                continue;
            }
            if (!inStr && c == ';') { yield return sb.ToString().Trim(); sb.Clear(); continue; }
            if (!inStr && (c == '\r' || c == '\n')) continue;
            sb.Append(c);
        }
    }

    public static List<string> SplitArgs(string s)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        int depth = 0; bool inStr = false;
        foreach (var c in s)
        {
            if (c == '\'') inStr = !inStr;
            if (!inStr)
            {
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) { list.Add(sb.ToString().Trim()); sb.Clear(); continue; }
            }
            sb.Append(c);
        }
        if (sb.Length > 0 || list.Count > 0) list.Add(sb.ToString().Trim());
        return list;
    }

    static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length >= 2 && s[0] == '\'' && s[^1] == '\'') s = s[1..^1].Replace("''", "'");
        // STEP \X2\....\X0\ unicode escapes
        s = Regex.Replace(s, @"\\X2\\([0-9A-Fa-f]+)\\X0\\", mm =>
        {
            var hex = mm.Groups[1].Value; var sb = new StringBuilder();
            for (int i = 0; i + 4 <= hex.Length; i += 4) sb.Append((char)Convert.ToInt32(hex.Substring(i, 4), 16));
            return sb.ToString();
        });
        return s == "$" ? "" : s;
    }
}
