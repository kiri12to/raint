namespace Raint.Core;

public sealed partial class Document
{
    private uint[] Writable(TileKey key)
    {
        var target = editingMask ? workingLayer!.Mask! : workingLayer!.Paint;
        if (owned.Add(key))
        {
            if (target.TryGetValue(key, out var prior)) target[key] = (uint[])prior.Clone();
            else
            {
                var fresh = new uint[TileKey.Area];
                if (editingMask) Array.Fill(fresh, uint.MaxValue);
                target[key] = fresh;
            }
        }
        dirty.Add(key);
        return target[key];
    }

    private readonly Dictionary<TileKey, ushort[]> strokeCoverage = new();
    private Layer? strokeBaseline;

    public void Stamp(double x, double y, double size, BrushPreset brush, uint color, double opacity, bool erase, bool smudge,
        double strokeOpacity = 1, bool mixer = false, double heading = 0, double penPressure = 1)
    {
        if (!InEdit || size <= 0) return;
        var spec = brush.Dynamics;
        double angleDegrees = brush.Angle;
        double variation = 1;
        if (spec != null)
        {
            int dab = ++dabCount;
            int seed = unchecked((int)(17 * x + 41 * y));
            if (spec.FollowStroke) angleDegrees += heading;
            if (spec.AngleJitter > 0) angleDegrees += spec.AngleJitter * (2 * Noise(dab, seed - 11) - 1);
            if (spec.SizeJitter > 0) size *= 1 - spec.SizeJitter * .72 * Noise(dab, seed + 19);
            if (spec.FlowJitter > 0) variation -= spec.FlowJitter * Noise(dab, seed + 43);
            if (spec.PressureFlow > 0) variation *= 1 - spec.PressureFlow * (1 - Math.Clamp(penPressure, 0, 1));
            if (spec.Scatter > 0)
            {
                x += spec.Scatter * size * (Noise(dab, seed + 31) - .5);
                y += spec.Scatter * size * (Noise(dab, seed - 29) - .5);
            }
        }
        double radius = Math.Max(.5, size / 2);
        double angle = angleDegrees * Math.PI / 180;
        double cos = Math.Cos(angle), sin = Math.Sin(angle);
        double aspect = Math.Clamp(brush.Aspect, .05, 1);
        double feather = Math.Max(1 - brush.Hardness, 0.7 / radius);
        double pressure = Math.Clamp(opacity * brush.Flow * variation, 0, 1);
        if (pressure <= 0) return;
        uint pigment = Pixels.FromStraight(color);
        if (smudge || mixer)
        {
            uint current = SampleWetPaint(x, y, radius * Math.Clamp(brush.SampleRadius, 0, 1));
            if (!hasSmudgeSample)
            {
                smudgeColor = current;
                hasSmudgeSample = true;
                if (!mixer) return;
            }
            pigment = mixer ? Pixels.Mix(smudgeColor, pigment, (int)(Math.Clamp(brush.ColorLoad, 0, 1) * 255 + .5)) : smudgeColor;
            smudgeColor = Pixels.Mix(smudgeColor, current, (int)(Math.Clamp(brush.Pickup, 0, 1) * 255 + .5));
        }
        bool capped = !smudge && !mixer && strokeOpacity < 1;
        if (capped) strokeBaseline ??= before!.Layers.First(l => l.Id == ActiveId);
        bool square = brush.Tip is Tip.Square or Tip.Flat or Tip.Image or Tip.Rake or Tip.Bristles or Tip.Leaf;
        double border = brush.Tip == Tip.Bloom ? 1.18 : 1;
        double rx = radius * (square ? Math.Abs(cos) + aspect * Math.Abs(sin) : Math.Sqrt(cos * cos + aspect * aspect * sin * sin));
        double ry = radius * (square ? Math.Abs(sin) + aspect * Math.Abs(cos) : Math.Sqrt(sin * sin + aspect * aspect * cos * cos));
        int x0 = Math.Max(0, (int)Math.Floor(x - rx * border - 1));
        int y0 = Math.Max(0, (int)Math.Floor(y - ry * border - 1));
        int x1 = Math.Min(Width - 1, (int)Math.Ceiling(x + rx * border + 1));
        int y1 = Math.Min(Height - 1, (int)Math.Ceiling(y + ry * border + 1));
        if (x0 > x1 || y0 > y1) return;
        for (int ty = y0 / TileKey.Edge; ty <= y1 / TileKey.Edge; ty++)
        for (int tx = x0 / TileKey.Edge; tx <= x1 / TileKey.Edge; tx++)
        {
            var key = new TileKey(tx, ty);
            uint[]? writable = null;
            uint[]? current = GetTile(editingMask ? workingLayer!.Mask : workingLayer!.Paint, key);
            uint[]? baseline = capped ? GetTile(editingMask ? strokeBaseline!.Mask : strokeBaseline!.Paint, key) : null;
            strokeCoverage.TryGetValue(key, out var coverageTile);
            for (int py = Math.Max(y0, key.Top); py <= Math.Min(y1, key.Top + TileKey.Edge - 1); py++)
            for (int px = Math.Max(x0, key.Left); px <= Math.Min(x1, key.Left + TileKey.Edge - 1); px++)
            {
                if (Selection != null && !Selection.Contains(px, py)) continue;
                double dx = px + .5 - x, dy = py + .5 - y;
                double u = (dx * cos + dy * sin) / radius;
                double v = (dy * cos - dx * sin) / (radius * aspect);
                double distance = TipDistance(brush.Tip, u, v);
                double coverage = Math.Clamp((1 + Math.Min(.6 / radius, .4) - distance) / feather, 0, 1);
                if (coverage <= 0) continue;
                if (brush.Texture > 0)
                {
                    double grain = spec == null ? Noise(px, py) : PaperNoise(spec, px, py);
                    coverage *= 1 - brush.Texture * (brush.Tip == Tip.Speckle ? (grain < .72 ? 1 : 0) : grain);
                }
                coverage *= TipCoverage(brush.Tip, u, v, px, py, spec?.Dual ?? 0);
                if (brush.Tip == Tip.Image && brush.TipPixels is { } pattern &&
                    brush.TipWidth > 0 && brush.TipHeight > 0 && pattern.Length == brush.TipWidth * brush.TipHeight)
                {
                    coverage *= SampleTip(pattern, brush.TipWidth, brush.TipHeight, (u + 1) * .5, (v + 1) * .5);
                }
                int amount = (int)(pressure * coverage * 255 + .5);
                if (amount == 0) continue;
                int index = TileKey.Index(px, py);
                uint empty = editingMask ? uint.MaxValue : 0;
                uint old = (writable ?? current)?[index] ?? empty;
                uint basePixel = old;
                if (capped)
                {
                    if (coverageTile == null) strokeCoverage[key] = coverageTile = new ushort[TileKey.Area];
                    int accumulated = coverageTile[index];
                    accumulated += ((ushort.MaxValue - accumulated) * amount + 127) / 255;
                    coverageTile[index] = (ushort)accumulated;
                    amount = (int)(accumulated * (255 * Math.Clamp(strokeOpacity, 0, 1) / ushort.MaxValue) + .5);
                    basePixel = baseline?[index] ?? empty;
                }
                uint value = PaintPixel(basePixel, pigment, amount, erase, smudge || mixer);
                if (old != value) (writable ??= Writable(key))[index] = value;
            }
        }
    }

