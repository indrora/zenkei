using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RentADeveloper.ResXLocalization;
using Xunit;
using Zenkei.Icons;
using Zenkei.Localization;
using Zenkei.Models;
using Zenkei.Resources;
using Zenkei.Serialization;
using Zenkei.Services;
using Zenkei.ViewModels;
using Zenkei.Views;
using static Zenkei.Localization.Loc;
using S = Zenkei.Resources.StringsKeys;

namespace Zenkei.Tests;

/// <summary>
/// The application's text: that every entry in Strings.resx is a pattern that formats,
/// that the short ways to it from code work, and that nothing on screen bypasses it.
/// </summary>
public class LocalizationTests
{
    /// <summary>Every entry of the neutral (English) resources: name and pattern.</summary>
    private static List<(string Name, string Pattern)> Entries()
    {
        var set = StringsKeys.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false);
        Assert.NotNull(set);
        return set.Cast<DictionaryEntry>()
                  .Select(e => ((string)e.Key, e.Value as string ?? ""))
                  .OrderBy(e => e.Item1, StringComparer.Ordinal)
                  .ToList();
    }

    [Fact]
    public void EveryText_IsAPatternThatFormats()
    {
        var failures = new List<string>();
        void OnFailed(object? _, LookupFailedEventArgs e) =>
            failures.Add($"{e.Failure.Key}: {e.Failure.Reason} {e.Failure.Exception?.Message}");

        Localizer.Current.LookupFailed += OnFailed;
        try
        {
            var entries = Entries();
            Assert.True(entries.Count > 400, "the resources were not found");

            foreach (var (name, pattern) in entries)
            {
                Assert.False(string.IsNullOrWhiteSpace(pattern), $"{name} is empty");

                // As many arguments as the pattern's highest placeholder asks for.  Whole
                // numbers suit both plain placeholders and plurals.
                var highest = Regex.Matches(pattern, @"\{(\d+)").Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(-1).Max();
                var args = Enumerable.Range(0, highest + 1).Select(i => (object)(i + 2)).ToArray();

                var text = Localizer.Current.Get(name, MessageArguments.FromValues(args), StringsKeys.ResourceManager);

                Assert.False(string.IsNullOrWhiteSpace(text), $"{name} formats to nothing");
                Assert.False(Regex.IsMatch(text, @"\{\d+"), $"{name} leaves a placeholder unfilled: {text}");
                Assert.False(text.StartsWith('!') && text.EndsWith('!') && text.Contains(name), $"{name} was not found");
            }
        }
        finally
        {
            Localizer.Current.LookupFailed -= OnFailed;
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void FormattedText_FillsPlaceholders_ChoosesPlurals_AndKeepsApostrophes()
    {
        Assert.Equal("_Undo", T(S.Menu_Undo));
        Assert.Equal("_Undo Move Marker", T(S.Menu_UndoStep, T(S.Undo_MoveMarker)));

        Assert.Equal("1 scene",  T(S.SceneCount, 1));
        Assert.Equal("2 scenes", T(S.SceneCount, 2));
        Assert.Equal("0 markers", T(S.MarkerCount, 0));

        // An apostrophe in a pattern with placeholders is still an apostrophe.
        var warning = T(S.PartialPanoramaImportWarning, "a.jpg", "\n");
        Assert.Contains("scene's properties", warning);
        Assert.Contains("\na.jpg\n", warning);

        // Numbers that need a fixed format are formatted in code and passed as text.
        Assert.Equal(1.25.ToString("F1", CultureInfo.CurrentCulture), Fmt(1.25, "F1"));
    }

    [Fact]
    public void EnumLabels_ComeFromTheResources_AndEveryEntryNamesARealMember()
    {
        Assert.Equal("Tabler", T(MarkerIconTheme.Tabler));
        Assert.Equal("Only in full screen", EnumDescriptionConverter.Describe(MouseZoomMode.FullScreenOnly));

        // A value without an entry shows its name, not a "missing" marker.
        Assert.Equal("42", EnumDescriptionConverter.Describe((MouseZoomMode)42));

        var enums = typeof(App).Assembly.GetTypes().Where(t => t.IsEnum).ToLookup(t => t.Name);
        foreach (var (name, _) in Entries().Where(e => e.Name.StartsWith("Enum_", StringComparison.Ordinal)))
        {
            var parts = name.Split('_');
            Assert.True(parts.Length == 3, $"{name}: expected Enum_<Type>_<Member>");
            Assert.True(enums[parts[1]].Any(t => Enum.IsDefined(t, parts[2])), $"{name} names no enum member");
        }

        // The other way round for the enums that are shown in drop-downs.
        foreach (var type in new[] { typeof(MarkerIconTheme), typeof(MouseZoomMode), typeof(ThemeVariantSetting),
                                     typeof(LookAndFeel), typeof(DockThemeSetting), typeof(ImageInfoStyle) })
            foreach (Enum value in Enum.GetValues(type))
                Assert.True(Loc.TryByName($"Enum_{type.Name}_{value}") != null, $"{type.Name}.{value} has no label");
    }

    [Fact]
    public void PropertyAttributes_GiveTheTextOfTheirEntry()
    {
        var title = typeof(Scene).GetProperty(nameof(Scene.Title))!;
        var category = (System.ComponentModel.CategoryAttribute)Attribute.GetCustomAttribute(title, typeof(System.ComponentModel.CategoryAttribute))!;
        var description = (System.ComponentModel.DescriptionAttribute)Attribute.GetCustomAttribute(title, typeof(System.ComponentModel.DescriptionAttribute))!;
        var undo = (Zenkei.Editing.UndoableAttribute)Attribute.GetCustomAttribute(title, typeof(Zenkei.Editing.UndoableAttribute))!;

        Assert.Equal("Scene", category.Category);
        Assert.Equal("Display name for this scene", description.Description);
        Assert.Equal("Edit Scene Title", undo.Description);

        // Built-in icons name themselves from the resources too.
        Assert.Equal("Arrow Up", MarkerIconLibrary.All.Single(i => i.Name == "arrow-up").DisplayName);
    }

    [AvaloniaFact] // on the UI thread: an unknown language is noted in the log, which the Output panel shows
    public void Language_FallsBackToEnglish_WhenThereIsNoTranslation()
    {
        var uiBefore = CultureInfo.CurrentUICulture;
        var defaultBefore = CultureInfo.DefaultThreadCurrentUICulture;
        var localizerBefore = Localizer.Current.CurrentCulture;
        try
        {
            var languages = Loc.Available();
            Assert.Equal(Loc.English, languages[0].Code);
            Assert.Equal(languages.Count, languages.Select(l => l.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());

            Assert.Equal("de-AT", Loc.Apply("de-AT").Name);
            Assert.Equal("_Undo", T(S.Menu_Undo));
            Assert.Equal("3 scenes", T(S.SceneCount, 3));

            // A code that is no culture at all is ignored, not fatal.
            Loc.Apply("not a language!");
            Assert.Equal("_Undo", T(S.Menu_Undo));
            Loc.Apply(null); // the system's
        }
        finally
        {
            Localizer.Current.CurrentCulture = localizerBefore;
            CultureInfo.CurrentUICulture = uiBefore;
            CultureInfo.DefaultThreadCurrentUICulture = defaultBefore;
        }
    }

    [Fact]
    public void Xaml_HasNoTextWrittenStraightIntoIt()
    {
        // Attributes that hold text a person reads.  A value in braces is a binding or
        // {l:Localize …}; anything else with a letter in it is English that a
        // translation could not reach.
        var literal = new Regex(@"\b(Header|Content|Text|Title|Watermark|PlaceholderText|ToolTip\.Tip|Label)=""([^""{][^""]*)""");
        var offenders = new List<string>();

        var root = Path.Combine(TestData.RepoRoot, "PanoTool");
        foreach (var file in Directory.EnumerateFiles(root, "*.axaml", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file);
            if (relative.StartsWith("obj", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("bin", StringComparison.OrdinalIgnoreCase))
                continue;
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                foreach (Match m in literal.Matches(line))
                    if (m.Groups[2].Value.Any(char.IsLetter))
                        offenders.Add($"{relative}:{number}: {m.Value}");
            }
        }

        Assert.True(offenders.Count == 0, "Text outside Strings.resx:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void EveryPropertyShownInTheGrid_TakesItsNameFromTheResources()
    {
        // Without a display name the grid shows the property's name from the code,
        // which no translation can reach.  A property is shown when it has a category.
        var unnamed =
            from type in typeof(App).Assembly.GetTypes()
            from property in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            where Attribute.IsDefined(property, typeof(LocalizedCategoryAttribute))
               && !Attribute.IsDefined(property, typeof(LocalizedDisplayNameAttribute))
            select $"{type.Name}.{property.Name}";
        Assert.Empty(unnamed);

        // And nothing is left on the plain attributes, whose text is fixed at build time.
        var plain =
            from type in typeof(App).Assembly.GetTypes()
            where type.Namespace?.StartsWith("Zenkei.Models", StringComparison.Ordinal) == true
            from property in type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            from attribute in property.GetCustomAttributes(inherit: false)
            where attribute.GetType() == typeof(System.ComponentModel.DisplayNameAttribute)
               || attribute.GetType() == typeof(System.ComponentModel.CategoryAttribute)
               || attribute.GetType() == typeof(System.ComponentModel.DescriptionAttribute)
            select $"{type.Name}.{property.Name}: [{attribute.GetType().Name}]";
        Assert.Empty(plain);
    }

    /// <summary>The text a window shows: what is drawn, closed menus, and tooltips.</summary>
    private static List<string> TextShownBy(Window window)
    {
        var seen = new List<string>();

        foreach (var block in window.GetVisualDescendants().OfType<TextBlock>())
            if (!string.IsNullOrWhiteSpace(block.Text))
                seen.Add(block.Text!);

        // Empty boxes show their placeholder.
        foreach (var box in window.GetVisualDescendants().OfType<TextBox>())
            if (!string.IsNullOrWhiteSpace(box.PlaceholderText))
                seen.Add(box.PlaceholderText!);

        // Closed menus are not drawn; walk them by their logical children.
        void Walk(MenuItem item)
        {
            if (item.Header is string header) seen.Add(header);
            if (ToolTip.GetTip(item) is string tip) seen.Add(tip);
            foreach (var child in item.GetLogicalChildren().OfType<MenuItem>()) Walk(child);
        }
        foreach (var menu in window.GetVisualDescendants().OfType<Menu>())
            foreach (var top in menu.GetLogicalChildren().OfType<MenuItem>())
                Walk(top);

        foreach (var control in window.GetVisualDescendants().OfType<Control>())
            if (ToolTip.GetTip(control) is string tip && !string.IsNullOrWhiteSpace(tip))
                seen.Add(tip);

        if (!string.IsNullOrWhiteSpace(window.Title)) seen.Add(window.Title!);
        return seen;
    }

    /// <summary>
    /// With pseudo-localisation on, everything from the resources is ⟦bracketed⟧; text
    /// on screen without brackets was written straight into the program.
    /// </summary>
    [AvaloniaFact]
    public async Task Windows_ShowNoTextThatBypassesTheResources()
    {
        SettingsService.ClearRecentFiles();
        Loc.Pseudo = true;
        try
        {
            Assert.Equal("⟦_Undo⟧", T(S.Menu_Undo));

            var vm = new MainWindowViewModel();
            var main = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            vm.FilePickerDelegate = (_, _) => Task.FromResult<IEnumerable<string>>([TestData.File("pano_sunset.jpg")]);
            main.Show();
            await vm.SceneList.AddImageCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            var seen = new List<(string Where, string Text)>();
            seen.AddRange(TextShownBy(main).Select(t => (nameof(MainWindow), t)));

            // The dialogs, most of which are built in code.
            Window[] dialogs =
            [
                new SettingsWindow(),
                new AboutDialog(),
                new NewProjectDialog(),
                new ProjectSettingsDialog(vm.Document, vm.Document.Scenes.Keys),
                new ExportDialog(new ExportRequest("", ExportOptions.Default, OpenFolderWhenDone: false), sceneCount: 3),
                new MarkerIconsDialog(vm),
                new IconSetBrowserDialog(MarkerIconTheme.Fluent),
            ];
            foreach (var dialog in dialogs)
            {
                dialog.Show();
                Dispatcher.UIThread.RunJobs();
                seen.AddRange(TextShownBy(dialog).Select(t => (dialog.GetType().Name, t)));
                dialog.Close();
            }
            main.Close();

            // Not the program's text: the scene's own name and file, bare numbers and
            // symbols, unit symbols (the same in every language), colours, icon names, the property grid's
            // own headings (that library translates them itself), and the lines of the
            // Output panel's log, which is kept in English.
            string[] units = ["ms", "°/s"];
            string[] propertyGrid = ["Name", "Properties", "Search", "Choose your display mode and use some shortcuts"];
            var log = AppLog.Entries.SelectMany(e => new[] { e.Level, e.Message }).ToHashSet();
            bool IsData(string text) =>
                !text.Any(char.IsLetter)
                || text.Contains("pano_sunset", StringComparison.OrdinalIgnoreCase)
                || units.Contains(text)
                || Regex.IsMatch(text, "^#[0-9A-Fa-f]{6,8}$")          // a colour
                || Regex.IsMatch(text, "^[a-z0-9]+(-[a-z0-9]+)*$")     // an icon's name in its set
                || propertyGrid.Contains(text)
                || log.Contains(text);

            var bypassing = seen.Where(t => !t.Text.Contains('⟦') && !IsData(t.Text))
                                .Select(t => $"{t.Where}: {t.Text}").Distinct().OrderBy(t => t).ToList();
            Assert.True(bypassing.Count == 0, "Text on screen that is not in Strings.resx:\n" + string.Join("\n", bypassing));
        }
        finally
        {
            Loc.Pseudo = false;
        }
    }
}
