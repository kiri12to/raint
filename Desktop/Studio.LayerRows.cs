using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private const string LayerDragFormat = "Raint.Layer.Row";
    private Point layerDragOrigin;
    private Guid? layerDragId;
    private Document? layerDragDocument;
    private Border? layerDropIndicator;
    private long previousLayerScroll;

    private ListBoxItem CreateLayerRow(FrameworkElement row, Layer layer)
    {
        var content = new Grid();
        content.Children.Add(row);
        content.Children.Add(new Border { Visibility = Visibility.Collapsed, IsHitTestVisible = false, CornerRadius = new(2) });
        var item = new ListBoxItem { Tag = layer.Id, DataContext = RowState(layer), Content = content, IsSelected = layer.Id == Doc.ActiveId };
        var menu = PopupMenu(item);
        item.ContextMenu = menu;
        item.ContextMenuOpening += (_, args) =>
        {
            if (!CanCommand()) { args.Handled = true; return; }
            item.IsSelected = true;
            menu.Items.Clear();
            foreach (var command in LayerCommands()) menu.Items.Add(command);
        };
        return item;
    }

    private void InitializeLayerInteractions()
    {
        LayerList.AllowDrop = true;
        LayerList.PreviewMouseLeftButtonDown += (_, args) =>
        {
            var origin = args.OriginalSource as DependencyObject;
            layerDragId = Up<ButtonBase>(origin) == null && LayersFrom(origin)?.Tag is Guid id ? id : null;
            layerDragOrigin = args.GetPosition(LayerList);
        };
        LayerList.PreviewMouseLeftButtonUp += (_, _) => layerDragId = null;
        LayerList.PreviewMouseMove += (_, args) =>
        {
            if (layerDragId is not { } id || layerDragDocument != null || args.LeftButton != MouseButtonState.Pressed || !CanCommand()) return;
            var distance = args.GetPosition(LayerList) - layerDragOrigin;
            if (Math.Abs(distance.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(distance.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            layerDragDocument = Doc;
            args.Handled = true;
            try { DragDrop.DoDragDrop(LayerList, new DataObject(LayerDragFormat, string.Empty), DragDropEffects.Move); }
            finally
            {
                layerDragId = null;
                layerDragDocument = null;
                ClearLayerDropIndicator();
            }
        };
        LayerList.PreviewDragOver += (_, args) =>
        {
            if (!args.Data.GetDataPresent(LayerDragFormat)) return;
            ClearLayerDropIndicator();
            args.Handled = true;
            args.Effects = DragDropEffects.None;
            if (Up<ScrollViewer>(args.OriginalSource as DependencyObject) is { } scroll && Environment.TickCount64 - previousLayerScroll >= 70)
            {
                double y = args.GetPosition(scroll).Y;
                if (y <= 20) { scroll.LineUp(); previousLayerScroll = Environment.TickCount64; }
                else if (y >= scroll.ActualHeight - 20) { scroll.LineDown(); previousLayerScroll = Environment.TickCount64; }
            }
            if (LayerDropTarget(args) is not { } target) return;
            args.Effects = DragDropEffects.Move;
            layerDropIndicator = (Border)((Grid)target.Row.Content).Children[1];
            layerDropIndicator.BorderBrush = C("Accent");
            layerDropIndicator.BorderThickness = target.Placement switch
            {
                LayerPlacement.Above => new(0, 2, 0, 0),
                LayerPlacement.Below => new(0, 0, 0, 2),
                _ => new(2)
            };
            layerDropIndicator.Visibility = Visibility.Visible;
        };
        LayerList.PreviewDragLeave += (_, _) => ClearLayerDropIndicator();
        LayerList.PreviewDrop += (_, args) =>
        {
            if (!args.Data.GetDataPresent(LayerDragFormat)) return;
            args.Handled = true;
            args.Effects = DragDropEffects.None;
            if (LayerDropTarget(args) is { } target && Doc.MoveLayer(layerDragId!.Value, (Guid)target.Row.Tag, target.Placement))
                args.Effects = DragDropEffects.Move;
        };
    }

    private (ListBoxItem Row, LayerPlacement Placement)? LayerDropTarget(DragEventArgs args)
    {
        if (!CanCommand() || !ReferenceEquals(layerDragDocument, Doc) || layerDragId is not { } from ||
            LayersFrom(args.OriginalSource as DependencyObject) is not { Tag: Guid to } row || row.ActualHeight <= 0) return null;
        var layer = Doc.Layers.FirstOrDefault(layer => layer.Id == to);
        if (layer == null) return null;
        double at = args.GetPosition(row).Y / row.ActualHeight;
        var placement = layer.IsGroup && at is > .27 and < .73 ? LayerPlacement.Inside : at < .5 ? LayerPlacement.Above : LayerPlacement.Below;
        return Doc.CanMoveLayer(from, to, placement) ? (row, placement) : null;
    }

    private void ClearLayerDropIndicator()
    {
        if (layerDropIndicator != null) layerDropIndicator.Visibility = Visibility.Collapsed;
        layerDropIndicator = null;
    }

    private void DeleteLayer()
    {
        if (!CanCommand()) return;
        Doc.RemoveLayer();
        Report("Layer deleted");
    }
}
