using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;

namespace Tessera.Core.Imaging;

public enum ESilhouetteSurface { Auto, Smooth, Flat }

public enum ESilhouetteMethod { Sphere, Puffball, Fan, Facets, Skeleton }

public readonly record struct SilhouettePoint(double X, double Y);

public readonly record struct SilhouetteVector(double X, double Y, double Z)
{
    public static SilhouetteVector operator +(SilhouetteVector a, SilhouetteVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static SilhouetteVector operator -(SilhouetteVector a, SilhouetteVector b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public double Dot(SilhouetteVector other) => X * other.X + Y * other.Y + Z * other.Z;
    public SilhouetteVector Cross(SilhouetteVector other) =>
        new(Y * other.Z - Z * other.Y, Z * other.X - X * other.Z, X * other.Y - Y * other.X);
}

public readonly record struct SilhouetteTriangle(int A, int B, int C, SilhouetteVector Normal);

public sealed record SilhouettePart(
    IReadOnlyList<SilhouetteVector> Vertices, IReadOnlyList<SilhouetteVector> Normals,
    IReadOnlyList<SilhouetteTriangle> Triangles, IReadOnlyList<IReadOnlyList<SilhouettePoint>> Outline,
    ESilhouetteMethod Method, bool Flat, bool Fallback, double Scale, double X, double Y);

public sealed record SilhouetteScene(
    IReadOnlyList<SilhouettePart> Parts, double Width, double Height, SilhouettePoint Pivot, double PixelUnit);

public sealed class SilhouetteMask
{
    public const int MaximumSize = 768;

    internal SilhouetteMask(int width, int height, byte[] pixels)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }
    public int Height { get; }
    internal byte[] Pixels { get; }
    public bool IsEmpty => !Pixels.AsSpan().Contains((byte)1);

    public static bool TryFromGrayscaleBgra32(ReadOnlySpan<byte> pixels, int width, int height,
        [NotNullWhen(true)] out SilhouetteMask? mask, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length != checked(width * height * 4))
            throw new ArgumentException("Expected a complete BGRA32 image.", nameof(pixels));

        mask = null;
        // Validate the full input so resampling cannot hide colored or transparent pixels.
        int stride = width * 4;
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            int row = y * stride;
            for (int offset = row; offset < row + stride; offset += 4)
            {
                uint color = BinaryPrimitives.ReadUInt32LittleEndian(pixels[offset..]);
                uint gray = color & 0xFF;
                if (color != (0xFF000000u | gray * 0x010101u)) return false;
            }
        }

        double scale = Math.Min(1, (double)MaximumSize / Math.Max(width, height));
        int targetWidth = Math.Max(1, (int)Math.Floor(width * scale + .5));
        int targetHeight = Math.Max(1, (int)Math.Floor(height * scale + .5));
        var foreground = new byte[targetWidth * targetHeight];
        for (int y = 0; y < targetHeight; y++)
        {
            token.ThrowIfCancellationRequested();
            int sy = (int)((y + .5) * height / targetHeight);
            for (int x = 0; x < targetWidth; x++)
            {
                int sx = (int)((x + .5) * width / targetWidth);
                byte gray = pixels[sy * stride + sx * 4];
                if (gray != 255) foreground[y * targetWidth + x] = 1;
            }
        }
        mask = new(targetWidth, targetHeight, foreground);
        return true;
    }
}
