using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Zenkei.Views;

/// <summary>Help ▸ About: application icon, name, version and a one-line description.</summary>
public sealed class AboutDialog : Window
{
    public AboutDialog()
    {
        Title                 = "About Zenkei";
        Width                 = 360;
        CanResize             = false;
        SizeToContent         = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar         = false;

        var close = new Button
        {
            Content             = "Close",
            IsDefault           = true,
            IsCancel            = true,
            MinWidth            = 80,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin              = new Thickness(0, 14, 0, 0),
        };
        close.Click += (_, _) => Close();

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 16), Spacing = 4 };

        if (LoadIcon() is { } icon)
            panel.Children.Add(new Image
            {
                Source              = icon,
                Width               = 96,
                Height              = 96,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin              = new Thickness(0, 0, 0, 8),
            });

        panel.Children.Add(new TextBlock
        {
            Text                = "Zenkei",
            FontSize            = 22,
            FontWeight          = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text                = $"Version {VersionText()}",
            Opacity             = 0.7,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text                = "An editor for panoramic virtual tours.\nTours are exported for the Pannellum web viewer.",
            TextAlignment       = TextAlignment.Center,
            TextWrapping        = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin              = new Thickness(0, 10, 0, 0),
        });
        panel.Children.Add(close);

        Content = panel;
    }

    public Task ShowAsync(Window owner) => ShowDialog(owner);

    /// <summary>
    /// The product version without build metadata ("1.2.0", not "1.2.0+3f9c…");
    /// falls back to the assembly version.
    /// </summary>
    internal static string VersionText()
    {
        var assembly = typeof(AboutDialog).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return assembly.GetName().Version?.ToString(3) ?? "unknown";
    }

    // The icon ships only as the multi-size .ico; decoding picks one of its frames.
    // Purely decorative, so any failure just leaves the picture out.
    private static Bitmap? LoadIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://zenkei/Assets/zenkei.ico"));
            return new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }
}
