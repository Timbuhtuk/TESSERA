using Point = Tessera.Core.Imaging.SilhouettePoint;
using Vector = Tessera.Core.Imaging.SilhouetteVector;

namespace Tessera.Core.Imaging;

public static partial class SilhouetteModel
{
    private const int Padding = 3;
    private const int MeshMaskSize = 128 - 2 * Padding;
    private const double Epsilon = 1e-8;

    private readonly record struct Bounds(int Left, int Right, int Top, int Bottom)
    {
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
        public int Size => Math.Max(Width, Height);
        public double CenterX => (Left + Right) / 2.0;
        public double CenterY => (Top + Bottom) / 2.0;
    }

    private readonly record struct Region(int Label, Bounds Bounds, int Count, Point Centroid);

    private sealed record Mesh(Vector[] Vertices, Vector[] Normals, SilhouetteTriangle[] Triangles, ESilhouetteMethod Method, bool Flat = false);

    public static SilhouetteScene Build(SilhouetteMask mask, ESilhouetteSurface surface = ESilhouetteSurface.Auto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var (labels, regions, bounds) = FindRegions(mask, cancellationToken);
        if (regions.Count == 0) throw new ArgumentException("The mask contains no foreground pixels.", nameof(mask));
        double unit = 2.0 / bounds.Size;
        var main = regions[0];
        var parts = new List<SilhouettePart>(regions.Count);
        foreach (var region in regions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (region.Count > main.Count) main = region;
            var rectangle = region.Bounds;
            var center = new Point(2 * (region.Centroid.X - rectangle.CenterX) / rectangle.Size,
                2 * (rectangle.CenterY - region.Centroid.Y) / rectangle.Size);
            var localMask = IsolateRegion(labels, mask.Width, region, 1);
            var grid = new MaskGrid(localMask);
            var loops = FindContours(localMask, grid, cancellationToken);
            var field = ContourField(localMask);
            var outline = loops.Select(loop => DisplayContour(loop, localMask, grid.Unit, field)).ToArray();

            Mesh? mesh = null;
            if (loops.Count == 1)
            {
                var loop = loops[0];
                if (surface != ESilhouetteSurface.Flat && CircleFit(loop, grid.Unit) is { } circle)
                    mesh = Sphere(circle.Center, circle.Radius, grid.Unit);
                if (mesh is null && surface != ESilhouetteSurface.Smooth)
                {
                    double tolerance = Math.Max(1.35 * grid.Unit, .014);
                    var polygon = SimplifyLoop(loop, tolerance);
                    var candidates = surface == ESilhouetteSurface.Flat ? polygon : CornerPolygon(loop, polygon, tolerance * 1.25);
                    if (candidates is { Length: >= 3 }) mesh = BuildFacets(candidates, center, cancellationToken);
                }
            }

            if (mesh is null)
            {
                var workingMask = localMask;
                if (rectangle.Size > MeshMaskSize)
                {
                    var reduced = IsolateRegion(labels, mask.Width, region, (double)MeshMaskSize / rectangle.Size);
                    if (!reduced.IsEmpty) workingMask = reduced;
                }
                mesh = Puffball(workingMask, new MaskGrid(workingMask), cancellationToken);
            }

            parts.Add(new(mesh.Vertices, mesh.Normals, mesh.Triangles, outline, mesh.Method, mesh.Flat,
                surface == ESilhouetteSurface.Flat && !mesh.Flat, rectangle.Size * unit / 2,
                (rectangle.CenterX - bounds.CenterX) * unit, (bounds.CenterY - rectangle.CenterY) * unit));
        }
        return new(parts, bounds.Width * unit, bounds.Height * unit,
            new((main.Centroid.X - bounds.CenterX) * unit, (bounds.CenterY - main.Centroid.Y) * unit), unit);
    }

    private static (int[] Labels, List<Region> Regions, Bounds Bounds) FindRegions(SilhouetteMask mask, CancellationToken token)
    {
        int width = mask.Width, height = mask.Height;
        var data = mask.Pixels;
        var labels = new int[data.Length];
        var queue = new int[data.Length];
        var regions = new List<Region>();
        var bounds = new Bounds(width, -1, height, -1);
        for (int start = 0; start < data.Length; start++)
        {
            if (start % width == 0) token.ThrowIfCancellationRequested();
            if (data[start] == 0 || labels[start] != 0) continue;
            int label = regions.Count + 1, end = 0;
            int left = width, right = -1, top = height, bottom = -1;
            double sumX = 0, sumY = 0;
            Enqueue(start);
            // Four-connected foreground agrees with the ambiguous marching-squares cases.
            for (int q = 0; q < end; q++)
            {
                int index = queue[q];
                int x = index % width, y = index / width;
                sumX += x; sumY += y;
                left = Math.Min(left, x); right = Math.Max(right, x);
                top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                if (x > 0) Enqueue(index - 1);
                if (x < width - 1) Enqueue(index + 1);
                if (y > 0) Enqueue(index - width);
                if (y < height - 1) Enqueue(index + width);
            }
            bounds = new(Math.Min(bounds.Left, left), Math.Max(bounds.Right, right), Math.Min(bounds.Top, top), Math.Max(bounds.Bottom, bottom));
            regions.Add(new(label, new(left, right, top, bottom), end, new(sumX / end, sumY / end)));

            void Enqueue(int index)
            {
                if (data[index] == 0 || labels[index] != 0) return;
                labels[index] = label;
                queue[end++] = index;
            }
        }
        return (labels, regions, bounds);
    }

    private static SilhouetteMask IsolateRegion(int[] labels, int width, Region region, double scale)
    {
        var bounds = region.Bounds;
        int innerWidth = Math.Max(1, (int)Math.Floor(bounds.Width * scale + .5));
        int innerHeight = Math.Max(1, (int)Math.Floor(bounds.Height * scale + .5));
        int maskWidth = innerWidth + 2 * Padding, maskHeight = innerHeight + 2 * Padding;
        var pixels = new byte[maskWidth * maskHeight];
        for (int y = 0; y < innerHeight; y++)
        {
            int sy = bounds.Top + (int)((y + .5) * bounds.Height / innerHeight);
            for (int x = 0; x < innerWidth; x++)
            {
                int sx = bounds.Left + (int)((x + .5) * bounds.Width / innerWidth);
                if (labels[sy * width + sx] == region.Label) pixels[(y + Padding) * maskWidth + x + Padding] = 1;
            }
        }
        return new(maskWidth, maskHeight, pixels);
    }

    private sealed class MeshBuilder
    {
        private readonly List<Vector> _vertices = [];
        private readonly List<SilhouetteTriangle> _triangles = [];

        public int Add(Vector point)
        {
            _vertices.Add(point);
            return _vertices.Count - 1;
        }

        public void AddFace(int a, int b, int c)
        {
            Vector normal = (_vertices[b] - _vertices[a]).Cross(_vertices[c] - _vertices[a]);
            if (normal.Length > 1e-12) _triangles.Add(new(a, b, c, normal));
        }

        public Mesh Finish(ESilhouetteMethod method, bool flat = false, Func<Vector, Vector>? normalAt = null)
        {
            var normals = new Vector[_vertices.Count];
            if (normalAt is null)
            {
                foreach (var (a, b, c, normal) in _triangles)
                {
                    normals[a] += normal;
                    normals[b] += normal;
                    normals[c] += normal;
                }
            }
            else
            {
                for (int q = 0; q < normals.Length; q++) normals[q] = normalAt(_vertices[q]);
            }
            return new(_vertices.ToArray(), normals, _triangles.ToArray(), method, flat);
        }
    }
}
