using System.Buffers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Tessera.Core.Imaging;
using Color = System.Windows.Media.Color;
using Vector = Tessera.Core.Imaging.SilhouetteVector;

namespace Tessera.Rendering;

public static class SilhouetteRenderer
{
    private static readonly (int X, int Y)[] Neighbors = [(-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)];

    public static BitmapSource Render(SilhouetteScene scene, int width, int height, Quaternion orientation,
        double thickness, double zoom, Color color, bool frontView, CancellationToken token = default)
    {
        var pixels = new uint[checked(width * height)];
        var depths = ArrayPool<float>.Shared.Rent(pixels.Length);
        try
        {
            depths.AsSpan(0, pixels.Length).Fill(float.NegativeInfinity);
            Draw(scene, width, height, orientation, thickness, zoom, color, frontView, pixels, depths, token);
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, checked(width * 4));
            bitmap.Freeze();
            return bitmap;
        }
        finally { ArrayPool<float>.Shared.Return(depths); }
    }

    private static void Draw(SilhouetteScene scene, int width, int height, Quaternion orientation,
        double thickness, double zoom, Color color, bool frontView, uint[] pixels, float[] depths, CancellationToken token)
    {
        var palette = MaterialPalette(color);
        double fit = Math.Min(width * .78 / scene.Width, height * .734 / scene.Height);
        double scale = fit * zoom;
        var (right, up, toward) = SilhouetteCamera.Basis(orientation);
        var (pivotX, pivotY) = scene.Pivot;
        double anchorX = width / 2.0 + pivotX * fit;
        double anchorY = height / 2.0 - pivotY * fit;

        foreach (var part in scene.Parts)
        {
            token.ThrowIfCancellationRequested();
            var projected = new Vector[part.Vertices.Count];
            var lit = part.Flat ? [] : new double[part.Vertices.Count];
            for (int q = 0; q < projected.Length; q++)
            {
                var (x, y, z) = part.Vertices[q];
                var point = new Vector(part.X + x * part.Scale - pivotX, part.Y + y * part.Scale - pivotY, z * part.Scale * thickness);
                projected[q] = new(anchorX + scale * right.Dot(point), anchorY - scale * up.Dot(point), toward.Dot(point));
                if (!part.Flat) lit[q] = Brightness(part.Normals[q]);
            }
            foreach (var triangle in part.Triangles)
            {
                var (ai, bi, ci, normal) = triangle;
                Vector a = projected[ai], b = projected[bi], c = projected[ci];
                Vector ab = b - a, ac = c - a;
                double area = ab.X * ac.Y - ab.Y * ac.X;
                if (area >= -1e-9) continue;
                double inverseArea = 1 / area;
                double lighting = part.Flat ? Brightness(normal) : lit[ai];
                double lightB = part.Flat ? 0 : lit[bi] - lighting;
                double lightC = part.Flat ? 0 : lit[ci] - lighting;
                int x0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X)) - .5));
                int x1 = Math.Min(width - 1, (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) - .5));
                int y0 = Math.Max(0, (int)Math.Ceiling(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - .5));
                int y1 = Math.Min(height - 1, (int)Math.Floor(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - .5));
                for (int y = y0; y <= y1; y++)
                {
                    if ((y & 31) == 0) token.ThrowIfCancellationRequested();
                    double dy = y + .5 - a.Y;
                    for (int x = x0; x <= x1; x++)
                    {
                        double dx = x + .5 - a.X;
                        double u = (dx * ac.Y - dy * ac.X) * inverseArea;
                        double v = (ab.X * dy - ab.Y * dx) * inverseArea;
                        if (u < -1e-9 || v < -1e-9 || u + v > 1 + 1e-9) continue;
                        double z = a.Z + u * ab.Z + v * ac.Z;
                        int index = y * width + x;
                        if (z <= depths[index]) continue;
                        depths[index] = (float)z;
                        pixels[index] = Tint(palette, lighting + u * lightB + v * lightC);
                    }
                }
            }
        }
        // In the front view the vector outline preserves coverage at the source pixel centers.
        if (frontView) ConstrainToSilhouette(scene, anchorX - pivotX * scale, anchorY + pivotY * scale,
            scale, width, height, pixels, depths, palette, token);

        double Brightness(Vector normal)
        {
            normal = new(normal.X, normal.Y, normal.Z / thickness);
            double length = normal.Length;
            if (length == 0) return .26;
            double x = right.Dot(normal), y = up.Dot(normal), z = toward.Dot(normal);
            double direct = Math.Max(0, (-.66 * x + .68 * y + .32 * z) / length);
            double fill = Math.Max(0, (.60 * x - .33 * y + .73 * z) / length);
            return .11 + .83 * direct + .12 * fill;
        }
    }

    private static void ConstrainToSilhouette(SilhouetteScene scene, double originX, double originY, double scale,
        int width, int height, uint[] pixels, float[] depths, uint[] palette, CancellationToken token)
    {
        var crossings = new List<double>?[height];
        int reach = Math.Clamp((int)Math.Ceiling(3 * scale * scene.PixelUnit), 6, 30);
        foreach (var part in scene.Parts)
        foreach (var loop in part.Outline)
        {
            for (int q = 0; q < loop.Count; q++)
            {
                var a = Project(loop[q]);
                var b = Project(loop[(q + 1) % loop.Count]);
                int first = Math.Max(0, (int)Math.Ceiling(Math.Min(a.Y, b.Y) - .5));
                int end = Math.Min(height, (int)Math.Ceiling(Math.Max(a.Y, b.Y) - .5));
                for (int y = first; y < end; y++)
                    (crossings[y] ??= []).Add(a.X + (b.X - a.X) * (y + .5 - a.Y) / (b.Y - a.Y));
            }

            SilhouettePoint Project(SilhouettePoint p) =>
                new(originX + (part.X + p.X * part.Scale) * scale, originY - (part.Y + p.Y * part.Scale) * scale);
        }
        for (int y = 0; y < height; y++)
        {
            if ((y & 31) == 0) token.ThrowIfCancellationRequested();
            int offset = y * width, x = 0;
            if (crossings[y] is { } row)
            {
                row.Sort();
                for (int q = 0; q + 1 < row.Count; q += 2)
                {
                    int first = Math.Clamp((int)Math.Ceiling(row[q] - .5), 0, width);
                    int end = Math.Clamp((int)Math.Ceiling(row[q + 1] - .5), 0, width);
                    for (; x < first; x++) pixels[offset + x] &= 0x00FFFFFF;
                    for (; x < end; x++)
                        if ((pixels[offset + x] & 0xFF000000) == 0) pixels[offset + x] = EdgeColor(x, y);
                }
            }
            for (; x < width; x++) pixels[offset + x] &= 0x00FFFFFF;
        }
        for (int q = 0; q < pixels.Length; q++)
            if ((pixels[q] & 0xFF000000) == 0) pixels[q] = 0;

        uint EdgeColor(int x, int y)
        {
            for (int distance = 1; distance <= reach; distance++)
            foreach (var (dx, dy) in Neighbors)
            {
                int sx = x + dx * distance, sy = y + dy * distance;
                if ((uint)sx >= width || (uint)sy >= height) continue;
                int index = sy * width + sx;
                if (depths[index] != float.NegativeInfinity) return pixels[index] | 0xFF000000;
            }
            return Tint(palette, .5);
        }
    }

    private static uint Tint(uint[] palette, double light) => palette[(int)Math.Floor(Math.Min(1, light) * 255 + .5)];

    private static uint[] MaterialPalette(Color color)
    {
        double reflection = .10 + .12 * (1 - Math.Max(color.R, Math.Max(color.G, color.B)) / 255.0);
        var palette = new uint[256];
        for (int q = 0; q < palette.Length; q++)
        {
            double light = q / 255.0;
            double diffuse = .36 + .77 * light, highlight = reflection * light * light;
            palette[q] = 0xFF000000 | Channel(color.R) << 16 | Channel(color.G) << 8 | Channel(color.B);

            uint Channel(byte value) => (uint)Math.Clamp(Math.Round(value * diffuse + (255 - value) * highlight), 0, 255);
        }
        return palette;
    }
}
