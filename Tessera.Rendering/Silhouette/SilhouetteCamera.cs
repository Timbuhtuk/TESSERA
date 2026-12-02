using System.Windows.Media.Media3D;
using Tessera.Core.Imaging;

namespace Tessera.Rendering;

public enum ESilhouetteView { Front, Side, Top, Angled }

public static class SilhouetteCamera
{
    public static Quaternion Preset(ESilhouetteView view) => view switch
    {
        ESilhouetteView.Front => Quaternion.Identity,
        ESilhouetteView.Side => new Quaternion(new Vector3D(0, 1, 0), -90),
        ESilhouetteView.Top => new Quaternion(new Vector3D(1, 0, 0), 90),
        _ => Turn(new Quaternion(new Vector3D(0, 1, 0), -40), new Vector3D(1, 0, 0), 12)
    };

    public static Quaternion Turn(Quaternion orientation, Vector3D axis, double degrees)
    {
        Quaternion rotated = new Quaternion(axis, degrees) * orientation;
        rotated.Normalize();
        return rotated;
    }

    public static Quaternion Drag(Quaternion orientation, SilhouettePoint start, SilhouettePoint end)
    {
        Vector3D a = ProjectPointer(start), b = ProjectPointer(end);
        Vector3D cross = Vector3D.CrossProduct(a, b);
        var drag = new Quaternion(cross.X, cross.Y, cross.Z, 1 + Vector3D.DotProduct(a, b));
        Quaternion rotated = drag * orientation;
        rotated.Normalize();
        return rotated;
    }

    private static Vector3D ProjectPointer(SilhouettePoint point)
    {
        // Continue onto a hyperbolic sheet outside the virtual trackball.
        double radius = double.Hypot(point.X, point.Y);
        double z = radius <= Math.Sqrt(.5) ? Math.Sqrt(1 - radius * radius) : .5 / radius;
        var vector = new Vector3D(point.X, point.Y, z);
        vector.Normalize();
        return vector;
    }

    internal static (SilhouetteVector Right, SilhouetteVector Up, SilhouetteVector Toward) Basis(Quaternion orientation)
    {
        double x = orientation.X, y = orientation.Y, z = orientation.Z, w = orientation.W;
        return (
            new(1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)),
            new(2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)),
            new(2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)));
    }
}
