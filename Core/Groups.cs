namespace Raint.Core;

public enum LayerPlacement { Above, Below, Inside }

public sealed partial class Document
{
    public const int GroupDepthLimit = 8;

    private IEnumerable<Layer> ParentsOf(Layer layer)
    {
        var id = layer.ParentId;
        while (id is { } next)
        {
            var parent = state.Layers.First(l => l.Id == next);
            yield return parent;
            id = parent.ParentId;
        }
    }

    public int LayerDepth(Layer layer) => ParentsOf(layer).Count();

    private int GroupStart(int end)
    {
        int start = end;
        var group = state.Layers[end];
        while (start > 0 && ParentsOf(state.Layers[start - 1]).Contains(group)) start--;
        return start;
    }

    private (int Start, int Count, int Destination, Guid? Parent)? LayerMove(Guid from, Guid to, LayerPlacement placement)
    {
        if (InEdit || from == to || !Enum.IsDefined(placement)) return null;
        int end = Array.FindIndex(state.Layers, layer => layer.Id == from);
        int targetIndex = Array.FindIndex(state.Layers, layer => layer.Id == to);
        if (end < 0 || targetIndex < 0) return null;
        var source = Layers[end];
        var target = Layers[targetIndex];
        int start = source.IsGroup ? GroupStart(end) : end;
        if ((targetIndex >= start && targetIndex <= end) || (placement == LayerPlacement.Inside && !target.IsGroup)) return null;
        Guid? parent = placement == LayerPlacement.Inside ? target.Id : target.ParentId;
        int depth = LayerDepth(target) + (placement == LayerPlacement.Inside ? 1 : 0);
        int count = end - start + 1;
        if (depth + (source.IsGroup ? Layers.Skip(start).Take(count).Max(LayerDepth) - LayerDepth(source) : 0) > GroupDepthLimit)
            return null;
        int insertion = placement switch
        {
            LayerPlacement.Above => targetIndex + 1,
            LayerPlacement.Inside => targetIndex,
            _ => target.IsGroup ? GroupStart(targetIndex) : targetIndex
        };
        if (insertion > end) insertion -= count;
        return insertion == start && parent == source.ParentId ? null : (start, count, insertion, parent);
    }

    public bool CanMoveLayer(Guid from, Guid to, LayerPlacement placement) => LayerMove(from, to, placement) != null;

    public bool MoveLayer(Guid from, Guid to, LayerPlacement placement)
    {
        if (LayerMove(from, to, placement) is not { } move) return false;
        var layers = state.Layers.ToList();
        var block = layers.GetRange(move.Start, move.Count);
        layers.RemoveRange(move.Start, move.Count);
        if (block[^1].ParentId != move.Parent)
        {
            var source = block[^1].Copy();
            source.ParentId = move.Parent;
            block[^1] = source;
        }
        layers.InsertRange(move.Destination, block);
        Set(state with { Layers = layers.ToArray(), Active = from });
        return true;
    }

    public void GroupLayer(string name = "Group")
    {
        if (Active.IsGroup || Layers.Count >= LayerLimit || LayerDepth(Active) >= GroupDepthLimit) return;
        var list = state.Layers.ToList();
        int index = list.IndexOf(Active);
        var group = new Layer { Name = name, IsGroup = true, ParentId = Active.ParentId };
        var child = Active.Copy();
        child.ParentId = group.Id;
        list[index] = child;
        list.Insert(index + 1, group);
        Set(state with { Layers = list.ToArray(), Active = group.Id });
        EditMask = false;
    }

    public void Ungroup()
    {
        if (!Active.IsGroup) return;
        var list = state.Layers.ToList();
        int end = list.IndexOf(Active), start = GroupStart(end);
        for (int i = start; i < end; i++)
        {
            if (list[i].ParentId != ActiveId) continue;
            var child = list[i].Copy();
            child.ParentId = Active.ParentId;
            list[i] = child;
        }
        list.RemoveAt(end);
        if (list.Count == 0) list.Add(new Layer { Name = "Layer 1" });
        Set(state with { Layers = list.ToArray(), Active = list[Math.Clamp(end - 1, 0, list.Count - 1)].Id });
    }

    private void DuplicateGroup()
    {
        var list = state.Layers.ToList();
        int end = list.IndexOf(Active), start = GroupStart(end);
        int count = end - start + 1;
        if (count + list.Count > LayerLimit) return;
        var branch = list.GetRange(start, count);
        var ids = branch.ToDictionary(l => l.Id, l => Guid.NewGuid());
        var copies = new List<Layer>(count);
        foreach (var layer in branch)
        {
            var copy = layer.Copy();
            copy.Id = ids[layer.Id];
            if (layer.ParentId is { } parent && ids.TryGetValue(parent, out var id)) copy.ParentId = id;
            if (layer == Active) copy.Name += " copy";
            copies.Add(copy);
        }
        list.InsertRange(end + 1, copies);
        Set(state with { Layers = list.ToArray(), Active = copies[^1].Id });
    }

    public void SetVisibility(Guid id, bool visible)
    {
        var list = (Layer[])state.Layers.Clone();
        int index = Array.FindIndex(list, l => l.Id == id);
        if (index < 0 || list[index].Visible == visible) return;
        list[index] = list[index].Copy();
        list[index].Visible = visible;
        Set(state with { Layers = list, Active = ActiveId });
    }

    private uint[] CompositeGroup(TileKey key, Guid? parent, bool includePaper)
    {
        var output = new uint[TileKey.Area];
        if (includePaper && Paper != 0) Array.Fill(output, Pixels.FromStraight(Paper));
        byte[]? stencil = state.Layers.Any(l => l.ParentId == parent && l.Clip && l.Visible) ? new byte[TileKey.Area] : null;
        bool hasBase = false;
        foreach (var layer in state.Layers)
        {
            if (layer.ParentId != parent) continue;
            if (!layer.Clip)
            {
                if (hasBase && stencil != null) Array.Clear(stencil);
                hasBase = false;
            }
            if (!layer.Visible || layer.Opacity == 0 || layer.Clip && !hasBase) continue;
            var tile = layer.IsGroup ? CompositeGroup(key, layer.Id, false) : GetTile(layer.Paint, key);
            if (tile == null) continue;
            uint[]? mask = GetTile(layer.Mask, key);
            if (!layer.Clip) hasBase = true;
            for (int i = 0; i < tile.Length; i++)
            {
                if (tile[i] == 0) continue;
                uint p = Adjust(tile[i], layer.Opacity, mask, i);
                if (layer.Clip) p = Pixels.Scale(p, stencil![i]);
                else if (stencil != null) stencil[i] = Pixels.A(p);
                output[i] = Pixels.Over(output[i], p, layer.Blend);
            }
        }
        return output;
    }

    internal static void ValidateGroups(Layer[] layers)
    {
        var visited = new List<Guid>();
        Build(null, 0);
        if (!visited.SequenceEqual(layers.Select(l => l.Id)))
            throw new InvalidDataException("The project contains a broken layer hierarchy.");

        void Build(Guid? parent, int depth)
        {
            if (depth > GroupDepthLimit + 1) throw new InvalidDataException("The project contains too many nested groups.");
            foreach (var layer in layers)
            {
                if (layer.ParentId != parent) continue;
                if (layer.IsGroup) Build(layer.Id, depth + 1);
                visited.Add(layer.Id);
            }
        }
    }
}
