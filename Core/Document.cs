namespace Raint.Core;

public sealed class Layer
{
    public Guid Id { get; internal set; } = Guid.NewGuid();
    public string Name { get; internal set; } = "Paint";
    public bool Visible { get; internal set; } = true;
    public bool Locked { get; internal set; }
    public bool AlphaLock { get; internal set; }
    public bool Clip { get; internal set; }
    public Guid? ParentId { get; internal set; }
    public bool IsGroup { get; internal set; }
    public byte Opacity { get; internal set; } = 255;
    public Blend Blend { get; internal set; }
    public TextLayer? Text { get; internal set; }
    internal Dictionary<TileKey, uint[]> Paint { get; private set; } = new();
    internal Dictionary<TileKey, uint[]>? Mask { get; set; }
    public bool HasMask => Mask != null;
    public IReadOnlyDictionary<TileKey, uint[]> Tiles => Paint;
    internal Layer Copy(bool paint = false, bool mask = false)
    {
        var copy = (Layer)MemberwiseClone();
        if (paint) copy.Paint = new(Paint);
        if (mask && Mask != null) copy.Mask = new(Mask);
        return copy;
    }
}

public sealed partial class Document
{
    public const int DimensionLimit = 8192;
    public const int LayerLimit = 512;
    private sealed record State(int Width, int Height, uint Paper, Layer[] Layers, Guid Active, int Dpi);
    private sealed record Edit(State Before, State After, TileKey[]? Dirty, long Cost);
    private readonly List<Edit> undo = new();
    private readonly List<Edit> redo = new();
    private readonly Dictionary<TileKey, uint[]> composite = new();
    private readonly Dictionary<TileKey, (uint[] Below, uint[]? Above)> surroundings = new();
    private State state;
    private State? saved;
    private State? before;
    private State? opacityBefore;
    private HashSet<TileKey> owned = new();
    private HashSet<TileKey> dirty = new();
    private long undoCost;
    private bool editingMask;
    private bool fastStroke;
    private int strokeLayerIndex;
    private bool strokeHasUpperLayers;
    private bool? canPrepareTopLayer;
    public event Action<IReadOnlyCollection<TileKey>?>? PixelsChanged;
    public event Action? StructureChanged;
    public int Width => state.Width;
    public int Height => state.Height;
    public int Dpi => state.Dpi;
    public uint Paper => state.Paper;
    public IReadOnlyList<Layer> Layers => state.Layers;
    public Guid ActiveId { get; private set; }
    public Layer Active => state.Layers.FirstOrDefault(layer => layer.Id == ActiveId) ?? state.Layers[^1];
    public bool Modified => saved == null || saved.Width != Width || saved.Height != Height ||
        saved.Paper != Paper || saved.Dpi != Dpi || !ReferenceEquals(saved.Layers, state.Layers);
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public bool InEdit => before != null || opacityBefore != null;
    public bool CanPaint => !Active.IsGroup && (EditMask || Active.Text == null) && Active.Visible && !Active.Locked &&
        ParentsOf(Active).All(l => l.Visible && !l.Locked);
    public Selection? Selection { get; set; }
    public bool EditMask { get; set; }

    public Document(int width, int height, uint paper, int dpi = 96)
    {
        if (width is < 1 or > DimensionLimit || height is < 1 or > DimensionLimit) throw new ArgumentOutOfRangeException(nameof(width));
        var layer = new Layer { Name = "Layer 1" };
        if (dpi is < 1 or > 1200) throw new ArgumentOutOfRangeException(nameof(dpi));
        state = new(width, height, paper, new[] { layer }, layer.Id, dpi);
        ActiveId = layer.Id;
        saved = state;
    }

    public void MarkSaved() => saved = state;
    public Document Snapshot()
    {
        if (InEdit) throw new InvalidOperationException("Finish the active edit first.");
        var snapshot = new Document(Width, Height, Paper, Dpi);
        snapshot.RestoreFromFile(state.Layers, ActiveId);
        return snapshot;
    }
    public void Select(Guid id)
    {
        if (!Layers.Any(layer => layer.Id == id) || id == ActiveId) return;
        ActiveId = id;
        EditMask = false;
        surroundings.Clear();
        canPrepareTopLayer = null;
        StructureChanged?.Invoke();
    }

