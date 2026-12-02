using Point = Tessera.Core.Imaging.SilhouettePoint;

namespace Tessera.Core.Imaging;

public static partial class SilhouetteModel
{
    private static readonly int[][][] CellPolygons = Enumerable.Range(0, 16).Select(CreateCellPolygons).ToArray();
    private static readonly (int X, int Y)[] CellOffsets = [(0, 0), (2, 0), (2, 2), (0, 2), (1, 0), (2, 1), (1, 2), (0, 1)];

    private readonly struct MaskGrid(SilhouetteMask mask)
    {
        private readonly int _stride = mask.Width * 2;
        private readonly double _halfX = (mask.Width - 1) / 2.0;
        private readonly double _halfY = (mask.Height - 1) / 2.0;
        public readonly double Unit = 2.0 / (Math.Max(mask.Width, mask.Height) - 2 * Padding);

        public int Id(int x, int y, int slot)
        {
            var (offsetX, offsetY) = CellOffsets[slot];
            return (2 * y + offsetY) * _stride + 2 * x + offsetX;
        }

        public int SampleIndex(int id, int width) => (id / _stride / 2) * width + id % _stride / 2;

        public Point World(int id) => new((id % _stride / 2.0 - _halfX) * Unit, (_halfY - (id / _stride) / 2.0) * Unit);
    }

    // Cells are ordered TL, TR, BR, BL. Slots 4–7 are their edge midpoints.
    private static int[][] CreateCellPolygons(int bits)
    {
        if (bits == 5) return [[0, 4, 7], [2, 6, 5]];
        if (bits == 10) return [[1, 5, 4], [3, 7, 6]];
        var polygon = new List<int>(6);
        for (int q = 0; q < 4; q++)
        {
            bool inside = (bits & (1 << q)) != 0;
            if (inside) polygon.Add(q);
            if (inside != ((bits & (1 << ((q + 1) % 4))) != 0)) polygon.Add(q + 4);
        }
        return [polygon.ToArray()];
    }

