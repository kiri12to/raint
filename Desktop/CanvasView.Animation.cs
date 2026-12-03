using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Raint.Core;

namespace Raint.Desktop;

public sealed partial class CanvasView
{
    public sealed record OnionPreview(Document Document, uint Tint, double Opacity);
    private IReadOnlyList<OnionPreview> onions = Array.Empty<OnionPreview>();
    private readonly Dictionary<(Document Frame, TileKey Tile), BitmapSource> onionTiles = new();
    private readonly Dictionary<(Document Frame, TileKey Tile), BitmapSource> playbackTiles = new();
    private bool playing;
    public bool Playing
    {
        get => playing;
        set
        {
            if (playing == value) return;
            playing = value;
            playbackTiles.Clear();
            bitmaps.Clear();
            InvalidateVisual();
        }
    }
    private bool OnionActive => !Playing && onions.Count != 0;

    public void SetOnions(IReadOnlyList<OnionPreview> previews)
    {
        if (onions.Count == previews.Count && onions.SequenceEqual(previews)) return;
        onions = previews;
        onionTiles.Clear();
        bitmaps.Clear();
        InvalidateVisual();
    }

    public void SetFrame(Document frame) => AssignDocument(frame, preserveView: true);

    private BitmapSource? DisplayTile(Document doc, TileKey key)
    {
        if (Playing && playbackTiles.TryGetValue((doc, key), out var playbackTile)) return playbackTile;
        if (!Playing && bitmaps.TryGetValue(key, out var workingTile)) return workingTile;
        if (!doc.HasVisiblePaint(key)) return null;
        var bitmap = Codec.Bitmap(TileKey.Edge, TileKey.Edge, doc.Composite(key, includePaper: !OnionActive));
        if (Playing)
        {
            if (playbackTiles.Count >= 512) playbackTiles.Remove(playbackTiles.Keys.First());
            playbackTiles[(doc, key)] = bitmap;
        }
        else
        {
            if (bitmaps.Count >= 768) bitmaps.Remove(bitmaps.Keys.First());
            bitmaps[key] = bitmap;
        }
        return bitmap;
    }

    private void DrawOnions(DrawingContext drawing, Rect bounds)
    {
        if (!OnionActive || bounds.IsEmpty) return;
        var doc = Document!;
        int x0 = Math.Max(0, (int)bounds.Left / TileKey.Edge), y0 = Math.Max(0, (int)bounds.Top / TileKey.Edge);
        int x1 = Math.Min((doc.Width - 1) / TileKey.Edge, (int)bounds.Right / TileKey.Edge);
        int y1 = Math.Min((doc.Height - 1) / TileKey.Edge, (int)bounds.Bottom / TileKey.Edge);
        foreach (var ghost in onions)
        {
            drawing.PushOpacity(ghost.Opacity);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var key = new TileKey(x, y);
                var address = (ghost.Document, key);
                if (!onionTiles.TryGetValue(address, out var bitmap))
                {
                    if (!ghost.Document.HasVisiblePaint(key)) continue;
                    var source = ghost.Document.Composite(key, includePaper: false, cache: false);
                    var tinted = new uint[source.Length];
                    for (int i = 0; i < tinted.Length; i++)
                        tinted[i] = Pixels.Scale(ghost.Tint, Pixels.A(source[i]));
                    bitmap = Codec.Bitmap(TileKey.Edge, TileKey.Edge, tinted);
                    if (onionTiles.Count >= 384) onionTiles.Remove(onionTiles.Keys.First());
                    onionTiles[address] = bitmap;
                }
                drawing.DrawImage(bitmap, new Rect(key.Left, key.Top, TileKey.Edge, TileKey.Edge));
            }
            drawing.Pop();
        }
    }
}
