using System.Buffers;

namespace Raint.Core;

public sealed partial class Document
{
    public void WarpPush(double x, double y, double dx, double dy, double size, double strength)
    {
        if (!InEdit || editingMask || workingLayer == null || !double.IsFinite(dx + dy) || strength <= 0) return;
        double magnitude = Math.Sqrt(dx * dx + dy * dy);
        if (magnitude < .08) return;
        var layer = workingLayer;
        double radius = Math.Clamp(size * .5, 2, 220);
        double factor = Math.Clamp(strength, 0, 1) * Math.Min(1, radius * .45 / magnitude);
        dx *= factor; dy *= factor;
        int left = Math.Max(0, (int)Math.Floor(x - radius)), top = Math.Max(0, (int)Math.Floor(y - radius));
        int right = Math.Min(Width - 1, (int)Math.Ceiling(x + radius)), bottom = Math.Min(Height - 1, (int)Math.Ceiling(y + radius));
        if (right < left || bottom < top) return;
        int padding = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy))) + 2;
        int minX = Math.Max(0, left - padding), minY = Math.Max(0, top - padding);
        int maxX = Math.Min(Width - 1, right + padding), maxY = Math.Min(Height - 1, bottom + padding);
        int stride = maxX - minX + 1;
        var samples = ArrayPool<uint>.Shared.Rent(stride * (maxY - minY + 1));
        try
        {
            for (int row = minY; row <= maxY; row++)
            {
                for (int column = minX; column <= maxX;)
                {
                    var key = TileKey.At(column, row);
                    int count = Math.Min(maxX + 1, key.Left + TileKey.Edge) - column;
                    int dest = (row - minY) * stride + column - minX;
                    if (layer.Paint.TryGetValue(key, out var data))
                        Array.Copy(data, TileKey.Index(column, row), samples, dest, count);
                    else Array.Clear(samples, dest, count);
                    column += count;
                }
            }
            double radiusSquared = radius * radius;
            for (int ty = top / TileKey.Edge; ty <= bottom / TileKey.Edge; ty++)
            for (int tx = left / TileKey.Edge; tx <= right / TileKey.Edge; tx++)
            {
                var key = new TileKey(tx, ty);
                uint[]? output = null;
                for (int row = Math.Max(top, key.Top); row <= Math.Min(bottom, key.Top + TileKey.Edge - 1); row++)
                for (int column = Math.Max(left, key.Left); column <= Math.Min(right, key.Left + TileKey.Edge - 1); column++)
                {
                    if (Selection?.Contains(column, row) == false) continue;
                    double px = column + .5 - x, py = row + .5 - y;
                    double weight = 1 - (px * px + py * py) / radiusSquared;
                    if (weight <= 0) continue;
                    weight *= weight;
                    double sx = Math.Clamp(column - dx * weight, minX, maxX), sy = Math.Clamp(row - dy * weight, minY, maxY);
                    int xx = (int)sx, yy = (int)sy;
                    int wx = (int)((sx - xx) * 255 + .5), wy = (int)((sy - yy) * 255 + .5);
                    uint a = Pixels.Mix(At(xx, yy), At(Math.Min(maxX, xx + 1), yy), wx);
                    uint b = Pixels.Mix(At(xx, Math.Min(maxY, yy + 1)), At(Math.Min(maxX, xx + 1), Math.Min(maxY, yy + 1)), wx);
                    uint prior = At(column, row), next = Pixels.Mix(a, b, wy);
                    if (layer.AlphaLock)
                        next = prior == 0 || next == 0 ? prior : Pixels.Scale(Pixels.Straight(next) | 0xff000000, Pixels.A(prior));
                    if (next != prior) (output ??= Writable(key))[TileKey.Index(column, row)] = next;
                }
            }
        }
        finally { ArrayPool<uint>.Shared.Return(samples); }

        uint At(int column, int row) => samples[(row - minY) * stride + column - minX];
    }
}