    private void Set(State next, long cost = 0)
    {
        var prior = state with { Active = ActiveId };
        state = next;
        surroundings.Clear();
        canPrepareTopLayer = null;
        ActiveId = next.Active;
        EditMask = EditMask && Active.HasMask;
        Push(prior, next, null, cost);
        Invalidate(null);
        StructureChanged?.Invoke();
    }

    private void Push(State prior, State next, TileKey[]? affected, long cost)
    {
        undo.Add(new(prior, next, affected, cost));
        redo.Clear();
        undoCost += cost;
        while (undo.Count > 100 || (undo.Count > 1 && undoCost > 220L * 1024 * 1024))
        {
            undoCost -= undo[0].Cost;
            undo.RemoveAt(0);
        }
    }

    private void ChangeLayer(Action<Layer> change)
    {
        var list = (Layer[])state.Layers.Clone();
        int index = Array.IndexOf(list, Active);
        list[index] = list[index].Copy();
        change(list[index]);
        Set(state with { Layers = list, Active = ActiveId });
    }

    public void Rename(string name) { if (!string.IsNullOrWhiteSpace(name) && Active.Name != name) ChangeLayer(l => l.Name = name.Trim()); }
    public void SetVisibility(bool visible) { if (Active.Visible != visible) ChangeLayer(l => l.Visible = visible); }
    public void SetLock(bool value) { if (Active.Locked != value) ChangeLayer(l => l.Locked = value); }
    public void SetAlphaLock(bool value) { if (Active.AlphaLock != value) ChangeLayer(l => l.AlphaLock = value); }
    public void SetClip(bool value) { if (Active.Clip != value) ChangeLayer(l => l.Clip = value); }
    public void SetOpacity(byte value) { if (Active.Opacity != value) ChangeLayer(l => l.Opacity = value); }
    public bool BeginOpacityEdit()
    {
        if (InEdit) return false;
        opacityBefore = state with { Active = ActiveId };
        return true;
    }

    public void PreviewOpacity(byte value)
    {
        if (opacityBefore is not { } initial) return;
        int index = Array.FindIndex(state.Layers, layer => layer.Id == initial.Active);
        if (state.Layers[index].Opacity == value) return;
        var layers = (Layer[])state.Layers.Clone();
        layers[index] = layers[index].Copy();
        layers[index].Opacity = value;
        state = state with { Layers = layers };
        surroundings.Clear();
        canPrepareTopLayer = null;
        Invalidate(null);
    }

    public void CommitOpacityEdit()
    {
        if (opacityBefore is not { } initial) return;
        opacityBefore = null;
        int index = Array.FindIndex(state.Layers, layer => layer.Id == initial.Active);
        if (state.Layers[index].Opacity == initial.Layers[index].Opacity) state = initial with { Active = ActiveId };
        else Push(initial, state with { Active = ActiveId }, null, 0);
        StructureChanged?.Invoke();
    }
    public void SetDpi(int dpi)
    {
        if (dpi is >= 1 and <= 1200 && dpi != Dpi) Set(state with { Dpi = dpi, Active = ActiveId });
    }
    public void SetBlend(Blend value) { if (Active.Blend != value) ChangeLayer(l => l.Blend = value); }
    public void SetPaper(uint paper) { if (paper != Paper) Set(state with { Paper = paper, Active = ActiveId }); }
    public void AddMask() { if (!Active.IsGroup && !Active.HasMask) ChangeLayer(l => l.Mask = new()); }
    public void RemoveMask() { if (Active.HasMask) ChangeLayer(l => l.Mask = null); }

