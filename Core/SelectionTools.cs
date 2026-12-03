using System.Collections;

namespace Raint.Core;

public sealed class SelectionMask
{
    private readonly BitArray pixels;
    private readonly int width;
    private readonly int height;
    private int left, right, top, bottom;

    internal SelectionMask(int width, int height)
    {
        this.width = width;
        this.height = height;
        pixels = new BitArray(width * height);
        left = width;
        top = height;
    }

    public bool Contains(int x, int y) => (uint)x < width && (uint)y < height && pixels[y * width + x];

    internal void Add(int x, int y)
    {
        pixels[y * width + x] = true;
        left = Math.Min(left, x);
        top = Math.Min(top, y);
        right = Math.Max(right, x + 1);
        bottom = Math.Max(bottom, y + 1);
    }

    internal Selection ToSelection() => right > left && bottom > top
        ? new(SelectionKind.Mask, left, top, right, bottom, Mask: this)
        : new(SelectionKind.Mask, 0, 0, 0, 0, Mask: this);
}

public sealed partial class Document
{
    public Selection MakeLasso(Dot[] outline)
    {
        var mask = new SelectionMask(Width, Height);
        if (outline.Length < 3) return mask.ToSelection();
        int top = Math.Clamp((int)Math.Floor(outline.Min(p => p.Y)), 0, Height);
        int bottom = Math.Clamp((int)Math.Ceiling(outline.Max(p => p.Y)), 0, Height);
        var crosses = new List<double>(outline.Length);
        for (int y = top; y < bottom; y++)
        {
            double scanY = y + .5;
            crosses.Clear();
            var previous = outline[^1];
            foreach (var point in outline)
            {
                if ((previous.Y > scanY) != (point.Y > scanY))
                    crosses.Add(previous.X + (point.X - previous.X) * (scanY - previous.Y) / (point.Y - previous.Y));
                previous = point;
            }
            crosses.Sort();
            for (int i = 1; i < crosses.Count; i += 2)
            {
                int first = Math.Clamp((int)Math.Ceiling(crosses[i - 1] - .5), 0, Width);
                int end = Math.Clamp((int)Math.Ceiling(crosses[i] - .5), 0, Width);
                for (int x = first; x < end; x++) mask.Add(x, y);
            }
        }
        return mask.ToSelection() with { Kind = SelectionKind.Lasso, Outline = outline };
    }

    public Selection SelectLayerPixels()
    {
        var result = new SelectionMask(Width, Height);
        foreach (var (key, tile) in Active.Paint)
        {
            int rows = Math.Min(TileKey.Edge, Height - key.Top), cols = Math.Min(TileKey.Edge, Width - key.Left);
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
                if (Pixels.A(tile[y * TileKey.Edge + x]) != 0) result.Add(key.Left + x, key.Top + y);
        }
        return result.ToSelection();
    }

