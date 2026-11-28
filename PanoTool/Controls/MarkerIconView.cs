using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Zenkei.Icons;

namespace Zenkei.Controls;

/// <summary>
/// Shows a marker badge exactly as the panorama canvas draws it, for use in XAML and
/// templates: the Explorer tree, the icon picker, toolbar buttons and menus.
/// Follows the document's icon theme and custom icons.
/// </summary>
public class MarkerIconView : Control
{
    /// <summary>Serialised marker type ("info", "scene", "link", "attachment"): sets the badge colour and default icon.</summary>
    public static readonly StyledProperty<string?> MarkerTypeProperty =
        AvaloniaProperty.Register<MarkerIconView, string?>(nameof(MarkerType), "info");

    /// <summary>
    /// Name of a custom project icon or a <see cref="MarkerIconLibrary"/> icon;
    /// null/empty/unknown = the type's default.
    /// </summary>
    public static readonly StyledProperty<string?> IconNameProperty =
        AvaloniaProperty.Register<MarkerIconView, string?>(nameof(IconName));

    static MarkerIconView()
    {
        AffectsRender<MarkerIconView>(MarkerTypeProperty, IconNameProperty);
    }

    public string? MarkerType
    {
        get => GetValue(MarkerTypeProperty);
        set => SetValue(MarkerTypeProperty, value);
    }

    public string? IconName
    {
        get => GetValue(IconNameProperty);
        set => SetValue(IconNameProperty, value);
    }

    // The theme / custom icons are document-wide state behind a static event: listen
    // only while on screen so discarded views are not kept alive by it.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        MarkerIconRenderer.AppearanceChanged += InvalidateVisual;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        MarkerIconRenderer.AppearanceChanged -= InvalidateVisual;
    }

    // 20 px unless Width/Height say otherwise — a comfortable size beside 12–14 px text.
    protected override Size MeasureOverride(Size availableSize) => new(20, 20);

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;

        // 1 px inset keeps the anti-aliased border inside the control's bounds.
        MarkerIconRenderer.Draw(
            context,
            new Point(Bounds.Width / 2, Bounds.Height / 2),
            size / 2 - 1,
            MarkerType,
            IconName);
    }
}