    public void AddLayer(string? name = null)
    {
        if (Layers.Count == LayerLimit || (Active.IsGroup && LayerDepth(Active) >= GroupDepthLimit)) return;
        var list = state.Layers.ToList();
        var layer = new Layer
        {
            Name = name ?? $"Layer {list.Count(l => !l.IsGroup) + 1}",
            ParentId = Active.IsGroup ? Active.Id : Active.ParentId
        };
        list.Insert(list.IndexOf(Active) + (Active.IsGroup ? 0 : 1), layer);
        Set(state with { Layers = list.ToArray(), Active = layer.Id });
        EditMask = false;
    }

    public void Duplicate()
    {
        if (Layers.Count == LayerLimit) return;
        if (Active.IsGroup) { DuplicateGroup(); return; }
        var list = state.Layers.ToList();
        var copy = Active.Copy();
        copy.Id = Guid.NewGuid();
        copy.Name += " copy";
        list.Insert(list.IndexOf(Active) + 1, copy);
        Set(state with { Layers = list.ToArray(), Active = copy.Id });
        EditMask = false;
    }

    public void RemoveLayer()
    {
        var list = state.Layers.ToList();
        int index = list.IndexOf(Active);
        int start = Active.IsGroup ? GroupStart(index) : index;
        list.RemoveRange(start, index - start + 1);
        if (list.Count == 0) list.Add(new Layer { Name = "Layer 1" });
        Set(state with { Layers = list.ToArray(), Active = list[Math.Clamp(start - 1, 0, list.Count - 1)].Id });
        EditMask = false;
    }

    public void MoveLayer(int delta)
    {
        var siblings = Layers.Where(l => l.ParentId == Active.ParentId).ToArray();
        int current = Array.IndexOf(siblings, Active);
        int target = Math.Clamp(current + delta, 0, siblings.Length - 1);
        if (target != current) MoveLayer(ActiveId, siblings[target].Id, delta > 0 ? LayerPlacement.Above : LayerPlacement.Below);
    }

    public bool CanMergeDown
    {
        get
        {
            int i = Array.IndexOf(state.Layers, Active);
            if (i < 1 || Active.IsGroup || Active.Locked || !Active.Visible) return false;
            var lower = state.Layers[i - 1];
            bool nextClipped = i + 1 < Layers.Count && Layers[i + 1].ParentId == Active.ParentId && Layers[i + 1].Clip;
            return lower.ParentId == Active.ParentId && !lower.IsGroup && !lower.Locked && lower.Visible && !lower.Clip &&
                lower.Blend == Blend.Normal && Active.Blend == Blend.Normal && !nextClipped;
        }
    }

    public void MergeDown()
    {
        if (!CanMergeDown) return;
        var list = state.Layers.ToList();
        int index = list.IndexOf(Active);
        var lower = list[index - 1];
        var upper = list[index];
        var merged = new Layer { Id = lower.Id, Name = lower.Name, ParentId = lower.ParentId };
        foreach (var key in lower.Paint.Keys.Union(upper.Paint.Keys))
        {
            var tile = new uint[TileKey.Area];
            lower.Paint.TryGetValue(key, out var baseTile);
            upper.Paint.TryGetValue(key, out var overTile);
            uint[]? baseMask = GetTile(lower.Mask, key), overMask = GetTile(upper.Mask, key);
            for (int i = 0; i < tile.Length; i++)
            {
                uint b = lower.Visible && baseTile != null ? Adjust(baseTile[i], lower.Opacity, baseMask, i) : 0;
                uint t = upper.Visible && overTile != null ? Adjust(overTile[i], upper.Opacity, overMask, i) : 0;
                tile[i] = Pixels.Over(b, upper.Clip ? Pixels.Scale(t, Pixels.A(b)) : t, upper.Blend);
            }
            if (Array.Exists(tile, p => p != 0)) merged.Paint.Add(key, tile);
        }
        list[index - 1] = merged;
        list.RemoveAt(index);
        Set(state with { Layers = list.ToArray(), Active = merged.Id }, (long)merged.Paint.Count * TileKey.Area * sizeof(uint));
    }

