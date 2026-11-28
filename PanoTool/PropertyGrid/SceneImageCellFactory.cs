using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.PropertyGrid.Controls;
using Avalonia.PropertyGrid.Controls.Factories;
using Zenkei.Controls;
using Zenkei.Models;
using Zenkei.Services;

namespace Zenkei.PropertyGrid;

/// <summary>
/// Renders any string property decorated with <see cref="SceneImageAttribute"/> as a
/// read-only info label (format, size, dimensions) plus a "Replace…" button.
/// The button fires <see cref="Scene.RequestImageReplace"/> which is injected at runtime
/// by <see cref="Zenkei.ViewModels.SceneListViewModel"/>.
/// Registered by <see cref="Zenkei.Controls.ZenkeiPropertyGrid"/> at priority 3000.
/// </summary>
public class SceneImageCellFactory : AbstractCellEditFactory
{
    public override int ImportPriority => 3000;

    public override Control? HandleNewProperty(PropertyCellContext context)
    {
        if (context.Property.PropertyType != typeof(string)) return null;
        if (!context.Property.Attributes.OfType<SceneImageAttribute>().Any()) return null;

        var infoBlock = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
        };

        var replaceBtn = new Button
        {
            Content = T(S.Replace),
            Padding = new Avalonia.Thickness(8, 2),
            Margin = new Avalonia.Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        replaceBtn.Click += (_, _) =>
        {
            if (context.Target is Scene scene)
                _ = scene.RequestImageReplace?.Invoke();
        };

        var panel = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(replaceBtn, Avalonia.Controls.Dock.Right);
        panel.Children.Add(replaceBtn);
        panel.Children.Add(infoBlock);

        UpdateInfoText(infoBlock, context);
        return panel;
    }

    public override bool HandlePropertyChanged(PropertyCellContext context)
    {
        if (context.CellEdit is not DockPanel panel) return false;
        if (context.Property.PropertyType != typeof(string)) return false;
        if (!context.Property.Attributes.OfType<SceneImageAttribute>().Any()) return false;

        var infoBlock = panel.Children.OfType<TextBlock>().FirstOrDefault();
        if (infoBlock != null)
            UpdateInfoText(infoBlock, context);

        return true;
    }

    private static void UpdateInfoText(TextBlock block, PropertyCellContext context)
    {
        try
        {
            if (context.Target is not Scene scene || string.IsNullOrEmpty(scene.Image))
            {
                block.Text = T(S.NoImage);
                return;
            }

            var store = scene.RuntimeStore;
            if (store == null)
            {
                block.Text = System.IO.Path.GetFileName(scene.Image);
                return;
            }

            var ext    = System.IO.Path.GetExtension(scene.Image);
            var format = ImageInfo.GetFormatName(ext);
            var bytes  = store.GetImageEntrySize(scene.Image);

            (int w, int h)? dims = null;
            using (var s = store.GetImageStream(scene.Image))
            {
                if (s != null)
                {
                    var raw = ImageInfo.ReadDimensions(s);
                    if (raw.HasValue) dims = (raw.Value.width, raw.Value.height);
                }
            }

            block.Text = ImageInfo.FormatInfo(format, bytes, dims,
                SettingsService.Current.ImageInfoStyle);
        }
        catch
        {
            // Suppress any store or format exception so the PropertyGrid keeps rendering.
            block.Text = string.Empty;
        }
    }
}