    private static void VisitCells(SilhouetteMask mask, Action<int, int, int[][]> visit, CancellationToken token)
    {
        var data = mask.Pixels;
        int width = mask.Width;
        for (int y = 0; y < mask.Height - 1; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int x = 0; x < width - 1; x++)
            {
                int index = y * width + x;
                int code = data[index] | data[index + 1] << 1 | data[index + width + 1] << 2 | data[index + width] << 3;
                if (code != 0) visit(x, y, CellPolygons[code]);
            }
        }
    }

    private static List<Point[]> FindContours(SilhouetteMask mask, MaskGrid grid, CancellationToken token)
    {
        var next = new Dictionary<int, int>();
        var starts = new List<int>();
        VisitCells(mask, (x, y, faces) =>
        {
            foreach (var face in faces)
            for (int q = 0; q < face.Length; q++)
            {
                int a = face[q], b = face[(q + 1) % face.Length];
                if (a < 4 || b < 4) continue;
                int start = grid.Id(x, y, b);
                if (next.TryAdd(start, grid.Id(x, y, a))) starts.Add(start);
                else next[start] = grid.Id(x, y, a);
            }
        }, token);
        var loops = new List<Point[]>();
        foreach (int start in starts)
        {
            if (!next.ContainsKey(start)) continue;
            var loop = new List<Point>();
            int current = start;
            while (next.Remove(current, out int following))
            {
                loop.Add(grid.World(current));
                current = following;
            }
            if (current == start && loop.Count > 2) loops.Add(loop.ToArray());
        }
        return loops;
    }

    private static double Cross(Point a, Point b, Point p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
    private static double Length(Point a, Point b) => ContourDistance(b.X - a.X, b.Y - a.Y);

    private static double ContourDistance(double x, double y)
    {
        // Preserve the prototype's rounding when comparing nearly equal contour distances.
        double scale = Math.Max(Math.Abs(x), Math.Abs(y));
        if (scale == 0) return 0;
        x /= scale;
        y /= scale;
        return Math.Sqrt(x * x + y * y) * scale;
    }

    private static double SegmentDistance(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double size = dx * dx + dy * dy;
        if (size == 0) return Length(a, p);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / size, 0, 1);
        return ContourDistance(p.X - a.X - t * dx, p.Y - a.Y - t * dy);
    }

    private static Point[] SimplifyLoop(Point[] loop, double tolerance, bool preservePixels = false)
    {
        int farthest = 1;
        for (int q = 2; q < loop.Length; q++)
            if (Length(loop[0], loop[q]) > Length(loop[0], loop[farthest])) farthest = q;

        Point[] closed = [.. loop, loop[0]];
        var output = new List<Point>();
        var pending = new Stack<(int Start, int End)>();
        pending.Push((farthest, loop.Length));
        pending.Push((0, farthest));
        while (pending.TryPop(out var segment))
        {
            var (start, end) = segment;
            if (end - start == 1)
            {
                output.Add(closed[start]);
                continue;
            }
            double best = -1;
            int split = start + 1;
            for (int q = start + 1; q < end; q++)
            {
                double distance = SegmentDistance(closed[q], closed[start], closed[end]);
                if (distance <= best) continue;
                best = distance;
                split = q;
            }
            if (best <= tolerance && (!preservePixels || KeepsMaskPixels(closed.AsSpan(start, end - start + 1))))
                output.Add(closed[start]);
            else
            {
                pending.Push((split, end));
                pending.Push((start, split));
            }
        }
        return output.ToArray();
    }

    // A replacement chord is safe if the enclosed strip contains no source pixel center.
    private static bool KeepsMaskPixels(ReadOnlySpan<Point> chain)
    {
        var rows = new Dictionary<int, List<double>>();
        for (int q = 0; q < chain.Length; q++)
        {
            Point a = chain[q], b = chain[(q + 1) % chain.Length];
            for (int y = (int)Math.Ceiling(Math.Min(a.Y, b.Y)); y < Math.Max(a.Y, b.Y); y++)
            {
                double x = a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y);
                if (!rows.TryGetValue(y, out var row)) rows.Add(y, row = []);
                row.Add(x);
            }
        }
        foreach (var row in rows.Values)
        {
            row.Sort();
            for (int q = 0; q + 1 < row.Count; q += 2)
                if (row[q + 1] - row[q] > Epsilon && Math.Ceiling(row[q] - Epsilon) < row[q + 1] + Epsilon) return false;
        }
        return true;
    }

    private static float[] ContourField(SilhouetteMask mask)
    {
        ReadOnlySpan<int> weights = [1, 4, 6, 4, 1];
        int width = mask.Width, height = mask.Height;
        var data = mask.Pixels;
        var horizontal = new byte[data.Length];
        var field = new float[data.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            for (int tap = 0; tap < weights.Length; tap++)
            {
                int sx = x + tap - 2;
                if ((uint)sx < width) horizontal[y * width + x] += (byte)(data[y * width + sx] * weights[tap]);
            }
        }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int sum = 0;
            for (int tap = 0; tap < weights.Length; tap++)
            {
                int sy = y + tap - 2;
                if ((uint)sy < height) sum += horizontal[sy * width + x] * weights[tap];
            }
            int index = y * width + x;
            double level = sum / 256.0 - .5;
            // Shift the contour between samples while preserving the original binary classification.
            field[index] = (float)(data[index] == 1 ? Math.Max(.025, level) : Math.Min(-.025, level));
        }
        return field;
    }

    private static Point[] DisplayContour(Point[] loop, SilhouetteMask mask, double unit, float[] field)
    {
        double halfX = (mask.Width - 1) / 2.0, halfY = (mask.Height - 1) / 2.0;
        var pixels = new Point[loop.Length];
        for (int q = 0; q < loop.Length; q++)
        {
            var (x, y) = loop[q];
            double midX = Math.Round(2 * (halfX + x / unit)) / 2, midY = Math.Round(2 * (halfY - y / unit)) / 2;
            int ax = (int)Math.Floor(midX), bx = (int)Math.Ceiling(midX);
            int ay = (int)Math.Floor(midY), by = (int)Math.Ceiling(midY);
            double a = field[ay * mask.Width + ax], b = field[by * mask.Width + bx];
            double fraction = a / (a - b);
            pixels[q] = new(ax + (bx - ax) * fraction, ay + (by - ay) * fraction);
        }
        return SimplifyLoop(pixels, .82, preservePixels: true).Select(p => new Point((p.X - halfX) * unit, (halfY - p.Y) * unit)).ToArray();
    }

    private static Point[]? CornerPolygon(Point[] loop, Point[] candidate, double tolerance)
    {
        const double strongTurn = Math.PI / 5, weakTurn = Math.PI / 10;
        int strong = 0;
        var corners = new List<Point>();
        for (int q = 0; q < candidate.Length; q++)
        {
            Point a = candidate[(q + candidate.Length - 1) % candidate.Length];
            Point b = candidate[q], c = candidate[(q + 1) % candidate.Length];
            double dot = (b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y);
            double turn = Math.Atan2(Math.Abs(Cross(a, b, c)), dot);
            if (turn >= strongTurn) strong++;
            if (turn >= weakTurn) corners.Add(b);
        }
        if (strong < Math.Max(3, (candidate.Length + 1) / 2)) return null;
        var edges = Edges(corners).ToArray();
        return loop.All(point => edges.Any(edge => SegmentDistance(point, edge.A, edge.B) <= tolerance))
            ? corners.ToArray() : candidate;
    }

    private static (Point Center, double Radius)? CircleFit(Point[] loop, double unit)
    {
        double left = loop.Min(p => p.X), right = loop.Max(p => p.X);
        double bottom = loop.Min(p => p.Y), top = loop.Max(p => p.Y);
        var center = new Point((left + right) / 2, (bottom + top) / 2);
        double[] radii = loop.Select(point => Length(point, center)).ToArray();
        double radius = radii.Average();
        if (radius < 8 * unit || Math.Abs((right - left) - (top - bottom)) > 2 * unit) return null;
        return radii.All(value => Math.Abs(value - radius) < 1.2 * unit) ? (center, radius) : null;
    }
}
