using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Zenkei.ViewModels;

namespace Zenkei.Views;

/// <summary>
/// Gives the application the macOS menu bar at the top of the screen.
///
/// <para>
/// Avalonia can export a <see cref="NativeMenu"/> to the system menu bar, but it is a
/// separate object model from the in-window <see cref="Menu"/> the other platforms use
/// (no <c>Command</c> bindings to a live header, no icons, its own shortcut type).
/// Writing the menus a second time would let the two drift apart, so the in-window
/// menu in <c>MainWindow.axaml</c> stays the one place menus are defined and this class
/// <b>mirrors</b> it: every <see cref="MenuItem"/> becomes a <see cref="NativeMenuItem"/>,
/// and the things that change at run time (the Undo/Redo wording, enabled state, the
/// tick on "Show Visible Area", the Open Recent list) are followed as they change.
/// The window's own menu bar is hidden on the Mac, since the system one replaces it.
/// </para>
///
/// <para>Where macOS differs from the other platforms:</para>
/// <list type="bullet">
///   <item>About, Preferences and Quit live in the application menu (the one named after
///     the program), not in Help, Edit and File, so they are lifted out of the mirror
///     and put there.  The Help menu, which only held About, is then empty and dropped.</item>
///   <item>Shortcuts use Cmd where the window's menu uses Ctrl, and Redo is Cmd+Shift+Z.
///     A shortcut with no Ctrl in it (F2, Delete, Alt+Up/Down) is not given to the
///     menu: the system would offer a bare key such as Delete to the menu before a
///     text box could use it.  Those keep working through the window's key bindings
///     but are not printed in the menu.</item>
///   <item>Menu icons are not shown; macOS menus conventionally have none.</item>
///   <item>Access keys (<c>_Open</c>) are a Windows idea; the underscores are removed.</item>
/// </list>
/// </summary>
internal static class NativeMenuMirror
{
    /// <summary>
    /// Builds the system menu bar from <paramref name="source"/> and attaches it to
    /// <paramref name="window"/>, hides <paramref name="source"/>, and puts About /
    /// Preferences in the application menu.  Does nothing off macOS.
    /// </summary>
    public static void Install(Window window, Menu source, MainWindowViewModel vm)
    {
        // Only in a real desktop application: a headless host (the tests) has no system
        // menu bar to show, and hiding the window's menu there would leave no menu at all.
        if (!OperatingSystem.IsMacOS()
            || Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
            return;

        // The application menu is set earlier, from App (see InstallApplicationMenu).
        NativeMenu.SetMenu(window, Build(source, vm).Bar);

        // The system bar replaces the window's own.  Hidden rather than removed: the
        // MenuItems are what the native items follow, and they must stay bound.
        source.IsVisible = false;
    }

    /// <summary>
    /// The two native menus for <paramref name="source"/>: the menu bar (File, Edit, …)
    /// and the application menu's own entries.  Separate from <see cref="Install"/>,
    /// which only works on a Mac, so the structure can be tested anywhere.
    /// </summary>
    internal static (NativeMenu Bar, NativeMenu Application) Build(Menu source, MainWindowViewModel vm)
    {
        // Taken out of the mirror and shown in the application menu instead.
        var appMenuCommands = new HashSet<ICommand?> { vm.AboutCommand, vm.OpenSettingsCommand, vm.ExitCommand };

        var bar = new NativeMenu();
        foreach (var top in source.Items.OfType<MenuItem>())
        {
            var native = Mirror(top, appMenuCommands);
            // A menu whose only entries moved to the application menu (Help) would be an
            // empty heading.
            if (native.Menu is { Items.Count: > 0 })
                bar.Items.Add(native);
        }
        return (bar, BuildApplicationMenu(vm));
    }

    /// <summary>
    /// Gives the application menu (the one named after the program) its About and
    /// Preferences entries.  The menu itself is declared in <c>App.axaml</c>, not built
    /// here: Avalonia makes a default one ("About Avalonia") while the platform starts,
    /// before any of our code, and only a menu already on the Application replaces it.
    /// What can only be known at run time, the translated text and the commands of the
    /// view-model, is filled in here.  Avalonia adds Quit and Hide around them.
    /// </summary>
    public static void InstallApplicationMenu(MainWindowViewModel vm)
    {
        if (!OperatingSystem.IsMacOS() || Application.Current is not { } app) return;

        if (NativeMenu.GetMenu(app) is { } declared)
            ConfigureApplicationMenu(declared, vm);
        else
            NativeMenu.SetMenu(app, BuildApplicationMenu(vm)); // declaration missing: still better than the default
    }

    /// <summary>A fresh application menu, laid out like the one in <c>App.axaml</c>.</summary>
    internal static NativeMenu BuildApplicationMenu(MainWindowViewModel vm)
    {
        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem());
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem());
        ConfigureApplicationMenu(menu, vm);
        return menu;
    }

    /// <summary>Sets the text and commands of the entries in order: About, separator, Preferences.</summary>
    private static void ConfigureApplicationMenu(NativeMenu menu, MainWindowViewModel vm)
    {
        var entries = menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator).ToArray();
        if (entries.Length < 2) return;

        entries[0].Header  = CleanHeader(T(S.Menu_AboutZenkei));
        entries[0].Command = vm.AboutCommand;
        entries[1].Header  = CleanHeader(T(S.Menu_Preferences));
        entries[1].Command = vm.OpenSettingsCommand;
        entries[1].Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta);
    }

    /// <summary>
    /// A native item that follows <paramref name="item"/>.  Entries whose command is in
    /// <paramref name="skip"/> are left out of the submenu.
    /// </summary>
    private static NativeMenuItem Mirror(MenuItem item, ISet<ICommand?>? skip)
    {
        var native = new NativeMenuItem
        {
            Header           = CleanHeader(item.Header),
            IsChecked        = item.IsChecked,
            ToggleType       = item.ToggleType,
            Gesture          = ToMacGesture(item.InputGesture),
            // Avalonia only enables a native item that has a Command (or a Click
            // handler), and then follows the command's CanExecute by itself; without
            // one it is greyed out.  So the command is handed over as it is.
            Command          = item.Command,
            CommandParameter = item.CommandParameter,
        };
        // An entry with no command (a submenu heading, Open Recent) is enabled or not by
        // the window's item, which folds in bindings such as "has recent files".
        if (item.Command == null)
            native.IsEnabled = item.IsEffectivelyEnabled;

        // Follow the in-window item.  Property changes can arrive off the UI thread
        // (a command's CanExecute raised from a worker), the native menu is touched
        // only on it.
        item.PropertyChanged += (_, e) =>
        {
            if (e.Property == MenuItem.HeaderProperty)
                OnUi(() => native.Header = CleanHeader(item.Header));
            else if (e.Property == InputElement.IsEffectivelyEnabledProperty && item.Command == null)
                OnUi(() => native.IsEnabled = item.IsEffectivelyEnabled);
            else if (e.Property == MenuItem.IsCheckedProperty)
                OnUi(() => native.IsChecked = item.IsChecked);
        };

        // A submenu: build it now and again whenever its entries change (the Open
        // Recent list is refilled by the window as files are opened).
        if (item.Items.Count > 0 || item.Name == "RecentFilesMenu")
        {
            native.Menu = new NativeMenu();
            FillSubmenu(native.Menu, item, skip);
            if (item.Items is INotifyCollectionChanged changing)
                changing.CollectionChanged += (_, _) => OnUi(() => FillSubmenu(native.Menu, item, skip));
        }

        return native;
    }

    private static void FillSubmenu(NativeMenu target, MenuItem source, ISet<ICommand?>? skip)
    {
        target.Items.Clear();

        var previousWasSeparator = true;   // no separator first, none doubled
        foreach (var child in source.Items)
        {
            switch (child)
            {
                case Separator when !previousWasSeparator:
                    target.Items.Add(new NativeMenuItemSeparator());
                    previousWasSeparator = true;
                    break;

                case MenuItem mi when skip == null || !skip.Contains(mi.Command):
                    target.Items.Add(Mirror(mi, skip));
                    previousWasSeparator = false;
                    break;
            }
        }

        // Taking items out can leave a separator at the end.
        if (target.Items.Count > 0 && target.Items[^1] is NativeMenuItemSeparator)
            target.Items.RemoveAt(target.Items.Count - 1);
    }

    /// <summary>
    /// The text of a header without its access-key marker: <c>_Open</c> becomes
    /// <c>Open</c>, and a doubled <c>__</c> (a literal underscore, as file names in the
    /// Open Recent list use) becomes one <c>_</c>.
    /// </summary>
    internal static string CleanHeader(object? header)
    {
        var text = header?.ToString() ?? "";
        var result = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '_') { result.Append(text[i]); continue; }
            if (i + 1 < text.Length && text[i + 1] == '_') { result.Append('_'); i++; }
            // a single underscore marks an access key: drop it
        }
        return result.ToString();
    }

    /// <summary>
    /// The Mac shortcut for a window-menu shortcut: Ctrl becomes Cmd, Redo (Ctrl+Y)
    /// becomes the Mac's Cmd+Shift+Z.  Null for a shortcut with no Ctrl, see the class
    /// remarks.
    /// </summary>
    internal static KeyGesture? ToMacGesture(KeyGesture? gesture)
    {
        if (gesture == null || !gesture.KeyModifiers.HasFlag(KeyModifiers.Control)) return null;

        if (gesture.Key == Key.Y && gesture.KeyModifiers == KeyModifiers.Control)
            return new KeyGesture(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift);

        return new KeyGesture(gesture.Key, (gesture.KeyModifiers & ~KeyModifiers.Control) | KeyModifiers.Meta);
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}
