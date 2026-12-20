using System.Text;

namespace RobotImporter;

/// <summary>
/// Picking up and shooting, the way the game does them (a port of mechanisms.py in VRS-RobotImporter).
/// The game doesn't simulate rollers or flywheels. A robot picks up with an invisible box: while the intake motor
/// runs, any game piece touching the box is held. It shoots by pushing held pieces out of a second box, along that
/// box's forward axis. So two boxes and two motors are all it takes, and the robot's size says where the boxes go.
/// </summary>
public static class Mechanisms
{
    public static readonly string[] Sides = { "front", "back", "left", "right" };
    public const string Turret = "turret";
    /// <summary>Metres from the middle of the robot to the hive. "medium" is where the robot starts, facing its raised bin.</summary>
    public static readonly Dictionary<string, double> Distances = new() { ["near"] = 0.65, ["medium"] = 1.03, ["far"] = 1.5 };
    public const int IntakeSlot = 4, ShooterSlot = 5; // the game runs slot 4 with R / F and slot 5 with V / C

    // millimetres
    public const double ReachOut = 130, ReachIn = 80, IntakeHeight = 200, AboveRobot = 60;
    public const double WheelRadius = 48, WheelHalfWidth = 20;

    // the raised bin in BioBuzz, metres; and the game's own physics numbers
    public const double LipHeight = 1.343, TopHeight = 1.657, TopSetback = 0.183, BinWidth = 0.42;
    public const double Peak = 1.61, OverLip = 0.24;
    public const double PollenMass = 0.002973, Gravity = 9.81, Drag = 0.09, Tick = 0.01, BallRadius = 0.036;

    /// <summary>A point in the frame these boxes are worked out in: +X left, +Y up, +Z front, mm. From the robot frame (X forward, Y left, Z up).</summary>
    public static Vec3 Luf(Vec3 r) => new(r.Y, r.Z, r.X);

    /// <summary>(centre, size) of a pick-up box along one whole side of the robot. lo/hi are the robot's corners in the LUF frame.</summary>
    public static (Vec3 centre, Vec3 size) IntakeBox(Vec3 lo, Vec3 hi, string side)
    {
        double[] l = { lo.X, lo.Y, lo.Z }, h = { hi.X, hi.Y, hi.Z };
        int k = side is "left" or "right" ? 0 : 2;
        if (side is "left" or "front") { l[k] = h[k] - ReachIn; h[k] = h[k] + ReachOut; }
        else { h[k] = l[k] + ReachIn; l[k] = l[k] - ReachOut; }
        l[1] = 0; h[1] = IntakeHeight;
        var a = new Vec3(l[0], l[1], l[2]); var b = new Vec3(h[0], h[1], h[2]);
        return ((a + b) / 2, b - a);
    }

    /// <summary>(distance, height) of a ball at every game tick until it falls to the height `until`.</summary>
    public static List<(double x, double y)> Fly(double across, double up, double height, double until)
    {
        double x = 0, y = height;
        var path = new List<(double, double)> { (0, height) };
        while ((up > 0 || y > until) && path.Count < 100000)
        {
            up -= Gravity * Tick; across *= 1 - Drag * Tick; up *= 1 - Drag * Tick;
            x += across * Tick; y += up * Tick; path.Add((x, y));
        }
        return path;
    }

    /// <summary>(speed m/s, angle °) of a shot from `height` that drops into the raised bin `distance` away (metres).</summary>
    public static (double speed, double angle) Lob(double distance, double height)
    {
        double peak = Math.Max(Peak, height + 0.1), slow = 0, fast = 10, up = 5;
        for (int i = 0; i < 30; i++)
        {
            up = (slow + fast) / 2;
            if (Fly(0, up, height, peak).Max(p => p.y) < peak) slow = up; else fast = up;
        }
        double across = distance / Fly(1, up, height, LipHeight + OverLip)[^1].x; // distance grows in step with speed
        return (Math.Sqrt(across * across + up * up), Math.Atan2(up, across) * 180 / Math.PI);
    }

