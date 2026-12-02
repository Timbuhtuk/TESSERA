using Point = Tessera.Core.Imaging.SilhouettePoint;
using Vector = Tessera.Core.Imaging.SilhouetteVector;

namespace Tessera.Core.Imaging;

public static partial class SilhouetteModel
{
    private readonly record struct Edge(Point A, Point B)
    {
        private double Size { get; } = Length(A, B);
        public double SignedDistance(Point p) => Cross(A, B, p) / Size;
    }

    private readonly record struct Ear(int Index, Point A, Point B, Point C);

    private static IEnumerable<Edge> Edges(IReadOnlyList<Point> polygon)
    {
        for (int q = 0; q < polygon.Count; q++)
            yield return new(polygon[q], polygon[(q + 1) % polygon.Count]);
    }

    private static bool Contains(IReadOnlyList<Point> polygon, Point p)
    {
        bool inside = false;
        foreach (var (a, b) in Edges(polygon))
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                inside = !inside;
        return inside;
    }

    private static double Area(IReadOnlyList<Point> polygon) => Edges(polygon).Sum(edge => edge.A.X * edge.B.Y - edge.A.Y * edge.B.X) / 2;

    private static List<Point> Clip(IReadOnlyList<Point> polygon, Func<Point, double> side)
    {
        var result = new List<Point>();
        foreach (var (a, b) in Edges(polygon))
        {
            double va = side(a), vb = side(b);
            bool inside = va >= -Epsilon;
            if (inside) result.Add(a);
            if (inside == (vb >= -Epsilon)) continue;
            double t = va / (va - vb);
            result.Add(new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
        }
        return result;
    }

    private static void AddMirroredFace(MeshBuilder mesh, ReadOnlySpan<Vector> points)
    {
        var first = AddPair(points[0]);
        var previous = AddPair(points[1]);
        for (int q = 2; q < points.Length; q++)
        {
            var next = AddPair(points[q]);
            mesh.AddFace(first.Front, previous.Front, next.Front);
            mesh.AddFace(first.Back, next.Back, previous.Back);
            previous = next;
        }

        (int Front, int Back) AddPair(Vector point) => (mesh.Add(point), mesh.Add(new(point.X, point.Y, -point.Z)));
    }

    private static Mesh? BuildFacets(Point[] points, Point center, CancellationToken token)
    {
        Point[] polygon = Area(points) > 0 ? points : points.Reverse().ToArray();
        var edges = Edges(polygon).ToArray();
        var mesh = new MeshBuilder();
        if (!edges.All(edge => polygon.All(point => edge.SignedDistance(point) >= -Epsilon)))
            return BuildConcaveFacets(mesh, polygon, center, token);

        // A convex straight-skeleton roof is the lower envelope of the edge planes.
        foreach (var edge in edges)
        {
            token.ThrowIfCancellationRequested();
            IReadOnlyList<Point> face = polygon;
            foreach (var other in edges)
            {
                face = Clip(face, point => other.SignedDistance(point) - edge.SignedDistance(point));
                if (face.Count < 3) break;
            }
            if (face.Count >= 3)
                AddMirroredFace(mesh, face.Select(p => new Vector(p.X, p.Y, Math.Max(0, edge.SignedDistance(p)))).ToArray());
        }
        return mesh.Finish(ESilhouetteMethod.Skeleton, flat: true);
    }

    private static Ear? SmallestEar(IReadOnlyList<Point> polygon, Point? center)
    {
        Ear? result = null;
        double smallest = double.PositiveInfinity;
        int resolved = 0;
        for (int q = 0; q < polygon.Count; q++)
        {
            int previous = (q + polygon.Count - 1) % polygon.Count, next = (q + 1) % polygon.Count;
            Point a = polygon[previous], b = polygon[q], c = polygon[next];
            double size = Cross(a, b, c);
            if (size <= Epsilon) continue;
            int score = 0;
            if (center is { } p)
            {
                if (InEar(p)) continue;
                score = (Cross(a, b, p) <= Epsilon ? 1 : 0) + (Cross(b, c, p) <= Epsilon ? 1 : 0)
                    - (Cross(a, c, p) <= Epsilon ? 1 : 0);
            }
            if (result is not null && (score < resolved || score == resolved && size >= smallest)) continue;
            bool blocked = false;
            for (int j = 0; j < polygon.Count; j++)
            {
                if (j == previous || j == q || j == next || !InEar(polygon[j])) continue;
                blocked = true;
                break;
            }
            if (blocked) continue;
            smallest = size;
            resolved = score;
            result = new Ear(q, a, b, c);

            bool InEar(Point point) => Cross(a, b, point) >= -Epsilon && Cross(b, c, point) >= -Epsilon && Cross(c, a, point) >= -Epsilon;
        }
        return result;
    }

    private static Mesh? BuildConcaveFacets(MeshBuilder mesh, Point[] outline, Point? preferred, CancellationToken token)
    {
        var core = outline.ToList();
        Point? center = preferred is { } point && Contains(outline, point) ? point : null;
        var ears = new List<Ear>();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (center is { } peak)
            {
                if (Edges(core).All(edge => Cross(edge.A, edge.B, peak) > Epsilon)) break;
            }
            else
            {
                IReadOnlyList<Point> kernel = [new(-2, -2), new(2, -2), new(2, 2), new(-2, 2)];
                foreach (var edge in Edges(core))
                    kernel = Clip(kernel, edge.SignedDistance);
                if (kernel.Count >= 3 && Area(kernel) > Epsilon)
                {
                    center = new Point(kernel.Average(p => p.X), kernel.Average(p => p.Y));
                    break;
                }
            }
            if (core.Count <= 3 || SmallestEar(core, center) is not { } ear)
            {
                // Retry without the raster centroid if it lies on a partition boundary.
                return center is not null ? BuildConcaveFacets(mesh, outline, null, token) : null;
            }
            ears.Add(ear);
            core.RemoveAt(ear.Index);
        }
        var edges = Edges(outline).ToArray();
        var outer = edges.ToHashSet();
        Loft(core, center.Value);
        foreach (var (_, a, b, c) in ears)
        {
            double wa = Length(b, c), wb = Length(a, c), wc = Length(a, b);
            double total = wa + wb + wc;
            Loft([a, b, c], new((wa * a.X + wb * b.X + wc * c.X) / total, (wa * a.Y + wb * b.Y + wc * c.Y) / total));
        }
        return mesh.Finish(ears.Count == 0 ? ESilhouetteMethod.Fan : ESilhouetteMethod.Facets, flat: true);

        Vector Lift(Point p) => new(p.X, p.Y, edges.Min(edge => SegmentDistance(p, edge.A, edge.B)));

        void Loft(IReadOnlyList<Point> polygon, Point peak)
        {
            var crest = Lift(peak);
            foreach (var edge in Edges(polygon))
            {
                var (a, b) = edge;
                var start = new Vector(a.X, a.Y, 0);
                var end = new Vector(b.X, b.Y, 0);
                if (outer.Contains(edge)) AddMirroredFace(mesh, [crest, start, end]);
                else
                {
                    // Lift the shared midpoint to the same height on both sides of the cut.
                    var middle = Lift(new((a.X + b.X) / 2, (a.Y + b.Y) / 2));
                    AddMirroredFace(mesh, [crest, start, middle]);
                    AddMirroredFace(mesh, [crest, middle, end]);
                }
            }
        }
    }
}
