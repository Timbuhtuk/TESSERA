using Point = Tessera.Core.Imaging.SilhouettePoint;
using Vector = Tessera.Core.Imaging.SilhouetteVector;

namespace Tessera.Core.Imaging;

public static partial class SilhouetteModel
{
    private static Mesh Sphere(Point center, double radius, double unit)
    {
        var mesh = new MeshBuilder();
        int arcs = Math.Clamp((int)Math.Ceiling(Math.PI * radius / (8 * unit)) * 4, 16, 72);
        int rings = arcs / 2;
        var surface = new int[rings - 1, arcs];
        for (int q = 1; q < rings; q++)
        {
            double phi = Math.PI * q / rings;
            for (int j = 0; j < arcs; j++)
            {
                double longitude = 2 * Math.PI * j / arcs;
                surface[q - 1, j] = mesh.Add(new(
                    center.X + radius * Math.Sin(phi) * Math.Cos(longitude),
                    center.Y + radius * Math.Sin(phi) * Math.Sin(longitude),
                    radius * Math.Cos(phi)));
            }
        }
        int front = mesh.Add(new(center.X, center.Y, radius));
        int back = mesh.Add(new(center.X, center.Y, -radius));
        for (int j = 0; j < arcs; j++)
        {
            int k = (j + 1) % arcs;
            mesh.AddFace(front, surface[0, j], surface[0, k]);
            for (int q = 0; q < rings - 2; q++)
            {
                mesh.AddFace(surface[q, j], surface[q + 1, j], surface[q + 1, k]);
                mesh.AddFace(surface[q, j], surface[q + 1, k], surface[q, k]);
            }
            mesh.AddFace(back, surface[rings - 2, k], surface[rings - 2, j]);
        }
        return mesh.Finish(ESilhouetteMethod.Sphere, normalAt: point => new(point.X - center.X, point.Y - center.Y, point.Z));
    }

    // Separable squared Euclidean distance transform with signed seed costs.
    private static double[] DistanceTransform(int width, int height, double[] input)
    {
        var intermediate = new double[input.Length];
        var result = new double[input.Length];
        int size = Math.Max(width, height);
        var sites = new int[size];
        var breaks = new double[size + 1];
        for (int y = 0; y < height; y++) Scan(input, intermediate, y * width, 1, width);
        for (int x = 0; x < width; x++) Scan(intermediate, result, x, width, height);
        return result;

        void Scan(double[] source, double[] target, int offset, int stride, int count)
        {
            int k = 0;
            sites[0] = 0;
            breaks[0] = double.NegativeInfinity;
            breaks[1] = double.PositiveInfinity;
            for (int q = 1; q < count; q++)
            {
                int p = sites[k];
                double split = Intersection(p, q);
                while (split <= breaks[k]) split = Intersection(sites[--k], q);
                sites[++k] = q;
                breaks[k] = split;
                breaks[k + 1] = double.PositiveInfinity;
            }
            k = 0;
            for (int q = 0; q < count; q++)
            {
                while (breaks[k + 1] < q) k++;
                int p = sites[k], distance = q - p;
                target[offset + q * stride] = distance * distance + source[offset + p * stride];
            }

            double Intersection(int p, int q) =>
                ((source[offset + q * stride] + q * q) - (source[offset + p * stride] + p * p)) / (2 * (q - p));
        }
    }

    private static Mesh Puffball(SilhouetteMask mask, MaskGrid grid, CancellationToken token)
    {
        const double far = 1e9;
        var seeds = new double[mask.Pixels.Length];
        for (int q = 0; q < seeds.Length; q++)
            if (mask.Pixels[q] != 0) seeds[q] = far;
        var distances = DistanceTransform(mask.Width, mask.Height, seeds);
        for (int q = 0; q < seeds.Length; q++)
        {
            double radius = Math.Sqrt(distances[q]) - .5;
            seeds[q] = mask.Pixels[q] != 0 ? -radius * radius : far;
        }
        var envelope = DistanceTransform(mask.Width, mask.Height, seeds);
        var mesh = new MeshBuilder();
        var vertices = new Dictionary<int, (int Front, int Back)>();
        VisitCells(mask, (x, y, faces) =>
        {
            Span<(int Front, int Back)> ids = stackalloc (int, int)[6];
            foreach (var polygon in faces)
            {
                for (int q = 0; q < polygon.Length; q++)
                {
                    int slot = polygon[q];
                    ids[q] = VertexPair(grid.Id(x, y, slot), slot >= 4);
                }
                for (int q = 1; q < polygon.Length - 1; q++)
                {
                    mesh.AddFace(ids[0].Front, ids[q + 1].Front, ids[q].Front);
                    mesh.AddFace(ids[0].Back, ids[q].Back, ids[q + 1].Back);
                }
            }
        }, token);
        return mesh.Finish(ESilhouetteMethod.Puffball);

        (int Front, int Back) VertexPair(int id, bool edge)
        {
            if (vertices.TryGetValue(id, out var pair)) return pair;
            var (x, y) = grid.World(id);
            double z = edge ? 0 : Math.Sqrt(Math.Max(0, -envelope[grid.SampleIndex(id, mask.Width)])) * grid.Unit;
            int front = mesh.Add(new(x, y, z));
            int back = edge ? front : mesh.Add(new(x, y, -z));
            pair = (front, back);
            vertices.Add(id, pair);
            return pair;
        }
    }
}
