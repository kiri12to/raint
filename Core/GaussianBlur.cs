namespace Raint.Core;

public sealed partial class Document
{
    public sealed class RasterPatch
    {
        internal Layer[] Layers { get; }
        internal Guid LayerId { get; }
        internal Selection? Selection { get; }
        internal Dictionary<TileKey, uint[]> Tiles { get; } = new();

        internal RasterPatch(Layer[] layers, Guid layerId, Selection? selection)
        {
            Layers = layers;
            LayerId = layerId;
            Selection = selection;
        }
    }

    public RasterPatch CalculateGaussianBlur(int radius, PixelArea? preview = null, CancellationToken token = default)
    {
        if (radius is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(radius));
        var layer = Active;
        var selection = Selection;
        var patch = new RasterPatch(state.Layers, layer.Id, selection);
        var pixels = layer.Paint;
        if (!CanPaint || pixels.Count == 0) return patch;

        const int edge = TileKey.Edge;
        const int precision = 4096;
        int padded = edge + radius * 2;
        var weights = new int[2 * radius + 1];
        double deviation = Math.Max(.5, radius / 2.5);
        var gaussian = Enumerable.Range(-radius, radius * 2 + 1)
            .Select(i => Math.Exp(-(double)i * i / (2 * deviation * deviation))).ToArray();
        double sum = gaussian.Sum();
        for (int i = 0; i < weights.Length; i++) weights[i] = (int)Math.Round(precision * gaussian[i] / sum);
        weights[radius] += precision - weights.Sum();

        var candidates = new HashSet<TileKey>();
        foreach (var key in pixels.Keys)
        {
            for (int y = Math.Max(0, key.Y - 1); y <= Math.Min((Height - 1) / edge, key.Y + 1); y++)
            for (int x = Math.Max(0, key.X - 1); x <= Math.Min((Width - 1) / edge, key.X + 1); x++)
            {
                var next = new TileKey(x, y);
                if (preview?.Hits(next) == false) continue;
                if (selection == null || next.Left < selection.Right && next.Left + edge > selection.Left &&
                    next.Top < selection.Bottom && next.Top + edge > selection.Top) candidates.Add(next);
            }
        }
        var source = new uint[padded * padded];
        var horizontal = new uint[padded * edge];
        foreach (var key in candidates)
        {
            token.ThrowIfCancellationRequested();
            int originX = key.Left - radius, originY = key.Top - radius;
            int actualWidth = Math.Min(edge, Width - key.Left), actualHeight = Math.Min(edge, Height - key.Top);
            int rows = actualHeight + 2 * radius;
            Array.Clear(source, 0, rows * padded);
            for (int row = 0; row < rows; row++)
            {
                int imageY = originY + row;
                if ((uint)imageY >= Height) continue;
                int end = Math.Min(Width, originX + actualWidth + 2 * radius);
                for (int x = Math.Max(0, originX); x < end;)
                {
                    var sourceKey = TileKey.At(x, imageY);
                    int count = Math.Min(sourceKey.Left + edge, end) - x;
                    if (pixels.TryGetValue(sourceKey, out var tile))
                        Array.Copy(tile, TileKey.Index(x, imageY), source, row * padded + x - originX, count);
                    x += count;
                }
            }
            for (int row = 0; row < rows; row++)
            for (int x = 0; x < actualWidth; x++)
                horizontal[row * edge + x] = Weighted(source, row * padded + x, 1);

            var original = GetTile(pixels, key);
            uint[]? result = null;
            for (int y = 0; y < actualHeight; y++)
            for (int x = 0; x < actualWidth; x++)
            {
                if (selection?.Contains(key.Left + x, key.Top + y) == false) continue;
                int index = y * edge + x;
                uint old = original?[index] ?? 0;
                uint blurred = Weighted(horizontal, index, edge);
                if (layer.AlphaLock)
                    blurred = old == 0 || blurred == 0 ? old : Pixels.Scale(Pixels.Straight(blurred) | 0xff000000, Pixels.A(old));
                if (old == blurred) continue;
                result ??= original == null ? new uint[TileKey.Area] : (uint[])original.Clone();
                result[index] = blurred;
            }
            if (result != null) patch.Tiles.Add(key, result);
        }
        return patch;

        uint Weighted(uint[] data, int index, int step)
        {
            int a = 0, r = 0, g = 0, b = 0;
            foreach (int weight in weights)
            {
                uint p = data[index];
                index += step;
                a += weight * Pixels.A(p);
                r += weight * Pixels.R(p);
                g += weight * Pixels.G(p);
                b += weight * Pixels.B(p);
            }
            return (uint)((a + precision / 2) / precision << 24 | (r + precision / 2) / precision << 16 |
                (g + precision / 2) / precision << 8 | (b + precision / 2) / precision);
        }
    }

    public bool ApplyGaussianBlur(RasterPatch patch) => ApplyRasterEffect(patch);

    public bool ApplyRasterEffect(RasterPatch patch, bool duplicate = false)
    {
        if (patch.Tiles.Count == 0 || !ReferenceEquals(state.Layers, patch.Layers) || ActiveId != patch.LayerId ||
            !ReferenceEquals(Selection, patch.Selection) || !CanPaint || InEdit) return false;
        if (duplicate)
        {
            if (Layers.Count >= LayerLimit) return false;
            var list = state.Layers.ToList();
            int index = list.IndexOf(Active);
            var source = Active.Copy();
            source.Visible = false;
            var result = Active.Copy(paint: true);
            result.Id = Guid.NewGuid();
            result.Name += " · effect";
            foreach (var (key, data) in patch.Tiles)
                if (Array.Exists(data, p => p != 0)) result.Paint[key] = data;
                else result.Paint.Remove(key);
            list[index] = source;
            list.Insert(index + 1, result);
            Set(state with { Layers = list.ToArray(), Active = result.Id }, patch.Tiles.Count * (long)TileKey.Area * sizeof(uint));
            return true;
        }
        if (!BeginEdit(allowMask: false)) return false;
        foreach (var (key, data) in patch.Tiles)
        {
            workingLayer!.Paint[key] = data;
            owned.Add(key);
            dirty.Add(key);
        }
        Commit();
        return true;
    }
}