    public void ResetSmudge() => hasSmudgeSample = false;
    private bool hasSmudgeSample;
    private uint smudgeColor;

    private uint SampleWetPaint(double x, double y, double radius)
    {
        uint center = Read((int)x, (int)y);
        int spread = (int)Math.Round(Math.Min(radius, 88));
        if (spread == 0) return center;
        int px = (int)x, py = (int)y;
        uint h = Pixels.Mix(Read(px - spread, py), Read(px + spread, py), 128);
        uint v = Pixels.Mix(Read(px, py - spread), Read(px, py + spread), 128);
        return Pixels.Mix(center, Pixels.Mix(h, v, 128), 100);

        uint Read(int sx, int sy)
        {
            if (!editingMask) return Pixel(sx, sy);
            sx = Math.Clamp(sx, 0, Width - 1);
            sy = Math.Clamp(sy, 0, Height - 1);
            return GetTile(workingLayer!.Mask, TileKey.At(sx, sy))?[TileKey.Index(sx, sy)] ?? uint.MaxValue;
        }
    }

    private static double SampleTip(byte[] tip, int width, int height, double u, double v)
    {
        double tx = Math.Clamp(u * width - .5, 0, width - 1), ty = Math.Clamp(v * height - .5, 0, height - 1);
        int x = (int)tx, y = (int)ty, nx = Math.Min(width - 1, x + 1), ny = Math.Min(height - 1, y + 1);
        double sx = tx - x, sy = ty - y;
        double a = tip[y * width + x] * (1 - sx) + tip[y * width + nx] * sx;
        double b = tip[ny * width + x] * (1 - sx) + tip[ny * width + nx] * sx;
        return (a * (1 - sy) + b * sy) / 255;
    }