    /// <summary>Quaternion (x y z w) that points a box's forward axis to `side`, tilted `angle` degrees up.</summary>
    public static double[] Aim(string side, double angle)
    {
        double turn = (side switch { "front" => 180, "left" => 90, "back" => 0, _ => 270 }) * Math.PI / 180 / 2;
        double tilt = -angle * Math.PI / 180 / 2;
        return new[] { Math.Cos(turn) * Math.Sin(tilt), Math.Sin(turn) * Math.Cos(tilt), -Math.Sin(turn) * Math.Sin(tilt), Math.Cos(turn) * Math.Cos(tilt) };
    }

    /// <summary>The box's forward axis in its own frame (+X left, +Y up, +Z back).</summary>
    public static Vec3 Forward(double[] q)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        return new Vec3(2 * (x * z + w * y), 2 * (y * z - w * x), 1 - 2 * (x * x + y * y));
    }

    /// <summary>Does a shot from `height` (m) at this speed and angle go into the raised bin `distance` (m) away, clear of both edges?</summary>
    public static bool Scores(double distance, double height, double speed, double angleDeg, out string why)
    {
        double a = angleDeg * Math.PI / 180;
        var path = Fly(speed * Math.Cos(a), speed * Math.Sin(a), height, 1.2);
        int top = 0; for (int i = 1; i < path.Count; i++) if (path[i].y > path[top].y) top = i;
        double ex = TopSetback, ey = TopHeight - LipHeight, size = Math.Sqrt(ex * ex + ey * ey);
        for (int i = top; i < path.Count; i++)
        {
            double dx = path[i].x - distance, dy = path[i].y - LipHeight;
            double across = (dx * ey - dy * ex) / size;
            if (across <= 0) continue;
            double along = (dx * ex + dy * ey) / size;
            bool ok = along > BallRadius && along < size - BallRadius;
            why = ok ? $"enters the bin opening {along * 100:0} cm up its {size * 100:0} cm face" :
                along <= BallRadius ? "hits the lip of the bin" : "flies over the top of the bin";
            return ok;
        }
        why = "falls short of the bin";
        return false;
    }

    public sealed record Box(string Name, Vec3 Centre, Vec3 Size, double[] Rotation, string Inner);

    public sealed class Plan
    {
        public string Pickup = "none", Shoot = "none", Distance = "medium";
        public Vec3 Lo, Hi;                 // robot corners, LUF mm
        public Box? Intake, Shooter;
        public double ShotSpeed, ShotAngle, ShotPush, LaunchHeightM;
        public List<string> Motors = new(); // XML
        public List<string> Problems = new();
    }

    /// <summary>Works out the boxes and motors. `points` are robot-frame mm points of every shape; `wheelCentres` are the wheel joint origins (robot frame, mm).</summary>
    public static Plan Make(MechanismsConfig m, IEnumerable<Vec3> points, IEnumerable<Vec3> wheelCentres, Func<string, int, string> motorXml)
    {
        var p = new Plan { Pickup = (m.Pickup ?? "none").ToLowerInvariant(), Shoot = (m.Shoot ?? "none").ToLowerInvariant(), Distance = (m.Distance ?? "medium").ToLowerInvariant() };
        if (p.Pickup != "none" && !Sides.Contains(p.Pickup)) { p.Problems.Add($"mechanisms.pickup \"{m.Pickup}\" must be front, back, left, right or none"); p.Pickup = "none"; }
        if (p.Shoot != "none" && p.Shoot != Turret && !Sides.Contains(p.Shoot)) { p.Problems.Add($"mechanisms.shoot \"{m.Shoot}\" must be front, back, left, right, turret or none"); p.Shoot = "none"; }
        if (!Distances.ContainsKey(p.Distance)) { p.Problems.Add($"mechanisms.distance \"{m.Distance}\" must be near, medium or far"); p.Distance = "medium"; }
        if (p.Pickup == "none")
        {
            if (p.Shoot != "none") p.Problems.Add("A robot that shoots must also pick up: set mechanisms.pickup.");
            p.Shoot = "none";
            return p;
        }

        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        void Add(Vec3 v) { minX = Math.Min(minX, v.X); minY = Math.Min(minY, v.Y); minZ = Math.Min(minZ, v.Z); maxX = Math.Max(maxX, v.X); maxY = Math.Max(maxY, v.Y); maxZ = Math.Max(maxZ, v.Z); }
        foreach (var r in points) Add(Luf(r));
        var ws = new Vec3(WheelHalfWidth, WheelRadius, WheelRadius);
        foreach (var w in wheelCentres) { var c = Luf(w); Add(c - ws); Add(c + ws); }
        p.Lo = new Vec3(minX, minY, minZ); p.Hi = new Vec3(maxX, maxY, maxZ);

        p.Motors.Add(motorXml("intake", IntakeSlot));
        if (p.Shoot != "none") p.Motors.Add(motorXml("shooter", ShooterSlot));

        var (ic, isz) = IntakeBox(p.Lo, p.Hi, p.Pickup);
        // <store> has to come first, or the game holds one piece whatever the limit says
        p.Intake = new Box("Intake", ic, isz, new double[] { 0, 0, 0, 1 },
            $"\t\t<store limit=\"{m.Holds}\" type=\"pile\" stack_direction=\"0 60 0\"/>\n" +
            "\t\t<intake delay=\"0.2\">\n\t\t\t<condition type=\"motor\" name=\"intake\" condition=\"=\" pow_pos=\"1\"/>\n\t\t</intake>\n");

        if (p.Shoot != "none")
        {
            double top = p.Hi.Y + AboveRobot;
            p.LaunchHeightM = top / 1000;
            var (speed, angle) = Lob(Distances[p.Distance], top / 1000);
            p.ShotSpeed = speed; p.ShotAngle = angle;
            string side;
            double push = speed;
            if (p.Shoot == Turret)
            {
                // pushing backwards out of a box that points down tells the (patched) game to add the sideways push itself
                push = -speed * Math.Sin(angle * Math.PI / 180); side = "front"; angle = -90;
            }
            else side = p.Shoot;
            p.ShotPush = push * PollenMass;
            p.Shooter = new Box("Shooter", new Vec3(0, top, 0), new Vec3(50, 50, 50), Aim(side, angle),
                $"\t\t<output delay=\"0.5\" velocity=\"{p.ShotPush.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture)} 0 0\" velocityMotor=\"\">\n" +
                "\t\t\t<condition type=\"motor\" name=\"shooter\" condition=\"=\" pow_pos=\"1\"/>\n\t\t</output>\n");
        }
        return p;
    }

    static string N(double v) => Num.F(Math.Round(v, 5), 5);

    /// <summary>The &lt;collider&gt; tags. Boxes use a different frame from the shapes and wheels: the back is +Z in both, but here left is +X.</summary>
    public static string Xml(Plan p)
    {
        var sb = new StringBuilder();
        foreach (var b in new[] { p.Intake, p.Shooter })
        {
            if (b == null) continue;
            sb.Append($"\t<collider name=\"{b.Name}\" group=\"0\">\n\t\t<parent link=\"unitycomp_0\"/>\n");
            sb.Append($"\t\t<origin xyz=\"{N(b.Centre.X)} {N(b.Centre.Y)} {N(-b.Centre.Z)}\" rpy=\"{string.Join(" ", b.Rotation.Select(N))}\" scale=\"{N(b.Size.X)} {N(b.Size.Y)} {N(b.Size.Z)}\"/>\n");
            sb.Append(b.Inner);
            sb.Append("\t</collider>\n");
        }
        return sb.ToString();
    }
}
