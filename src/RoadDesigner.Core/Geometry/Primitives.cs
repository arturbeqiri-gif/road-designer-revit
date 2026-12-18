using System.Text.Json.Serialization;
namespace RoadDesigner.Core.Geometry;

public readonly record struct V2(double X, double Y)
{
    public override string ToString()=>FormattableString.Invariant($"({X:F6}, {Y:F6})");
    public static V2 operator +(V2 a, V2 b) => new(a.X + b.X, a.Y + b.Y);
    public static V2 operator -(V2 a, V2 b) => new(a.X - b.X, a.Y - b.Y);
    public static V2 operator *(V2 a, double s) => new(a.X * s, a.Y * s);
    [JsonIgnore] public double Length => Math.Sqrt(X * X + Y * Y);
    [JsonIgnore] public V2 Unit => Length > 1e-12 ? this * (1 / Length) : throw new ArgumentException("Zero direction.");
    [JsonIgnore] public V2 Left => new(-Y, X);
    public double Cross(V2 b) => X * b.Y - Y * b.X;
    public double Dot(V2 b) => X * b.X + Y * b.Y;
}
public readonly record struct V3(double X, double Y, double Z)
{
    public override string ToString()=>FormattableString.Invariant($"({X:F6}, {Y:F6}, {Z:F6})");
    [JsonIgnore] public V2 XY => new(X, Y);
    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    [JsonIgnore] public double Length => Math.Sqrt(Dot(this));
}
public static class Metric
{
    public const double FeetPerMetre = 1 / 0.3048;
    public static double ToFeet(double m) => m * FeetPerMetre;
    public static double ToMetres(double ft) => ft / FeetPerMetre;
    public static string Station(double value)
    {
        var mm = (long)Math.Round(Math.Abs(value) * 1000, MidpointRounding.AwayFromZero);
        return $"{(value < 0 ? "-" : "")}{mm / 1_000_000}+{(mm % 1_000_000) / 1000:000}{(mm % 1000 == 0 ? "" : $".{mm % 1000:000}")}";
    }
    public static void RequireFinite(params double[] numbers)
    {
        if (numbers.Any(x => !double.IsFinite(x))) throw new ArgumentException("All numeric values must be finite.");
    }
}