    public Selection SelectContiguous(int x, int y, int tolerance, bool merged)
    {
        var result = new SelectionMask(Width, Height);
        if ((uint)x >= Width || (uint)y >= Height) return result.ToSelection();
        var original = Active;
        var source = new Dictionary<TileKey, uint[]?>();
        uint target = Source(x, y);
        var runs = new Queue<(int X, int Y)>();
        runs.Enqueue((x, y));
        while (runs.TryDequeue(out var point))
        {
            if (!Matches(point.X, point.Y)) continue;
            int left = point.X, right = point.X;
            while (left > 0 && Matches(left - 1, point.Y)) left--;
            while (right + 1 < Width && Matches(right + 1, point.Y)) right++;
            bool upper = false, lower = false;
            for (int col = left; col <= right; col++)
            {
                result.Add(col, point.Y);
                bool above = point.Y > 0 && Matches(col, point.Y - 1);
                bool below = point.Y + 1 < Height && Matches(col, point.Y + 1);
                if (above && !upper) runs.Enqueue((col, point.Y - 1));
                if (below && !lower) runs.Enqueue((col, point.Y + 1));
                upper = above;
                lower = below;
            }
        }
        return result.ToSelection();

        bool Matches(int cx, int cy)
        {
            if (result.Contains(cx, cy)) return false;
            uint value = Source(cx, cy);
            return Math.Abs(Pixels.A(value) - Pixels.A(target)) <= tolerance &&
                Math.Abs(Pixels.R(value) - Pixels.R(target)) <= tolerance &&
                Math.Abs(Pixels.G(value) - Pixels.G(target)) <= tolerance &&
                Math.Abs(Pixels.B(value) - Pixels.B(target)) <= tolerance;
        }

        uint Source(int cx, int cy)
        {
            var key = TileKey.At(cx, cy);
            if (!merged) return GetTile(original.Paint, key)?[TileKey.Index(cx, cy)] ?? 0;
            if (!source.TryGetValue(key, out var data))
            {
                data = HasVisiblePaint(key) ? Composite(key) : null;
                if (source.Count >= 256) source.Remove(source.Keys.First());
                source[key] = data;
            }
            return data?[TileKey.Index(cx, cy)] ?? Pixels.FromStraight(Paper);
        }
    }

    public Selection InvertSelection()
    {
        var previous = Selection;
        var result = new SelectionMask(Width, Height);
        if (previous == null) return result.ToSelection();
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
            if (!previous.Contains(x, y)) result.Add(x, y);
        return result.ToSelection();
    }

    public Selection? ResizeSelection(int pixels)
    {
        var selection = Selection;
        if (selection == null || pixels == 0) return selection;
        int radius = Math.Clamp(Math.Abs(pixels), 1, 128);
        int span = radius * 2 + 1;
        bool grow = pixels > 0;
        var result = new SelectionMask(Width, Height);
        var horizontal = new SelectionMask(Width, Height);
        int left = Math.Clamp(selection.Left - radius, 0, Width);
        int right = Math.Clamp(selection.Right + radius, 0, Width);
        int top = Math.Clamp(selection.Top - radius, 0, Height);
        int bottom = Math.Clamp(selection.Bottom + radius, 0, Height);
        for (int y = top; y < bottom; y++)
        {
            int count = 0;
            for (int i = -radius; i < radius; i++) if (InOriginal(left + i, y)) count++;
            for (int x = left; x < right; x++)
            {
                if (InOriginal(x + radius, y)) count++;
                if (grow ? count > 0 : count == span) horizontal.Add(x, y);
                if (InOriginal(x - radius, y)) count--;
            }
        }
        for (int x = left; x < right; x++)
        {
            int count = 0;
            for (int i = -radius; i < radius; i++) if (horizontal.Contains(x, top + i)) count++;
            for (int y = top; y < bottom; y++)
            {
                if (horizontal.Contains(x, y + radius)) count++;
                if (grow ? count > 0 : count == span) result.Add(x, y);
                if (horizontal.Contains(x, y - radius)) count--;
            }
        }
        return result.ToSelection();

        bool InOriginal(int x, int y) => (uint)x < Width && (uint)y < Height && selection.Contains(x, y);
    }

    public void FillRegion(uint color, Selection? region)
    {
        if (!BeginEdit()) return;
        var selection = Selection;
        uint pigment = Pixels.FromStraight(color);
        int left = Math.Clamp(Math.Max(selection?.Left ?? 0, region?.Left ?? 0), 0, Width);
        int right = Math.Clamp(Math.Min(selection?.Right ?? Width, region?.Right ?? Width), 0, Width);
        int top = Math.Clamp(Math.Max(selection?.Top ?? 0, region?.Top ?? 0), 0, Height);
        int bottom = Math.Clamp(Math.Min(selection?.Bottom ?? Height, region?.Bottom ?? Height), 0, Height);
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
            if (selection?.Contains(x, y) != false && region?.Contains(x, y) != false)
                WritePixel(x, y, old => PaintPixel(old, pigment, 255));
        Commit();
    }
}
