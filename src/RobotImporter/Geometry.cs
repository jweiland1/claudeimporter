using System.Globalization;
using System.Text;

namespace RobotImporter;

/// <summary>A 3D vector in double precision. CAD data is in millimetres unless a name says otherwise.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);
    public static readonly Vec3 UnitX = new(1, 0, 0);
    public static readonly Vec3 UnitY = new(0, 1, 0);
    public static readonly Vec3 UnitZ = new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => a * s;
    public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);

    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    public Vec3 Normalized() { var l = Length; return l < 1e-12 ? Zero : this / l; }
    public double this[int i] => i == 0 ? X : i == 1 ? Y : Z;

    public static Vec3 From(double[] a) => a.Length >= 3 ? new(a[0], a[1], a[2]) : Zero;
    public double[] ToArray(int digits = 4) => new[] { Math.Round(X, digits), Math.Round(Y, digits), Math.Round(Z, digits) };

    /// <summary>Rotates this vector about a unit axis by an angle (radians), Rodrigues' formula.</summary>
    public Vec3 RotateAbout(Vec3 axis, double angle)
    {
        double c = Math.Cos(angle), s = Math.Sin(angle);
        return this * c + axis.Cross(this) * s + axis * (axis.Dot(this) * (1 - c));
    }

    /// <summary>Distance from this point to the infinite line through p with unit direction d.</summary>
    public double DistanceToLine(Vec3 p, Vec3 d)
    {
        var v = this - p;
        return (v - d * v.Dot(d)).Length;
    }

    public override string ToString() => string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", X, Y, Z);
}

public struct Box3
{
    public Vec3 Min, Max;
    public bool Empty;
    public static Box3 None => new() { Empty = true, Min = new(double.MaxValue, double.MaxValue, double.MaxValue), Max = new(double.MinValue, double.MinValue, double.MinValue) };
    public Box3(Vec3 min, Vec3 max) { Min = min; Max = max; Empty = false; }
    public void Add(Vec3 p)
    {
        Min = new(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y), Math.Min(Min.Z, p.Z));
        Max = new(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y), Math.Max(Max.Z, p.Z));
        Empty = false;
    }
    public void Add(Box3 b) { if (!b.Empty) { Add(b.Min); Add(b.Max); } }
    public Vec3 Size => Max - Min;
    public Vec3 Center => (Min + Max) * 0.5;
    public bool Contains(Vec3 p, double pad = 0) =>
        p.X >= Min.X - pad && p.X <= Max.X + pad && p.Y >= Min.Y - pad && p.Y <= Max.Y + pad && p.Z >= Min.Z - pad && p.Z <= Max.Z + pad;
    public double DistanceTo(Vec3 p)
    {
        double dx = Math.Max(0, Math.Max(Min.X - p.X, p.X - Max.X));
        double dy = Math.Max(0, Math.Max(Min.Y - p.Y, p.Y - Max.Y));
        double dz = Math.Max(0, Math.Max(Min.Z - p.Z, p.Z - Max.Z));
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}

/// <summary>A triangle mesh. Triangles are stored as three vertices each (STL style).</summary>
public sealed class Mesh
{
    public List<Vec3> V = new(); // 3 per triangle

    public int Triangles => V.Count / 3;

    public Box3 Bounds()
    {
        var b = Box3.None;
        foreach (var p in V) b.Add(p);
        return b;
    }

    public void Append(Mesh m) => V.AddRange(m.V);

    public Mesh Transformed(Func<Vec3, Vec3> f) => new() { V = V.Select(f).ToList() };

