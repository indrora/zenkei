using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Zenkei.Services;
using Zenkei.ViewModels;

namespace Zenkei.Views;

public partial class SettingsWindow : DialogWindow
{
    public SettingsWindow()
    {
        InitializeComponent();
        DataContext = new SettingsViewModel();
    }

    private async void OnOkClick(object? sender, RoutedEventArgs e)
    {
        var vm = (SettingsViewModel)DataContext!;
        var prevLookAndFeel = SettingsService.Current.LookAndFeel;

        vm.Commit();

        bool doRestart = false;
        if (vm.LookAndFeel != prevLookAndFeel)
            doRestart = await AskRestartAsync();

        Close();
        if (doRestart) RestartApp();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close();

    private Task<bool> AskRestartAsync() =>
        new ConfirmDialog("Restart required", "Look & Feel changes take effect after a restart.",
            confirmText: "Restart Now", cancelText: "Later").ShowAsync(this);

    private static void RestartApp()
    {
        var exe = Environment.ProcessPath;
        if (exe != null)
        {
            // Re-launch with the same arguments (e.g. a tour file from the command line).
            var psi = new ProcessStartInfo(exe);
            foreach (var a in Environment.GetCommandLineArgs().Skip(1))
                psi.ArgumentList.Add(a);
            Process.Start(psi);
        }

        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
            ?.Shutdown();
    }
}
