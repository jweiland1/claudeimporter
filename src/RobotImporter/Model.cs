using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobotImporter;

/// <summary>What the embedded FreeCAD script writes to parts.json.</summary>
public sealed class ExtractResult
{
    public string Source { get; set; } = "";
    public string Units { get; set; } = "mm";
    public string FreecadVersion { get; set; } = "";
    public List<CadPart> Parts { get; set; } = new();
    [JsonIgnore] public string Folder = "";
}

public sealed class CadPart
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public List<string> Path { get; set; } = new();
    public string Stl { get; set; } = "";
    public int Triangles { get; set; }
    public double Volume { get; set; }
    public double Area { get; set; }
    public double[] BboxMin { get; set; } = new double[3];
    public double[] BboxMax { get; set; } = new double[3];
    public double[] CenterOfMass { get; set; } = new double[3];
    public double[][]? InertiaAxes { get; set; }
    public double[]? InertiaMoments { get; set; }
    public List<CadCylinder> Cylinders { get; set; } = new();

    [JsonIgnore] public Box3 Box => new(Vec3.From(BboxMin), Vec3.From(BboxMax));
    [JsonIgnore] public Vec3 Center => Vec3.From(CenterOfMass);
    /// <summary>Assembly path including the part itself, e.g. "Robot/Drive/Wheel FL/Roller 3".</summary>
    [JsonIgnore] public string FullPath => string.Join("/", Path.Append(Label));
    [JsonIgnore] public string GroupPath => string.Join("/", Path);
}

public sealed class CadCylinder
{
    public double Radius { get; set; }
    public double[] Axis { get; set; } = new double[3];
    public double[] Point { get; set; } = new double[3];
    public double Area { get; set; }
    [JsonIgnore] public Vec3 AxisV => Vec3.From(Axis).Normalized();
    [JsonIgnore] public Vec3 PointV => Vec3.From(Point);
}

// ---------------------------------------------------------------- config file

/// <summary>robot.config.json: written by "init" from what was found in the STEP file, edited by the user, read by "build".</summary>
public sealed class RobotConfig
{
    public string _readme { get; set; } = "Made by RobotImporter. Edit it, then run: RobotImporter build robot.config.json. Lengths are millimetres in the CAD file's own axes; angles are degrees.";
    public string RobotName { get; set; } = "My Robot";
    public string StepFile { get; set; } = "";
    public string FreecadPath { get; set; } = "";
    public string OutputFolder { get; set; } = "";
    public double MeshLinearDeflectionMm { get; set; } = 0.5;
    public double MeshAngularDeflection { get; set; } = 0.35;
    /// <summary>Simplifies the meshes on a grid of this size (mm). 0 keeps every triangle.</summary>
    public double SimplifyGridMm { get; set; } = 1.5;
    public int MaxTrianglesPerLink { get; set; } = 150000;
    /// <summary>"auto" or an axis of the CAD file: +X -X +Y -Y +Z -Z.</summary>
    public string UpAxis { get; set; } = "auto";
    public string ForwardAxis { get; set; } = "auto";
    public double RobotMassKg { get; set; } = 12;
    public DriveConfig Drive { get; set; } = new();
    public MechanismsConfig Mechanisms { get; set; } = new();
    public List<LinkConfig> Links { get; set; } = new();
    public List<JointConfig> Joints { get; set; } = new();
    public List<string> Notes { get; set; } = new();
}

/// <summary>Picking up and shooting game pieces. The game does both with invisible boxes (&lt;collider&gt; tags) run by motors 4 and 5.</summary>
public sealed class MechanismsConfig
{
    public string _help { get; set; } = "pickup: front, back, left, right or none. shoot: front, back, left, right, turret or none. distance: near, medium or far from the raised bin. In the game, R/F run the intake and V/C the shooter.";
    /// <summary>Side of the robot that picks up: front, back, left, right, or none.</summary>
    public string Pickup { get; set; } = "front";
    /// <summary>Where it shoots: front, back, left, right, turret (aims at the closer bin by itself) or none.</summary>
    public string Shoot { get; set; } = "none";
    /// <summary>near, medium or far: how far from the raised bin the shot is aimed for.</summary>
    public string Distance { get; set; } = "medium";
    /// <summary>How many pieces it holds at once (the built-in robots hold 4).</summary>
    public int Holds { get; set; } = 4;
    /// <summary>Parts the importer took for the intake and the shooter (for your information).</summary>
    public List<string> IntakeParts { get; set; } = new();
    public List<string> ShooterParts { get; set; } = new();
}

public sealed class DriveConfig
{
    public string Type { get; set; } = "mecanum";
    public MotorSpec Motor { get; set; } = new();
    public List<WheelConfig> Wheels { get; set; } = new();
}

public sealed class MotorSpec
{
    public string Model { get; set; } = "goBILDA 5203 Yellow Jacket 19.2:1 (312 RPM)";
    public double FreeSpeedRpm { get; set; } = 312;
    public double GearRatio { get; set; } = 19.2;
    public double StallTorqueNm { get; set; } = 2.38;
    public double EncoderTicksPerRev { get; set; } = 537.7;
    /// <summary>What the game's &lt;motor&gt; tag gets: brand number, a whole-number ratio (the game uses int.TryParse) and torque in the game's units. These defaults are what the game has been tested with.</summary>
    public int GameBrand { get; set; } = 3;
    public int GameRatio { get; set; } = 20;
    public double GameTorque { get; set; } = 297.4;
}

public sealed class WheelConfig
{
    /// <summary>frontleft, frontright, backleft or backright: the drive names the game's gamepad code uses.</summary>
    public string Position { get; set; } = "";
    /// <summary>Assembly paths of the parts that make up the wheel (hub, rollers…). They are left out of the meshes: the game draws its own wheels.</summary>
    public List<string> Groups { get; set; } = new();
    public double[] CenterMm { get; set; } = new double[3];
    public double[] Axis { get; set; } = new double[3];
    public double RadiusMm { get; set; }
    public double WidthMm { get; set; }
    public bool Mecanum { get; set; } = true;
    /// <summary>Roller direction seen from above: "left" or "right" handed, or "unknown".</summary>
    public string RollerHand { get; set; } = "unknown";
    /// <summary>Value of the type attribute on the &lt;wheel&gt; tag: "2:0" is the game's mecanum wheel. Never empty.</summary>
    public string GameWheelType { get; set; } = "2:0";
    public string MotorGroup { get; set; } = "";
    public string MotorCoupling { get; set; } = "unknown";
    public bool ReverseMotor { get; set; } = false;
}

public sealed class LinkConfig
{
    public string Name { get; set; } = "";
    /// <summary>Assembly paths (or part paths) whose parts belong to this link. "*" means every part not used elsewhere.</summary>
    public List<string> Groups { get; set; } = new();
}

public sealed class JointConfig
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>revolute, continuous, prismatic or fixed.</summary>
    public string Type { get; set; } = "revolute";
    public string Parent { get; set; } = "base";
    public string Child { get; set; } = "";
    public double[] PivotMm { get; set; } = new double[3];
    public double[] Axis { get; set; } = new double[3];
    /// <summary>Degrees (revolute) or mm (prismatic). null = find the free range by sweeping the joint.</summary>
    public double? Lower { get; set; }
    public double? Upper { get; set; }
    public double EffortNm { get; set; } = 5;
    public double VelocityRadS { get; set; } = 3;
    public string DetectedBy { get; set; } = "";
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };
    public static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException(path + " is empty");
    public static void Save<T>(string path, T value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Options));
}
