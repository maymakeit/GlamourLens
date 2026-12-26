namespace GlamourLens.Core.Game;

/// <summary>Remember the requested corner even when a larger size forces it inward.</summary>
public sealed class WindowPlacement
{
    private Rect? last;
    private (int X, int Y) anchor;

    public (int X, int Y) Anchor(Rect current) =>
        last == current ? anchor : (current.X, current.Y);

    public void Remember(Rect actual, (int X, int Y) requested)
    {
        last = actual;
        anchor = requested;
    }

    public static Rect Fit(Rect requested, int width, int height)
    {
        if (requested.IsEmpty || requested.Width > width || requested.Height > height)
            throw new ArgumentException("The Fitting Room will not fit on screen. Choose a smaller windowPercent.");
        return requested with
        {
            X = Math.Clamp(requested.X, 0, width - requested.Width),
            Y = Math.Clamp(requested.Y, 0, height - requested.Height)
        };
    }

    public static Rect? FindClear(ScreenWindow target, IEnumerable<ScreenWindow> windows, int width, int height)
    {
        var start = Fit(target.Bounds, width, height);
        var obstacles = windows.Where(w => w.Name != target.Name && !w.Bounds.IsEmpty &&
            (SnapshotPolicy.Blocks(target, w) || w.Layer > target.Layer ||
             w.Layer == target.Layer && w.Order > target.Order)).ToArray();
        // Prefer a completely clear foreground. If necessary, permit only HUD the crop policy accepts.
        return Search(obstacles) ?? Search(obstacles.Where(w => SnapshotPolicy.Blocks(target, w)));

        Rect? Search(IEnumerable<ScreenWindow> blockers)
        {
            var boxes = blockers.Select(w => w.Bounds).ToArray();
            if (!boxes.Any(start.Intersects)) return start;
            // The nearest free point lies at the requested coordinate or on an obstacle boundary on each axis.
            var xs = new HashSet<int> { start.X, 0, width - start.Width };
            var ys = new HashSet<int> { start.Y, 0, height - start.Height };
            foreach (var b in boxes)
            {
                xs.Add(b.X - start.Width);
                xs.Add(b.Right);
                ys.Add(b.Y - start.Height);
                ys.Add(b.Bottom);
            }
            Rect? best = null;
            long distance = long.MaxValue;
            foreach (int x in xs)
            foreach (int y in ys)
            {
                if (x < 0 || y < 0 || x > width - start.Width || y > height - start.Height) continue;
                long dx = x - start.X, dy = y - start.Y;
                long d = dx * dx + dy * dy;
                if (d >= distance) continue;
                var candidate = start with { X = x, Y = y };
                if (boxes.Any(candidate.Intersects)) continue;
                best = candidate;
                distance = d;
            }
            return best;
        }
    }
}