    public void Undo()
    {
        if (InEdit || undo.Count == 0) return;
        var edit = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        undoCost -= edit.Cost;
        redo.Add(edit);
        Restore(edit.Before, edit.Dirty);
    }

    public void Redo()
    {
        if (InEdit || redo.Count == 0) return;
        var edit = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        undo.Add(edit);
        undoCost += edit.Cost;
        Restore(edit.After, edit.Dirty);
    }

    private void Restore(State restored, TileKey[]? affected)
    {
        bool sizeChanged = restored.Width != Width || restored.Height != Height;
        state = restored;
        surroundings.Clear();
        canPrepareTopLayer = null;
        ActiveId = restored.Active;
        EditMask = EditMask && Active.HasMask;
        if (sizeChanged) Selection = null;
        Invalidate(affected);
        StructureChanged?.Invoke();
    }

    public bool BeginEdit(bool allowMask = true)
    {
        if (!CanPaint || InEdit) return false;
        if (Active.Text != null && (!allowMask || !EditMask || !Active.HasMask)) return false;
        before = state;
        strokeBaseline = null;
        strokeCoverage.Clear();
        dabCount = 0;
        var list = (Layer[])state.Layers.Clone();
        int index = Array.IndexOf(list, Active);
        editingMask = allowMask && EditMask && Active.HasMask;
        strokeLayerIndex = index;
        var upper = state.Layers.AsSpan(index + 1);
        strokeHasUpperLayers = false;
        fastStroke = !state.Layers.Any(l => l.IsGroup || l.Visible && l.Clip);
        foreach (var above in upper)
        {
            if (!above.Visible || above.Opacity == 0) continue;
            strokeHasUpperLayers = true;
            fastStroke &= above.Blend == Blend.Normal;
        }
        list[index] = Active.Copy(paint: !editingMask, mask: editingMask);
        state = state with { Active = ActiveId, Layers = list };
        workingLayer = list[index];
        owned.Clear();
        dirty.Clear();
        return true;
    }

    public void Commit()
    {
        if (before == null) return;
        Flush();
        if (owned.Count == 0) state = before;
        else
        {
            var target = editingMask ? workingLayer!.Mask! : workingLayer!.Paint;
            uint empty = editingMask ? uint.MaxValue : 0;
            foreach (var key in owned)
                if (target.TryGetValue(key, out var data) && Array.TrueForAll(data, p => p == empty)) target.Remove(key);
            Push(before with { Active = ActiveId }, state, owned.ToArray(), owned.Count * (long)TileKey.Area * sizeof(uint));
            StructureChanged?.Invoke();
        }
        before = null;
        workingLayer = null;
        strokeBaseline = null;
        strokeCoverage.Clear();
    }

    public void Cancel()
    {
        if (before == null) return;
        state = before;
        before = null;
        workingLayer = null;
        strokeBaseline = null;
        strokeCoverage.Clear();
        Invalidate(owned.ToArray());
        dirty.Clear();
    }

    public void Flush()
    {
        if (dirty.Count == 0) return;
        Invalidate(dirty);
        dirty.Clear();
    }

    private void Invalidate(IReadOnlyCollection<TileKey>? keys)
    {
        if (keys == null) composite.Clear();
        else foreach (var key in keys) composite.Remove(key);
        PixelsChanged?.Invoke(keys);
    }

    private Layer? workingLayer;
    private static uint[]? GetTile(Dictionary<TileKey, uint[]>? map, TileKey key) =>
        map != null && map.TryGetValue(key, out var data) ? data : null;

    public uint Pixel(int x, int y, bool merged = false)
    {
        if ((uint)x >= Width || (uint)y >= Height) return 0;
        var key = TileKey.At(x, y);
        var data = merged ? Composite(key) : GetTile(Active.Paint, key);
        return data?[TileKey.Index(x, y)] ?? 0;
    }

    private static uint Adjust(uint pixel, byte opacity, uint[]? mask, int index)
    {
        if (mask != null) pixel = Pixels.Scale(pixel, Pixels.R(mask[index]));
        return Pixels.Scale(pixel, opacity);
    }