    private uint PaintPixel(uint old, uint pigment, int amount, bool erase = false, bool smudge = false)
    {
        if (editingMask)
        {
            int gray = erase ? 0 : (Pixels.R(pigment) * 54 + Pixels.G(pigment) * 183 + Pixels.B(pigment) * 19) / 256;
            return Pixels.Mix(old, 0xff000000u | (uint)(gray * 0x010101), amount);
        }
        if (workingLayer!.AlphaLock)
        {
            if (erase || old == 0) return old;
            uint opaquePigment = Pixels.Straight(pigment) | 0xff000000u;
            return Pixels.Mix(old, Pixels.Scale(opaquePigment, Pixels.A(old)), amount * Pixels.A(pigment) / 255);
        }
        if (erase) return Pixels.Scale(old, 255 - amount);
        return smudge ? Pixels.Mix(old, pigment, amount) : Pixels.Over(old, Pixels.Scale(pigment, amount));
    }

    private static double Noise(int x, int y)
    {
        uint hash = unchecked((uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca6bu);
        hash ^= hash >> 15;
        hash *= 0xc2b2ae35u;
        return ((hash ^ (hash >> 13)) & 1023) / 1023.0;
    }

    public void Bucket(int x, int y, uint color, int tolerance, bool merged)
    {
        if ((uint)x >= Width || (uint)y >= Height || Selection?.Contains(x, y) == false || !BeginEdit()) return;
        var source = new Dictionary<TileKey, uint[]>();
        var original = before!.Layers.First(l => l.Id == ActiveId);
        uint target = Source(x, y);
        uint pigment = Pixels.FromStraight(color);
        var visited = new System.Collections.BitArray(Width * Height);
        var runs = new Queue<(int X, int Y)>();
        runs.Enqueue((x, y));
        while (runs.TryDequeue(out var point))
        {
            if (!Matches(point.X, point.Y)) continue;
            int left = point.X, right = point.X;
            while (left > 0 && Matches(left - 1, point.Y)) left--;
            while (right + 1 < Width && Matches(right + 1, point.Y)) right++;
            bool upper = false, lower = false;
            uint[]? editable = null;
            TileKey lastKey = new(-1, -1);
            for (int col = left; col <= right; col++)
            {
                visited[point.Y * Width + col] = true;
                var key = TileKey.At(col, point.Y);
                if (lastKey != key) { lastKey = key; editable = null; }
                int index = TileKey.Index(col, point.Y);
                uint old = GetTile(editingMask ? workingLayer!.Mask : workingLayer!.Paint, key)?[index] ?? (editingMask ? uint.MaxValue : 0);
                uint next = PaintPixel(old, pigment, 255);
                if (next != old) (editable ??= Writable(key))[index] = next;
                bool above = point.Y > 0 && Matches(col, point.Y - 1);
                bool below = point.Y + 1 < Height && Matches(col, point.Y + 1);
                if (above && !upper) runs.Enqueue((col, point.Y - 1));
                if (below && !lower) runs.Enqueue((col, point.Y + 1));
                upper = above;
                lower = below;
            }
        }
        Commit();

        bool Matches(int cx, int cy)
        {
            if (visited[cy * Width + cx] || Selection?.Contains(cx, cy) == false) return false;
            uint value = Source(cx, cy);
            return Math.Abs(Pixels.A(value) - Pixels.A(target)) <= tolerance &&
                Math.Abs(Pixels.R(value) - Pixels.R(target)) <= tolerance &&
                Math.Abs(Pixels.G(value) - Pixels.G(target)) <= tolerance &&
                Math.Abs(Pixels.B(value) - Pixels.B(target)) <= tolerance;
        }

        uint Source(int cx, int cy)
        {
            var key = TileKey.At(cx, cy);
            if (!merged || editingMask)
                return GetTile(editingMask ? original.Mask : original.Paint, key)?[TileKey.Index(cx, cy)] ?? (editingMask ? uint.MaxValue : 0);
            if (!source.TryGetValue(key, out var data)) source[key] = data = Composite(key, cache: false);
            return data[TileKey.Index(cx, cy)];
        }
    }

    public void FillSelection(uint color)
    {
        if (!BeginEdit()) return;
        var selection = Selection;
        uint pigment = Pixels.FromStraight(color);
        int left = Math.Max(0, selection?.Left ?? 0), right = Math.Min(Width, selection?.Right ?? Width);
        int top = Math.Max(0, selection?.Top ?? 0), bottom = Math.Min(Height, selection?.Bottom ?? Height);
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
            if (selection?.Contains(x, y) != false) WritePixel(x, y, p => PaintPixel(p, pigment, 255));
        Commit();
    }

    public void Gradient(Dot from, Dot to, uint first, uint second)
    {
        double vx = to.X - from.X, vy = to.Y - from.Y;
        double length = vx * vx + vy * vy;
        if (length < 1 || !BeginEdit()) return;
        var selection = Selection;
        uint a = Pixels.FromStraight(first), b = Pixels.FromStraight(second);
        int left = Math.Max(0, selection?.Left ?? 0), right = Math.Min(Width, selection?.Right ?? Width);
        int top = Math.Max(0, selection?.Top ?? 0), bottom = Math.Min(Height, selection?.Bottom ?? Height);
        for (int ty = top / TileKey.Edge; ty <= (bottom - 1) / TileKey.Edge; ty++)
        for (int tx = left / TileKey.Edge; tx <= (right - 1) / TileKey.Edge; tx++)
        {
            var key = new TileKey(tx, ty);
            uint[]? tile = null;
            var original = GetTile(editingMask ? workingLayer!.Mask : workingLayer!.Paint, key);
            for (int y = Math.Max(top, key.Top); y < Math.Min(bottom, key.Top + TileKey.Edge); y++)
            for (int x = Math.Max(left, key.Left); x < Math.Min(right, key.Left + TileKey.Edge); x++)
            {
                if (selection?.Contains(x, y) == false) continue;
                int amount = (int)(Math.Clamp(((x + .5 - from.X) * vx + (y + .5 - from.Y) * vy) / length, 0, 1) * 255 + .5);
                int i = TileKey.Index(x, y);
                uint old = original?[i] ?? (editingMask ? uint.MaxValue : 0);
                uint next = PaintPixel(old, Pixels.Mix(a, b, amount), 255);
                if (next != old) (tile ??= Writable(key))[i] = next;
            }
        }
        Commit();
    }

    private void WritePixel(int x, int y, Func<uint, uint> change)
    {
        var key = TileKey.At(x, y);
        int index = TileKey.Index(x, y);
        var map = editingMask ? workingLayer!.Mask : workingLayer!.Paint;
        uint old = GetTile(map, key)?[index] ?? (editingMask ? uint.MaxValue : 0);
        uint next = change(old);
        if (old != next) Writable(key)[index] = next;
    }

    public void ClearSelection()
    {
        if (!BeginEdit()) return;
        var selection = Selection;
        var map = editingMask ? workingLayer!.Mask! : workingLayer!.Paint;
        foreach (var key in map.Keys.ToArray())
        {
            var original = map[key];
            uint[]? tile = null;
            for (int i = 0; i < original.Length; i++)
            {
                int x = key.Left + i % TileKey.Edge, y = key.Top + i / TileKey.Edge;
                uint clear = editingMask ? uint.MaxValue : 0;
                if (x < Width && y < Height && original[i] != clear && selection?.Contains(x, y) != false)
                    (tile ??= Writable(key))[i] = clear;
            }
        }
        Commit();
    }

    public void AdjustPixels(Func<uint, uint> filter)
    {
        if (!BeginEdit(false)) return;
        foreach (var (key, original) in workingLayer!.Paint.ToArray())
        {
            uint[]? tile = null;
            for (int i = 0; i < original.Length; i++)
            {
                int x = key.Left + i % TileKey.Edge, y = key.Top + i / TileKey.Edge;
                if (original[i] == 0 || Selection?.Contains(x, y) == false) continue;
                uint next = Pixels.FromStraight(filter(Pixels.Straight(original[i])));
                if (next != original[i]) (tile ??= Writable(key))[i] = next;
            }
        }
        Commit();
    }

    public void ImportPixels(int width, int height, uint[] bitmap, int dx = 0, int dy = 0)
    {
        if (bitmap.Length != (long)width * height || !BeginEdit(false)) return;
        for (int y = Math.Max(0, -dy); y < Math.Min(Height - dy, height); y++)
        for (int x = Math.Max(0, -dx); x < Math.Min(Width - dx, width); x++)
        {
            uint value = bitmap[y * width + x];
            if (value != 0) WritePixel(x + dx, y + dy, old => Pixels.Over(old, value));
        }
        Commit();
    }

    public bool ImportLayer(string name, int width, int height, uint[] bitmap, byte opacity)
    {
        if (InEdit || Layers.Count >= LayerLimit || (Active.IsGroup && LayerDepth(Active) >= GroupDepthLimit) ||
            width < 1 || height < 1 || width > Width || height > Height || bitmap.Length != (long)width * height) return false;
        var layer = new Layer { Name = name, ParentId = Active.IsGroup ? Active.Id : Active.ParentId, Opacity = opacity };
        int dx = (Width - width) / 2, dy = (Height - height) / 2;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            uint value = bitmap[y * width + x];
            if (value == 0) continue;
            int px = x + dx, py = y + dy;
            var key = new TileKey(px / TileKey.Edge, py / TileKey.Edge);
            if (!layer.Paint.TryGetValue(key, out var tile)) layer.Paint.Add(key, tile = new uint[TileKey.Area]);
            tile[(py - key.Top) * TileKey.Edge + px - key.Left] = value;
        }
        var list = state.Layers.ToList();
        list.Insert(list.IndexOf(Active) + (Active.IsGroup ? 0 : 1), layer);
        EditMask = false;
        Set(state with { Layers = list.ToArray(), Active = layer.Id }, (long)layer.Paint.Count * TileKey.Area * sizeof(uint));
        return true;
    }

