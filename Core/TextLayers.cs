namespace Raint.Core;

public sealed record TextLayer(string Content, string Font, int Size, uint Color, int X, int Y,
    bool Bold = false, bool Italic = false, bool RightToLeft = false)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Content) && Content.Length <= 500 &&
        !string.IsNullOrWhiteSpace(Font) && Font.Length <= 160 && Size is >= 4 and <= 600 &&
        Math.Abs((long)X) <= 16384 && Math.Abs((long)Y) <= 16384;
}

public sealed partial class Document
{
    public bool SetEditableText(TextLayer text, int width, int height, uint[] image, bool replace)
    {
        if (InEdit || !text.IsValid || width < 1 || height < 1 || image.Length != (long)width * height) return false;
        var list = state.Layers.ToList();
        int index = list.IndexOf(Active);
        Layer layer;
        if (replace)
        {
            if (Active.Text == null || Active.Locked || ParentsOf(Active).Any(l => l.Locked)) return false;
            layer = Active.Copy(paint: true);
            layer.Paint.Clear();
            list[index] = layer;
        }
        else
        {
            if (Layers.Count >= LayerLimit || Active.IsGroup && LayerDepth(Active) >= GroupDepthLimit) return false;
            layer = new Layer { ParentId = Active.IsGroup ? ActiveId : Active.ParentId };
            list.Insert(index + (Active.IsGroup ? 0 : 1), layer);
        }
        layer.Name = ((text.Content.Length > 38 ? text.Content[..38] + "…" : text.Content).Replace('\r', ' ').Replace('\n', ' ')).Trim();
        layer.Text = text;
        for (int y = Math.Max(0, -text.Y); y < Math.Min(height, Height - text.Y); y++)
        for (int x = Math.Max(0, -text.X); x < Math.Min(width, Width - text.X); x++)
        {
            uint p = image[y * width + x];
            if (p == 0) continue;
            var key = TileKey.At(x + text.X, y + text.Y);
            if (!layer.Paint.TryGetValue(key, out var tile)) layer.Paint[key] = tile = new uint[TileKey.Area];
            tile[TileKey.Index(x + text.X, y + text.Y)] = p;
        }
        Set(state with { Layers = list.ToArray(), Active = layer.Id }, layer.Paint.Count * (long)TileKey.Area * sizeof(uint));
        return true;
    }

    public void RasterizeText()
    {
        if (!InEdit && Active.Text != null && !Active.Locked) ChangeLayer(l => l.Text = null);
    }
}