    public uint[] Composite(TileKey key, bool includePaper = true, bool cache = true)
    {
        if (includePaper && cache && composite.TryGetValue(key, out var cached)) return cached;
        bool prepareTop = !InEdit && includePaper && cache && ActiveId == state.Layers[^1].Id &&
            (canPrepareTopLayer ??= !state.Layers.Any(l => l.IsGroup || l.Visible && l.Clip));
        if (includePaper && cache && (InEdit && fastStroke || prepareTop))
        {
            int active = prepareTop ? state.Layers.Length - 1 : strokeLayerIndex;
            var layer = state.Layers[active];
            if (!surroundings.TryGetValue(key, out var pair))
            {
                pair = (CompositeStack(key, state.Layers.AsSpan(0, active), true),
                    !prepareTop && strokeHasUpperLayers ? CompositeStack(key, state.Layers.AsSpan(active + 1), false) : null);
                if (surroundings.Count >= 192) surroundings.Remove(surroundings.Keys.First());
                surroundings[key] = pair;
            }
            var output = (uint[])pair.Below.Clone();
            var activeTile = layer.Visible && layer.Opacity != 0 ? GetTile(layer.Paint, key) : null;
            if (activeTile != null)
            {
                var mask = GetTile(layer.Mask, key);
                for (int i = 0; i < output.Length; i++)
                    output[i] = Pixels.Over(output[i], Adjust(activeTile[i], layer.Opacity, mask, i), layer.Blend);
            }
            if (pair.Above != null)
                for (int i = 0; i < output.Length; i++) output[i] = Pixels.Over(output[i], pair.Above[i]);
            return Cache(key, output);
        }
        var composed = state.Layers.Any(l => l.IsGroup)
            ? CompositeGroup(key, null, includePaper) : CompositeStack(key, state.Layers, includePaper);
        return includePaper && cache ? Cache(key, composed) : composed;
    }

    private uint[] Cache(TileKey key, uint[] output)
    {
        if (composite.Count >= 256) composite.Remove(composite.Keys.First());
        return composite[key] = output;
    }

    public bool HasVisiblePaint(TileKey key)
    {
        foreach (var layer in state.Layers)
            if (layer.Visible && layer.Opacity != 0 && layer.Paint.ContainsKey(key)) return true;
        return false;
    }

    private uint[] CompositeStack(TileKey key, ReadOnlySpan<Layer> layers, bool includePaper)
    {
        var output = new uint[TileKey.Area];
        if (includePaper && Paper != 0) Array.Fill(output, Pixels.FromStraight(Paper));
        byte[]? baseAlpha = null;
        foreach (var layer in layers)
            if (layer.Clip && layer.Visible) { baseAlpha = new byte[TileKey.Area]; break; }
        bool hasBase = false;
        foreach (var layer in layers)
        {
            if (!layer.Clip)
            {
                if (hasBase && baseAlpha != null) Array.Clear(baseAlpha);
                hasBase = false;
            }
            if (!layer.Visible || layer.Opacity == 0 || (layer.Clip && !hasBase) || !layer.Paint.TryGetValue(key, out var tile)) continue;
            uint[]? mask = GetTile(layer.Mask, key);
            if (!layer.Clip) hasBase = true;
            for (int i = 0; i < tile.Length; i++)
            {
                if (tile[i] == 0) continue;
                uint pixel = Adjust(tile[i], layer.Opacity, mask, i);
                if (layer.Clip) pixel = Pixels.Scale(pixel, baseAlpha![i]);
                else if (baseAlpha != null) baseAlpha[i] = Pixels.A(pixel);
                output[i] = Pixels.Over(output[i], pixel, layer.Blend);
            }
        }
        return output;
    }

    public void ClearHistory()
    {
        undo.Clear();
        redo.Clear();
        undoCost = 0;
    }

    internal void RestoreFromFile(Layer[] layers, Guid active)
    {
        state = state with { Layers = layers, Active = active };
        ActiveId = active;
        saved = state;
    }
}