    public uint[] ReadPixels(int left, int top, int width, int height)
    {
        var result = new uint[checked(width * height)];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (Selection?.Contains(left + x, top + y) != false)
                result[y * width + x] = Pixel(left + x, top + y);
        return result;
    }

    public void Transform(int dx, int dy, double scale, double degrees, bool mirror = false)
    {
        if (!BeginEdit(false)) return;
        int left = Math.Max(0, Selection?.Left ?? 0), top = Math.Max(0, Selection?.Top ?? 0);
        int right = Math.Min(Width, Selection?.Right ?? Width), bottom = Math.Min(Height, Selection?.Bottom ?? Height);
        var selection = Selection;
        var original = before!.Layers.First(l => l.Id == ActiveId).Paint;
        foreach (var (key, data) in original)
        {
            if (key.Left >= right || key.Left + TileKey.Edge <= left || key.Top >= bottom || key.Top + TileKey.Edge <= top) continue;
            uint[]? tile = null;
            for (int i = 0; i < data.Length; i++)
            {
                int x = key.Left + i % TileKey.Edge, y = key.Top + i / TileKey.Edge;
                if (data[i] != 0 && x < Width && y < Height && selection?.Contains(x, y) != false)
                    (tile ??= Writable(key))[i] = 0;
            }
        }
        double angle = degrees * Math.PI / 180, co = Math.Cos(angle), si = Math.Sin(angle);
        double cx = (left + right) / 2.0, cy = (top + bottom) / 2.0;
        double rx = scale * (Math.Abs(co) * (right - left) + Math.Abs(si) * (bottom - top)) / 2;
        double ry = scale * (Math.Abs(si) * (right - left) + Math.Abs(co) * (bottom - top)) / 2;
        for (int y = Math.Max(0, (int)(cy + dy - ry)); y < Math.Min(Height, (int)Math.Ceiling(cy + dy + ry)); y++)
        for (int x = Math.Max(0, (int)(cx + dx - rx)); x < Math.Min(Width, (int)Math.Ceiling(cx + dx + rx)); x++)
        {
            double tx = (x + .5 - cx - dx) / scale, ty = (y + .5 - cy - dy) / scale;
            double sampleX = cx + (mirror ? -1 : 1) * (co * tx + si * ty) - .5, sampleY = cy - si * tx + co * ty - .5;
            int srcX = (int)Math.Floor(sampleX), srcY = (int)Math.Floor(sampleY);
            int fx = (int)((sampleX - srcX) * 255 + .5), fy = (int)((sampleY - srcY) * 255 + .5);
            uint a = Pixels.Mix(Sample(srcX, srcY), Sample(srcX + 1, srcY), fx);
            uint b = Pixels.Mix(Sample(srcX, srcY + 1), Sample(srcX + 1, srcY + 1), fx);
            uint p = Pixels.Mix(a, b, fy);
            if (p != 0) WritePixel(x, y, old => Pixels.Over(old, p));
        }
        Selection = null;
        Commit();

        uint Sample(int x, int y) => x < left || x >= right || y < top || y >= bottom || (selection?.Contains(x, y) == false)
            ? 0 : GetTile(original, TileKey.At(x, y))?[TileKey.Index(x, y)] ?? 0;
    }