    /// <summary>Vertex-clustering simplification: snaps vertices to a grid and drops collapsed triangles.
    /// Cheap and robust; keeps the outline of a part within one grid cell.</summary>
    public Mesh Simplified(double cell)
    {
        if (cell <= 0 || V.Count == 0) return this;
        var sums = new Dictionary<(long, long, long), (Vec3 sum, int n)>();
        (long, long, long) Key(Vec3 p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
        foreach (var p in V)
        {
            var k = Key(p);
            sums[k] = sums.TryGetValue(k, out var s) ? (s.sum + p, s.n + 1) : (p, 1);
        }
        var outMesh = new Mesh();
        var seen = new HashSet<((long, long, long), (long, long, long), (long, long, long))>();
        for (int i = 0; i < V.Count; i += 3)
        {
            var a = Key(V[i]); var b = Key(V[i + 1]); var c = Key(V[i + 2]);
            if (a == b || b == c || a == c) continue;
            // the same triangle can appear from both sides of a thin wall: keep one of each orientation
            if (!seen.Add((a, b, c))) continue;
            Vec3 P((long, long, long) k) { var s = sums[k]; return s.sum / s.n; }
            outMesh.V.Add(P(a)); outMesh.V.Add(P(b)); outMesh.V.Add(P(c));
        }
        return outMesh;
    }

    public static Mesh ReadStl(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var mesh = new Mesh();
        bool ascii = bytes.Length > 5 && Encoding.ASCII.GetString(bytes, 0, 5).Equals("solid", StringComparison.OrdinalIgnoreCase);
        if (ascii && bytes.Length >= 84)
        {
            // Some binary STLs also start with "solid": trust the size check
            uint n = BitConverter.ToUInt32(bytes, 80);
            if (84 + 50L * n == bytes.Length) ascii = false;
        }
        if (ascii)
        {
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (!line.StartsWith("vertex", StringComparison.OrdinalIgnoreCase)) continue;
                var t = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                mesh.V.Add(new(P(t[1]), P(t[2]), P(t[3])));
            }
            mesh.V.RemoveRange(mesh.V.Count - mesh.V.Count % 3, mesh.V.Count % 3);
            return mesh;
        }
        if (bytes.Length < 84) return mesh;
        uint count = BitConverter.ToUInt32(bytes, 80);
        int off = 84;
        for (uint i = 0; i < count && off + 50 <= bytes.Length; i++, off += 50)
            for (int k = 0; k < 3; k++)
            {
                int o = off + 12 + k * 12;
                mesh.V.Add(new(BitConverter.ToSingle(bytes, o), BitConverter.ToSingle(bytes, o + 4), BitConverter.ToSingle(bytes, o + 8)));
            }
        return mesh;
        static double P(string s) => double.Parse(s, CultureInfo.InvariantCulture);
    }

    public void WriteBinaryStl(string path, string header = "RobotImporter")
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        var h = new byte[80];
        Encoding.ASCII.GetBytes(header.Length > 79 ? header[..79] : header).CopyTo(h, 0);
        // a binary STL header must not start with "solid" or some readers take it for ASCII
        if (header.StartsWith("solid", StringComparison.OrdinalIgnoreCase)) h[0] = (byte)'_';
        w.Write(h);
        w.Write((uint)Triangles);
        for (int i = 0; i < V.Count; i += 3)
        {
            var n = (V[i + 1] - V[i]).Cross(V[i + 2] - V[i]).Normalized();
            w.Write((float)n.X); w.Write((float)n.Y); w.Write((float)n.Z);
            for (int k = 0; k < 3; k++) { w.Write((float)V[i + k].X); w.Write((float)V[i + k].Y); w.Write((float)V[i + k].Z); }
            w.Write((ushort)0);
        }
    }
}

/// <summary>A coarse occupancy grid of mesh surfaces, used to find collisions while sweeping a joint.</summary>
public sealed class VoxelGrid
{
    readonly double cell;
    readonly HashSet<(int, int, int)> filled = new();
    public VoxelGrid(double cellMm) { cell = cellMm; }
    public int Count => filled.Count;
    (int, int, int) Key(Vec3 p) => ((int)Math.Floor(p.X / cell), (int)Math.Floor(p.Y / cell), (int)Math.Floor(p.Z / cell));

    /// <summary>Marks every cell a triangle passes through (sampled at half-cell spacing).</summary>
    public void AddMesh(Mesh m)
    {
        for (int i = 0; i < m.V.Count; i += 3)
        {
            Vec3 a = m.V[i], b = m.V[i + 1], c = m.V[i + 2];
            double longest = Math.Max((b - a).Length, Math.Max((c - b).Length, (a - c).Length));
            int steps = Math.Max(1, (int)Math.Ceiling(longest / (cell * 0.5)));
            if (steps > 400) steps = 400;
            for (int u = 0; u <= steps; u++)
                for (int v = 0; v <= steps - u; v++)
                {
                    double fu = (double)u / steps, fv = (double)v / steps;
                    filled.Add(Key(a + (b - a) * fu + (c - a) * fv));
                }
        }
    }
    public bool Hit(Vec3 p) => filled.Contains(Key(p));
}

public static class Num
{
    public static string F(double v, int digits = 6) => (Math.Round(v, digits) + 0.0).ToString("0.######", CultureInfo.InvariantCulture);
    public static string V3(Vec3 v, int digits = 6) => $"{F(v.X, digits)} {F(v.Y, digits)} {F(v.Z, digits)}";
    public static double Deg(double rad) => rad * 180 / Math.PI;
    public static double Rad(double deg) => deg * Math.PI / 180;
}
