# Localizing Zenkei

Zenkei's text lives in standard .NET `.resx` resources and is looked up through the
[ResXLocalization](https://rent-a-developer.github.io/ResXLocalization/) library, the
approach Avalonia [recommends](https://docs.avaloniaui.net/docs/app-development/localizing).
English is the only language so far; everything below is what it takes to add another,
and how to write code that stays translatable.

## Where things are

| What | Where |
| --- | --- |
| The English text (the neutral language) | `PanoTool/Resources/Strings.resx` |
| A translation | `PanoTool/Resources/Strings.<culture>.resx` (`Strings.de.resx`, `Strings.pt-BR.resx`) |
| The short way to text from code | `PanoTool/Localization/Loc.cs` |
| Attributes for the property grid | `PanoTool/Localization/LocalizedAttributes.cs` |
| Tests that guard all of it | `Zenkei.Tests/LocalizationTests.cs` |

The library generates a class of typed keys from `Strings.resx`
(`Zenkei.Resources.StringsKeys`), one field per entry. It is imported in every file of
the application as `S`, so a key that is misspelt, renamed or removed is a build error
where it is used.

## Adding a translation

1. Copy `Strings.resx` to `Strings.<culture>.resx` in the same folder.
2. Translate the `<value>` of each entry. Keep the names. An entry you leave out falls
   back to English, and a regional translation falls back to its language first
   (`de-AT` → `de` → English).
3. Build. The language appears by itself under **Preferences ▸ Language**, listed by its
   own name.

The language is applied when the program starts, so changing it asks for a restart.
"System default" follows the operating system's display language. Number and date
formats always follow the system's region, not the chosen language.

### The format of a value

Values are [ICU MessageFormat](https://unicode-org.github.io/icu/userguide/format_parse/messages/)
patterns:

| Pattern | Meaning |
| --- | --- |
| `{0}`, `{1}` | An argument, filled in by the program. Numbers that need a fixed format arrive already formatted. |
| `{0, plural, one {# scene} other {# scenes}}` | Wording that depends on a count; `#` is the count. Use the plural categories of your language (`zero`, `one`, `two`, `few`, `many`, `other`). |
| `''{0}''` | An argument inside apostrophes: double an apostrophe that touches a brace. Elsewhere (`scene's`) write it as it is. |

In menu entries, the letter after `_` is the access key (`_Open…`); pick one that suits
the translated word.

### Name prefixes

The prefix of a name says where the text is used:

| Prefix | Used for |
| --- | --- |
| `Menu_` | Menu entries |
| `Tip_` | Tooltips |
| `Prop_`, `Desc_`, `Category_` | Names, descriptions and groups in the Properties panel |
| `Undo_` | What Edit ▸ Undo calls a step ("Undo Move Marker") |
| `Enum_<Type>_<Member>` | Choices in drop-downs |
| `Icon_` | Names of the built-in marker icons |
| *(none)* | Everything else: dialogs, messages, status lines |

Each entry's `<comment>` names the source files that use it.

### Checking a translation

Start the program with the environment variable `ZENKEI_PSEUDO` set to anything:

```powershell
$env:ZENKEI_PSEUDO = 1; dotnet run --project PanoTool
```

Every text that comes from the resources is then shown ⟦in brackets⟧. Anything on screen
without them is not in `Strings.resx` and would stay English.

A text that cannot be found, or a pattern that does not parse, shows as `!Name!` and is
noted in the Output panel.

## Writing code

### Text in code

`T` and `Fmt` (from `Loc`) and `S` are available everywhere without a `using`:

```csharp
Title = T(S.OpenFailed);                        // plain text
Text  = T(S.ExportingScenes, done, total);      // "Exporting {0}/{1} scenes…"
Text  = T(S.SceneCount, scenes);                // a plural: pass the count as a number
Text  = T(S.DecodedBitmapsMB, live, Fmt(bytes / Mb, "F1"));  // a number with a fixed format
Label = T(MarkerIconTheme.Tabler);              // an enum value: entry Enum_MarkerIconTheme_Tabler
```

ICU has no .NET format specifiers, so `{0:F1}` is not valid in a value. Format the
number with `Fmt` (which uses the user's regional format) and pass the result.

Never build a sentence by joining pieces or by adding an "s": word order and plurals
differ between languages. Use one entry with placeholders, or a plural pattern.

### Text in XAML

```xml
xmlns:l="clr-namespace:RentADeveloper.ResXLocalization.Avalonia;assembly=ResXLocalization.Avalonia"
xmlns:res="using:Zenkei.Resources"

<MenuItem Header="{l:Localize {x:Static res:StringsKeys.Menu_Open}}"/>
```

### The property grid

An attribute can only hold a constant, so these take the *name* of an entry; `nameof`
keeps it checked by the compiler:

```csharp
[Undoable(nameof(S.Undo_EditSceneTitle))]
[LocalizedDisplayName(nameof(S.Prop_Title))]
[LocalizedCategory(nameof(S.Category_Scene)), LocalizedDescription(nameof(S.Desc_DisplayNameForThisScene))]
public string Title { get; set; }
```

Every property shown in the grid needs a `[LocalizedDisplayName]`; without one the grid
shows the property's name from the code.

### Enums

An enum shown in a drop-down has one entry per member, named `Enum_<Type>_<Member>`.
`T(value)` and `EnumDescriptionConverter` find it by that name. An enum the property
grid shows itself also carries `[EnumDisplayName(nameof(S.Enum_<Type>_<Member>))]` on
each member.

### Adding a text

1. Add a `<data>` entry to `Strings.resx`, with a name that says what it is (and the
   prefix for where it is used).
2. Build once so the key is generated, then use `S.<Name>`.

## What is not translated

- **The exported tour page.** Its language belongs to the tour, not to the editor, and
  is not a setting yet.
- **The Output panel's log lines** and command-line output: they are for diagnosis and
  bug reports.
- **The property grid's own text** (its search box and headings). That library has its
  own translations and is asked to follow the chosen language where it has one.
- **Unit symbols** (`ms`, `°/s`), colours and icon-set names.

## What the tests check

`LocalizationTests` fails the build's test run when:

- an entry does not format (a broken pattern, a placeholder left unfilled);
- an `Enum_` entry names no real enum member, or a drop-down enum member has no entry;
- a XAML attribute holds literal text;
- a property shown in the grid has no name from the resources;
- with pseudo-localisation on, the main window or a dialog shows text that did not come
  from the resources.