    public void ResizeCanvas(int width, int height, int dx, int dy, bool resample, bool flipX = false, bool flipY = false, bool rotate = false)
    {
        if (width is < 1 or > DimensionLimit || height is < 1 or > DimensionLimit) return;
        var list = new Layer[Layers.Count];
        for (int i = 0; i < list.Length; i++)
        {
            var old = Layers[i];
            var layer = old.Copy(paint: true, mask: true);
            if (layer.Text is { } text)
            {
                var moved = text with { X = text.X + dx, Y = text.Y + dy };
                layer.Text = resample || flipX || flipY || rotate || !moved.IsValid ? null : moved;
            }
            var paint = layer.Paint;
            paint.Clear();
            Transfer(old.Paint, paint, 0);
            if (old.Mask != null)
            {
                layer.Mask!.Clear();
                Transfer(old.Mask, layer.Mask, uint.MaxValue);
            }
            list[i] = layer;
        }
        Selection = null;
        Set(new(width, height, Paper, list, ActiveId, Dpi),
            list.Sum(l => (long)l.Paint.Count + (l.Mask?.Count ?? 0)) * TileKey.Area * sizeof(uint));

        void Transfer(Dictionary<TileKey, uint[]> source, Dictionary<TileKey, uint[]> target, uint empty)
        {
            if (source.Count == 0) return;
            if (resample)
            {
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    double sx = Math.Clamp((x + .5) * Width / width - .5, 0, Width - 1);
                    double sy = Math.Clamp((y + .5) * Height / height - .5, 0, Height - 1);
                    int ix = (int)sx, iy = (int)sy;
                    int fx = (int)((sx - ix) * 255 + .5), fy = (int)((sy - iy) * 255 + .5);
                    int nx = Math.Min(ix + 1, Width - 1), ny = Math.Min(iy + 1, Height - 1);
                    uint a = Pixels.Mix(Read(ix, iy), Read(nx, iy), fx);
                    uint b = Pixels.Mix(Read(ix, ny), Read(nx, ny), fx);
                    Store(x, y, Pixels.Mix(a, b, fy));
                }
            }
            else
            {
                foreach (var (key, data) in source)
                for (int i = 0; i < data.Length; i++)
                {
                    if (data[i] == empty) continue;
                    int x = key.Left + i % TileKey.Edge, y = key.Top + i / TileKey.Edge;
                    if (x >= Width || y >= Height) continue;
                    int tx = flipX ? Width - 1 - x : x, ty = flipY ? Height - 1 - y : y;
                    if (rotate) (tx, ty) = (Height - 1 - ty, tx);
                    if ((uint)(tx + dx) < width && (uint)(ty + dy) < height) Store(tx + dx, ty + dy, data[i]);
                }
            }

            uint Read(int x, int y) => GetTile(source, TileKey.At(x, y))?[TileKey.Index(x, y)] ?? empty;
            void Store(int x, int y, uint value)
            {
                if (value == empty) return;
                var key = TileKey.At(x, y);
                if (!target.TryGetValue(key, out var data))
                {
                    target[key] = data = new uint[TileKey.Area];
                    if (empty != 0) Array.Fill(data, empty);
                }
                data[TileKey.Index(x, y)] = value;
            }
        }
    }
}
