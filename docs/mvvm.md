# MVVM support (Phase 3)

Design for first-class MVVM in the designer, built around CommunityToolkit.Mvvm but not tied
to it: find the page's ViewModel in the user's build, show and edit bindings in the
inspector, offer the ViewModel's commands for `Command` properties, and flag bindings that
cannot work. Phase 4 ("Generate form from ViewModel") reuses the same ViewModel model.

Status: **M1 (the Core foundation), M2 (project wiring, read-only UI) and M3 (editing) are
implemented**, with the deferrals listed under [Status](#status). M4 is the plan.

## 1. How MAUI MVVM projects are wired

What the designer has to understand, in the order real projects use it:

| Aspect | Typical form | What the designer does |
|---|---|---|
| Folders and namespaces | `Views/MainPage.xaml` (`MyApp.Views`), `ViewModels/MainViewModel.cs` (`MyApp.ViewModels`), `Models/` (`MyApp.Models`); sometimes ViewModels in a separate class library | Reads every project assembly it is given; the naming convention maps `.Views` to `.ViewModels` |
| Naming | `MainPage` ↔ `MainViewModel` or `MainPageViewModel`; `ProductView` ↔ `ProductViewModel` | Convention is the last resort when nothing declares the ViewModel |
| Declaring the type | `x:DataType="vm:MainViewModel"` on the page (MAUI 9+ warns XC0022 on bindings without it; compiled bindings are required for NativeAOT/full trimming). Also `{x:Type vm:MainViewModel}`, generics as `vm:Box(x:Boolean)`, and in .NET 10 the global XAML namespace (`[assembly: XmlnsDefinition("http://schemas.microsoft.com/dotnet/maui/global", "MyApp.ViewModels")]`) so the prefix can be dropped | `x:DataType` is the primary source of truth, and what the designer writes |
| Setting the BindingContext | Constructor injection: `public MainPage(MainViewModel vm) { InitializeComponent(); BindingContext = vm; }` with `builder.Services.AddTransient<MainPage>()` / `AddTransient<MainViewModel>()` in `MauiProgram`; or `<ContentPage.BindingContext><vm:MainViewModel /></ContentPage.BindingContext>`; or Shell navigation (`IQueryAttributable`, `[QueryProperty]`), which still sets the context through DI | Reads the compiled page constructor's parameter types and XAML-created contexts; never runs the code |
| Nested scopes | `<DataTemplate x:DataType="models:Product">` in `CollectionView.ItemTemplate`, `ListView`, `BindableLayout.ItemTemplate`; the item type is the `T` of the `ItemsSource` (`ObservableCollection<T>`, `IEnumerable<T>`, a class deriving from one). A template without `x:DataType` silently inherits the outer one (XC0024) | Scope-aware analysis; the item type is inferred from `ItemsSource` and offered as the template's `x:DataType` |
| Reaching the parent ViewModel | `Command="{Binding DeleteCommand, Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}}" CommandParameter="{Binding .}"` in item templates. MAUI 10 compiles bindings with `Source` only with `MauiEnableXamlCBindingWithSourceCompilation` (else XC0025) and an inline `x:DataType=`; MAUI 11's source generator compiles `AncestorType` bindings by itself | `AncestorType` of a non-element type binds to that type |
| Binding options | `Mode`, `Converter={StaticResource …}`, `ConverterParameter`, `StringFormat='{0:C2}'`, `FallbackValue`, `TargetNullValue`, `Source={x:Reference name}`, property-element form `<Label.Text><Binding Path="Name" /></Label.Text>`, `MultiBinding` | All are parsed and kept; a converter turns off type checking; `x:Reference` sources are not checked |
| Anti-patterns | `x:DataType="x:Object"` (silently disables compiled bindings), `x:DataType="{x:Null}"` (explicitly disables) | Both turn checking off for the subtree, as they turn off compiled bindings |

### CommunityToolkit.Mvvm specifics

The members bindings name often do not exist in the source: the Toolkit's source
generators create them at build time.

| Source | Generated member | How the designer sees it |
|---|---|---|
| `[ObservableProperty] private string _name;` (or `name`, `m_name`) | `public string Name { get; set; }` | A property with `[GeneratedCode("…ObservablePropertyGenerator")]` → `MemberOrigin.ObservableProperty` |
| `[ObservableProperty] public partial string Name { get; set; }` (8.4+, C# 14) | the implementing part | Same |
| `[RelayCommand] void Save()` | `public IRelayCommand SaveCommand { get; }` | A command (`…RelayCommandGenerator`) |
| `[RelayCommand] Task RefreshAsync(CancellationToken t)` | `IAsyncRelayCommand RefreshCommand` (the `Async` suffix is dropped) | Command, `IsAsyncCommand` |
| `[RelayCommand] void Delete(Product p)` | `IRelayCommand<Product> DeleteCommand` | Command with `CommandParameterType = Product` |
| `[RelayCommand(CanExecute = nameof(CanSave))]`, `[NotifyCanExecuteChangedFor]`, `[NotifyPropertyChangedFor]` | behaviour only | Nothing to show yet; a later inspector could show the CanExecute method |
| `ObservableObject`, `ObservableValidator` (`HasErrors`), `ObservableRecipient` (`IsActive`) bases | inherited members | Read from `CommunityToolkit.Mvvm.dll` like any base class |
| Hand-written `INotifyPropertyChanged` ViewModels, `ICommand` / MAUI `Command` / `Command<T>` properties | — | Same model: any public instance property is bindable; anything assignable to `ICommand` is a command |

Hence the central decision: **read the compiled assembly**, not the C# sources. Parsing the
sources would mean re-implementing the generators (and every other generator the project
uses); the compiled assembly has the final members. The cost is that the designer only sees
the state of the last build, which the UI must make visible (section 3).

## 2. Layering

Following the existing split (Core is UI-free and tested on any OS; Host is the shared
netstandard2.0 protocol library; App is MAUI):

| Layer | Contents |
|---|---|
| `MauiDesigner.Core/Mvvm` (net10.0) | `ProjectTypes` (metadata reader), `ClrTypeName`, `DataTypeInfo`/`DataTypeMember` (the ViewModel model), `PageDataContext` (which ViewModel a page uses), `BindingAnalyzer` (scopes, path resolution, diagnostics), `BindingTypeCompatibility` |
| `MauiDesigner.Core/Xaml` | `MarkupExtension` (generic `{…}` parse/print), `BindingMarkup` (typed `{Binding}`) |
| `MauiDesigner.Core/Documents` | `SetDataTypeCommand` (writes `x:DataType` and the `xmlns`); bindings themselves are ordinary `SetPropertyCommand`s with a `MarkupExtension` value |
| `MauiDesigner.Host` (netstandard2.0) | M2: finding the project's assembly and its reference directories (reusing `ProjectAssetsReader` and `MetadataReferenceLocator`), the new protocol message |
| `MauiDesigner.App` | M2+: a `ProjectTypesService` singleton (load, file watcher, staleness), the inspector's **Bindings** section, the command picker, warning glyphs in the hierarchy, the status bar summary |
| Hosts (Rider, VS) | M2: send the project's output assembly; later "Go to ViewModel member" |

The Core types are plain records with no reference to `System.Type`, so they can cross the
protocol later (JSON) and Phase 4 can generate forms from `DataTypeInfo` without the App.

## 3. Reading the user's code safely

### Metadata only

`ProjectTypes` reads assemblies with **`System.Reflection.Metadata`** (in the shared
framework, no new package):

- Nothing is loaded into the designer process and no user code runs: no static
  constructors, no module initializers, no DI container.
- No version skew: a net11.0 / MAUI 11 assembly is just metadata to a net10.0 designer.
- Each file is read into memory and closed, so the build can overwrite it (Windows locks
  loaded files).
- Types are decoded lazily, by name, so the BCL reference pack (hundreds of assemblies) costs
  only what is looked up.

`MetadataLoadContext`, which `MauiDesigner.Host` uses for control manifests, was the
alternative. It gives the familiar `System.Type` API, but needs a complete, consistent
reference set: it throws on the first missing assembly while walking a base type, and it
needs a core assembly up front. A ViewModel scan must degrade gracefully instead, because the
reference set is often incomplete (only `obj/` was found, a package cache was cleaned). With
System.Reflection.Metadata a missing assembly just makes a type **incomplete**
(`DataTypeInfo.IsComplete = false`), and the analyzer then does not report "unknown member"
for it. A small table of well-known types (`WellKnownTypes`: the Toolkit's command types,
MAUI `Command`, the BCL collections, `ObservableObject`) keeps commands and collections
recognisable even then. The two readers do different jobs, so both stay.

Type identity is by full metadata name (`ClrTypeName`), with generic arguments substituted
through base types, so `class ProductList : ObservableCollection<Product>` yields item type
`Product`. Type forwarders are followed (reference packs and facades), and primitive types,
which metadata encodes without a reference, are looked up in the core library.

### Finding the assembly (M2)

| Source | How |
|---|---|
| IDE host | New host→designer message `project.info` (added, not changed, per the protocol rules): `{"type":"project.info","projectFile":"…csproj","assemblyPath":"…dll","targetFramework":"net10.0-maccatalyst","referencePaths":["…"]}`, sent after `document.load` on every handshake (the designer watches the build output itself, so the hosts do not resend it after builds; see Status). Visual Studio: `IVsBuildPropertyStorage`/DTE `TargetPath` and `IVsUpdateSolutionEvents` for builds. Rider: the project model's output path, or `dotnet msbuild -getProperty:TargetPath` through the CLI, and its build events. Designers that don't know the message ignore it, so old designers keep working. |
| Standalone / fallback | The nearest `.csproj` above the XAML file (the rule `MauiProjectDetector` uses), then `obj/<Configuration>/<TFM>[/<RID>]/<AssemblyName>.dll`, the latest build first; among the assemblies of one multi-target build, the designer's own platform TFM. `obj/` holds the plain compiler output for every TFM, including Mac Catalyst where `bin/` is an app bundle. A new optional argument `--designer-project <csproj>` lets the host or the user name the project. |

Reference directories, in order: the assembly's folder, the build output
`bin/<Configuration>/<TFM>[/<RID>]/` (on Mac Catalyst it holds every dependency's dll next to
the `.app`), the package folders from `obj/project.assets.json`
(`ProjectAssetsReader`, which also gives project references, the other project assemblies
to scan for ViewModels), and the `Microsoft.NETCore.App.Ref` pack of the project's TFM
(`MetadataReferenceLocator`).

### Staleness and reloading (M2)

- A `FileSystemWatcher` on the assembly, debounced (~500 ms; a build writes several files),
  reloads `ProjectTypes` and re-analyses. `project.info` from a host triggers the same.
- **Stale build**: when any `*.cs` under the project folder (outside `bin/` and `obj/`) is
  newer than the assembly, the Bindings section shows "ViewModel info is from the last build
  (12:04). Build to refresh." In an IDE that declares the `requestBuild` feature a Build
  button sends `designer.requestBuild`; the IDE builds and the watcher reloads.
  Standalone there is no button (see Status).
- XAML-only edits never need a rebuild: the analysis reads the live XAML text.

## 4. MAUI 10 vs MAUI 11

ViewModel discovery and binding analysis are **independent of the designer's MAUI
version**: they read metadata and XAML text and use no MAUI types. Moving the designer to
MAUI 11 or not changes nothing in this document's Core work.

What the 10-vs-11 question does affect:

| Feature | Impact of a MAUI 10 designer on a MAUI 11 project |
|---|---|
| Canvas rendering | Controls render with MAUI 10's implementation; MAUI 11 layout or control changes are not visible (existing, not MVVM-specific) |
| Inspector property list and binding target types | Come from the designer's MAUI 10 controls. A property added in MAUI 11 is missing from the inspector, and a binding to it has no target type, so only its type mismatch check is skipped (never a false error) |
| Project control packages (`build-host`, project host) | A package built for net11 / MAUI 11 cannot load into a net10 designer (risk 1 in `MULTIPLATFORM.md`) |
| Binding rules | MAUI 11's source generator compiles `RelativeSource AncestorType` and `x:Reference` bindings without an inline `x:DataType`; MAUI 10 needs `MauiEnableXamlCBindingWithSourceCompilation` and `x:DataType=`. The analyzer's severities for such bindings follow **the project's** MAUI version, read by `ProjectTypes` from the assembly's reference to `Microsoft.Maui.Controls` (M4), not the designer's |
| Runtime preview (`runPreview`) | Runs the designer's MAUI |

**Recommendation:** keep the designer on MAUI 10 for Phase 3; nothing here waits for the
decision. Decide 10 vs 11 on rendering and package grounds: build **one designer per MAUI
major**, chosen by the host from the project's `Microsoft.Maui.Controls` version in
`project.assets.json`, and make MAUI 11 the default soon (MAUI 10 support ends May 2027).

## 5. Finding the page's ViewModel

`PageDataContext.Resolve` looks, in order:

1. **`x:DataType` on the root**, in any form (`vm:X`, `{x:Type vm:X}`, global namespace,
   generics). If it names a type that is not in the build, the source is still `DataType`
   with no type, and the analyzer reports `UnresolvedDataType` ("build the project").
2. **A BindingContext created in XAML** (`<ContentPage.BindingContext><vm:X /></…>`).
3. **Constructor injection**: the compiled `x:Class`'s public constructors, longest first;
   the first parameter that is a ViewModel candidate.
4. **Naming convention**: `MainPage` → `MainViewModel`, `MainPageViewModel`; on several
   matches, the one in the mirrored namespace (`.Views` → `.ViewModels`), else none, with the
   matches as `Candidates` to offer.

A ViewModel candidate is a concrete, non-generic project class named `*ViewModel`, or one
that implements `INotifyPropertyChanged` without being a MAUI `BindableObject` (pages,
controls) or a collection.

Not detected (documented limits): contexts set by code other than a constructor parameter
(`BindingContext = new X()` or a service locator inside the constructor; detectable later
by scanning the constructor's IL for `newobj`/`GetService<T>` before `set_BindingContext`),
and contexts set by a parent (a `ContentView` used inside another page). For those the user
sets the ViewModel explicitly.

**Overriding.** The Bindings section's data-context picker lists `ProjectTypes.ViewModels`
(and "Other type…"). Choosing one writes **`x:DataType`** on the page with
`SetDataTypeCommand`, declaring `xmlns:vm="clr-namespace:…"` if no prefix maps that
namespace yet. This is the idiomatic MVVM fix (it also turns on compiled bindings), so the
designer has no hidden settings file; "None" removes `x:DataType`.

## 6. Reading and writing bindings

- `MarkupExtension` parses attribute markup exactly as MAUI's parser does (commas, `'`/`"`
  quotes, `\` escapes, nested `{…}`, the `{}` literal escape) and prints it back, quoting
  only what needs quoting. Arguments keep their order and form; unknown ones round-trip.
- `BindingMarkup` is the typed view (`Path` in positional or `Path=` form, `Mode`,
  `Converter`, `StringFormat`, `Source`, inline `x:DataType`), with `WithPath` and `With`
  editing in place.
- **Writing** a binding is a `SetPropertyCommand` with a `DesignerValue` of kind
  `MarkupExtension`; the formatting-preserving writer patches only that attribute value
  (tested). **Unbinding** sets the literal value back, or removes the attribute.
- **`x:DataType` and `xmlns`**: `SetDataTypeCommand` (page wrapper or view root); the writer
  adds the `xmlns` to the root start tag following its attribute layout. Prefixes: an
  existing prefix for that namespace is reused; otherwise `vm` for `*.ViewModels`, the last
  namespace segment in lower case for others, numbered when taken.
- **Property-element bindings** (`<Label.Text><Binding …/></Label.Text>`) and `MultiBinding`
  are analysed but shown read-only ("edit in XAML"): the document model keeps property
  elements as preserved fragments, and converting between the forms would rewrite markup the
  user chose.
- **Bindings inside item templates** are edited like others (M4): an `XxxTemplate` or
  `BindableLayout.ItemTemplate` property holding one `DataTemplate` with at most one
  element is read as a template node (`DataTemplates`), with its content as nodes below it.
  Other templates (`DataTemplateSelector`, keyed resources, `ViewCell` content, templates
  with several children) stay preserved fragments: analysed and validated, but edited in
  the source.

## 7. Validation

`BindingAnalyzer.Analyze(xaml)` walks the XAML text (not the document model, which has no
nodes inside templates) with scopes:

- Page scope: `x:DataType`, else the inferred ViewModel (`PageContext`), else unknown.
- Any `x:DataType` opens a scope; `{x:Null}` and `x:Object` disable checking below it.
- `DataTemplate` without `x:DataType`: the item type of the `ItemsSource` /
  `BindableLayout.ItemsSource` of the element it belongs to.
- Per binding: inline `x:DataType=` wins; `Source={RelativeSource AncestorType={x:Type T}}`
  for a non-element `T` binds to `T`; other sources (`x:Reference`, `Self`, resources) are
  not checked.
- Paths: dotted members, indexers (`Items[0]` → item type), `.`; attached-property and cast
  segments stop checking. `Nullable<T>` is looked through.

| Code | Severity | When |
|---|---|---|
| `UnknownMember` | Error in a compiled scope (the build fails the same way), Warning otherwise | A path segment is not a public instance property of a **complete** type |
| `UnresolvedDataType` | Error | `x:DataType` maps to the project's namespaces but the type is not in the build (often: not built yet) |
| `MissingDataType` | Info, once per page | Bindings bind to an inferred or unknown context; suggests the inferred ViewModel (quick fix: `SetDataTypeCommand`) |
| `TemplateWithoutDataType` | Warning | A `DataTemplate` with bindings, no `x:DataType`, and an outer type (XC0024); suggests the item type |
| `TypeMismatch` | Warning | No converter, the property type is known (`IBindingTargetTypes`, from the App's catalog) and `BindingTypeCompatibility` says the value cannot reach it: a non-command to `ICommand`, a non-collection to `ItemsSource`, an object to `bool`/a number |

Deliberately not reported: anything on incomplete types, conversions MAUI may perform
(string to number, type converters), bindings with `x:Reference` sources.

Every diagnostic carries the element's extent and the range to highlight, as UTF-16
offsets in the XAML text (the same convention as `XamlSourceMap` and the protocol's source
navigation). Where they show:

- **Inspector**: the Bindings section lists the selected element's diagnostics under its
  bindings; template diagnostics show on the template node (or, for a template kept as a
  fragment, on the items view that owns it).
- **Hierarchy**: a warning glyph on rows whose extent contains diagnostics
  (`BindingAnalysis.DiagnosticsWithin`). Coordinate with the hierarchy refresh work.
- **Status bar**: "2 binding problems" with the most severe colour; clicking selects the
  first.
- **Hosts (later)**: an optional `designer.diagnostics` message with the same ranges, for
  the IDE's error list. Optional because Rider already analyses MAUI XAML.

## 8. UX

Scene Builder's inspector has Properties, Layout and **Code** (fx:id, event handlers). The
MVVM equivalent of Code is **Bindings**: what the element is connected to in the ViewModel.

```
┌ Inspector ──────────────────────────────────────┐
│ Button                          x:Name SaveBtn  │
│ [Search properties]                             │
│ ▸ PROPERTIES                                    │
│ ▸ LAYOUT                                        │
│ ▾ BINDINGS                                      │
│   Data context  MainViewModel ▾   (x:DataType)  │
│   ⓘ From the last build, 12:04. Build to refresh│
│                                                 │
│   Command        [SaveCommand          ▾] ✕     │
│                   IRelayCommand · CanExecute    │
│   CommandParam.  [—                    ▾]       │
│   Text           {Binding Title}       ✎ ✕      │
│                   string · Title (observable)   │
│   IsVisible      {Binding IsNotBusy}   ✎ ✕      │
│   ⚠ IsEnabled: 'CanSve' is not a property of    │
│     MainViewModel                    [Fix…]     │
│                                                 │
│   [+ Bind property ▾]                           │
│     Property [IsEnabled ▾] → Member [IsBusy ▾]  │
│     Mode [Default ▾]  Converter [none ▾]        │
│     StringFormat [      ]            [Bind]     │
└─────────────────────────────────────────────────┘
```

- **Data context row**: the page's ViewModel and its source ("x:DataType", "constructor",
  "by name"); the picker writes `x:DataType`. Inside a template it shows the template's
  item type.
- **Command rows** for every `ICommand` property of the control (`Command`,
  `SearchCommand`, `ReturnCommand`, `RemainingItemsThresholdReachedCommand`, …): a dropdown of
  the context's commands (`DataTypeInfo.Commands`, with parameter type and async marker);
  choosing one writes `{Binding SaveCommand}`.
- **Bound properties**: each binding with its resolved type and member origin; ✎ opens the
  binding editor (member list filtered by `BindingTypeCompatibility`, Mode, Converter from
  the page's resources, StringFormat, FallbackValue); ✕ unbinds.
- **Properties section**: a bound property shows a link glyph and the binding text
  read-only, with "Edit binding" jumping to the Bindings section, so a literal editor never
  overwrites a binding by accident.
- **Empty states**: "No ViewModel found. Choose one or set x:DataType." / "Build the project
  to see its ViewModels."

## 9. Milestones

| | Scope | Tests |
|---|---|---|
| **M1 Foundation (done)** | Core: metadata reader with Toolkit-generated members, the ViewModel model, `MarkupExtension`/`BindingMarkup`, `PageDataContext`, `BindingAnalyzer` with all codes above, `BindingTypeCompatibility`, `SetDataTypeCommand`; the CommunityToolkit fixture app; the MVVM sample page | Core unit tests against `tests/Fakes/MauiDesigner.Fakes.ViewModels` (a real Toolkit build), formatting-preserving write tests |
| **M2 Project wiring + read-only UI** | Assembly location (`project.info`, `--designer-project`, the `obj/` fallback), reference directories from `project.assets.json`, `ProjectTypesService` (load off the UI thread, watcher, staleness), App `IBindingTargetTypes` over the catalog, read-only Bindings section (context, bindings, diagnostics), hierarchy glyphs, status summary; Rider and VS send `project.info` | Host tests for location; protocol fixtures for `project.info` (Kotlin and .NET); `fake_host.py` sends it; App.Tests (Windows) for the section's view model; manual run on `samples/SampleApp` |
| **M3 Editing** | Bind/unbind, binding editor, command dropdowns, data-context picker (`SetDataTypeCommand`), quick fixes for `MissingDataType`/`TemplateWithoutDataType`, Properties section shows bindings read-only; severities by the project's MAUI version | Core tests for edits; App.Tests; manual |
| **M4 Templates and navigation** | Template editing (select and edit elements inside `ItemTemplate`, needs the document model to treat templates as nodes), parent-ViewModel commands from templates (writes the `RelativeSource` form and `CommandParameter="{Binding .}"`), `designer.diagnostics` and "Go to ViewModel member" (`designer.revealSymbol`) for hosts | Core, protocol fixtures, Rider/VS tests |
| Phase 4 | Templates incl. "Generate form from ViewModel" from `DataTypeInfo` (members, kinds, writability, item types, commands) | — |

## 10. Sample

`samples/SampleApp` has an MVVM page in the usual layout:
`Views/ProductsPage.xaml(.cs)` (constructor-injected `ProductsViewModel`, `x:DataType`,
an `Entry`/`Button` pair, a `RefreshView`, a `CollectionView` with
`DataTemplate x:DataType="models:Product"` and a swipe-to-delete command reaching the parent
ViewModel through `RelativeSource`), `ViewModels/ProductsViewModel.cs`
(`[ObservableProperty]`, `[RelayCommand]` with `CanExecute`, a typed parameter and an async
command) and `Models/Product.cs`, registered in `MauiProgram` and reachable from the Shell.
CommunityToolkit.Mvvm 8.4.2 (MIT) comes from nuget.org.

The unit-test fixture `tests/Fakes/MauiDesigner.Fakes.ViewModels` (assembly `Contoso.App`)
covers more cases with no MAUI workload: a base ViewModel, partial properties, hand-written
INPC, `ObservableValidator`/`ObservableRecipient`, a derived collection, pages with and
without constructor injection, and `XmlnsDefinition`s. It builds against the fake
`Microsoft.Maui.Controls` (which gained `BindableObject`, `Page`, `ContentPage` and
`XmlnsDefinitionAttribute` for it).

## Status

**Done (M1)**, all in `src/MauiDesigner.Core`:

- `Mvvm/ProjectTypes`, `MetadataAssembly`, `TypeNameProvider`, `MetadataType`,
  `WellKnownTypes`, `ClrTypeName`, `DataTypeInfo`: the metadata reader and model.
- `Mvvm/PageDataContext`, `XamlTypeNames`: the page's ViewModel and XAML type names.
- `Mvvm/BindingAnalyzer`, `BindingAnalysis`, `BindingTypeCompatibility`: validation.
- `Xaml/MarkupExtension`, `Xaml/BindingMarkup`: markup parse and print.
- `Documents/SetDataTypeCommand`.
- Tests in `tests/MauiDesigner.Core.Tests` (`Mvvm/`, `MarkupExtensionTests`).
- In the App, `Catalog/DesignerMarkupPreview` (the canvas shows a binding's
  `FallbackValue`) now uses `BindingMarkup` instead of its own argument splitter.

Checked against a real Mac Catalyst build of `samples/SampleApp`: its `obj/` assembly, with
`bin/Debug/net10.0-maccatalyst/maccatalyst-arm64/` as the reference folder, yields
`ProductsViewModel` (complete) with its generated properties and commands, including
`DeleteCommand`'s `Product` parameter, and `Views/ProductsPage.xaml` analyses with every
binding resolved (the item template against `Product`, the swipe command against the
ViewModel) and no diagnostics. With the `obj/` assembly alone the ViewModel is found
incomplete, its commands and collections are still classified, and nothing is reported.

**Done (M2)**:

- Host: `project.info` (`MessageTypes.ProjectInfo`, `DesignerProjectInfo`,
  `DesignerSession.SetProjectInfo`, which replays it after `document.load` on every
  handshake), `Projects/ProjectAssemblyLocator` (host hints first, then
  `obj/<Configuration>/<TFM>[/<RID>]/`, the latest build first, then platform and RID;
  reference directories from the build output, `project.assets.json` and the reference
  pack), `ProjectAssetsReader.ReadFramework`/`ReadProjectReferences`. Protocol fixtures and
  `docs/PROTOCOL.md` section 7.
- Rider sends `project.info` with the project file (the designer locates the build); Visual
  Studio adds the project's `TargetPath` when the file exists. `--designer-project <csproj>`
  names the project for standalone runs.
- Core: `Mvvm/ProjectTypesService` (loads off the UI thread, serialises every
  `ProjectTypes` access, watches the project folders: a rebuilt assembly reloads after a
  500 ms debounce, a `.cs` newer than the build marks it stale; failures retry), and
  `Mvvm/BindingsInspection` (`BindingSnapshot`, the per-element rows the inspector shows).
- App: `Mvvm/CatalogBindingTargetTypes` (`IBindingTargetTypes` over the control catalog,
  attached properties through their static getters), `Mvvm/DesignerBindings` (project
  discovery, debounced analysis on every XAML change and reload, problems per element), the
  inspector's **Bindings** section (`Panes/InspectorPane.Bindings.cs`), the hierarchy's
  problem glyph (collapsed rows count their descendants) and the status bar's "N binding
  problems" (click selects the first).

**Done (M3)**:

- Core: `Mvvm/BindingEditing` (`BindingMemberChoices`: members by compatibility, commands
  for `ICommand` targets; `BindingEdit`: Mode, Converter, StringFormat and FallbackValue
  applied to an existing binding so unknown arguments survive; `PageResources.ConverterKeys`),
  `SetTemplateDataTypeCommand` (writes `x:DataType` on a `DataTemplate` inside a preserved
  template fragment), and the formatting-preserving writer now patches attribute changes
  inside preserved fragments instead of rewriting the element.
- App: bind (the "Bind property…" picker), unbind (✕), the binding editor (member picker
  filtered by compatibility, Mode, Converter from the page's resources, StringFormat,
  FallbackValue), command pickers for every `ICommand` property, the data-context picker
  (`SetDataTypeCommand`, "None" removes it), "Set x:DataType" quick fixes for
  `MissingDataType` and `TemplateWithoutDataType`, and bound properties in the Properties
  section shown read-only with "Edit binding". Every edit is an undoable document command
  written through the formatting-preserving writer.
- `tools/fake_host.py --project <csproj>` sends `project.info` and, on a page with a bound
  `Entry` and a typed item template (`samples/SampleApp/Views/ProductsPage.xaml`), checks
  through the DevFlow agent that the Bindings section resolves the binding with no problems,
  that unbinding and undo write the expected text, and that the template quick fix writes
  exactly the removed `x:DataType` back.

**Done (M4, templates)**:

- Core: template nodes (`Documents/DataTemplates`, `DesignerNode.IsTemplate`), read by
  `DesignerXamlReader` and written back by both writers with the original formatting;
  `DesignerDocument.Validate` keeps a template under its owner with at most one content
  element, and templates are not wrapped, unwrapped or moved. `SetTemplateDataTypeCommand.For`
  sets a template node's `x:DataType` (or patches a fragment). `Mvvm/AncestorCommands` and
  `Documents/BindAncestorCommandCommand` bind a command property to a page ViewModel command
  with `{Binding Source={RelativeSource AncestorType={x:Type vm:MainViewModel}}, Path=DeleteCommand}`
  and `CommandParameter="{Binding .}"`, declaring the xmlns if needed; the sample's
  `{Binding DeleteCommand, Source=…, x:DataType=…}` form is recognised.
- App: templates are hierarchy rows ("ItemTemplate (DataTemplate)", with their
  `x:DataType`) with their content below them, also in the host hierarchy snapshot; the
  Bindings section of a template element binds against the template's item type; command
  pickers list the page ViewModel's commands after the item's own; a `CollectionView` or
  `CarouselView` shows its item template as one sample item on the canvas (with a
  placeholder item when it has none), selectable there.
- `tools/fake_host.py` checks the template rows, selecting a template `Label` and changing
  its binding path in the binding editor (exact text and undo), the sample on the canvas, and
  choosing `DeleteCommand` for a template `Button` (exact text).

**Done (M4, IDE and project)**:

- Protocol (`docs/PROTOCOL.md` section 8): `host.ready.features` (`requestBuild`,
  `revealSymbol`, `diagnostics`), `designer.requestBuild`/`project.built`,
  `designer.revealSymbol` and the opt-in `designer.diagnostics` (open decisions 3 and 7);
  golden fixtures; `DesignerSession` and the App bridge (diagnostics only to hosts that
  declare the feature, when they change and after each handshake).
- Core: `ProjectTypes.MauiVersion` (the `Microsoft.Maui.Controls` reference) picks
  `BindingRules`: `RelativeSource` bindings count as compiled from MAUI 11 on, so the
  severities follow the project (unknown keeps MAUI 11's rules). `GeneratorSourceOf`/`SymbolOf`
  trace `[ObservableProperty]` and `[RelayCommand]` members to their field or method
  (`ToolkitNames`); `DataTypeCandidates` lists the build's public non-control types.
  `BindingsInspection` pairs `CommandParameter` (any `XParameter` of a command `X`) with its
  command.
- App: a Build button next to the stale and "not built" notes, with the failed build's
  message; Go to on the data context, bound properties, commands and parameters; a
  `CommandParameter` row per command (none, `{Binding .}`, a context member or a text;
  `{Binding .}` is the item in a template); an element's own `x:DataType` (also an item
  template's), set or removed with `SetDataTypeCommand`'s `ElementId`, and "Other type…" for
  the page and elements (`Panes/InspectorPane.BindingActions.cs`).
- Rider: builds through `BuildHost` (falls back to `dotnet build`), navigates with a text
  locator over the project's C# files, highlights binding problems behind the "Show binding
  problems" setting (off by default). Visual Studio: builds with
  `IVsSolutionBuildManager2`, navigates through the code model, lists problems in the Error
  List behind a Tools > Options setting (off by default).
- `tools/fake_host.py --project` declares the features and checks Go to (the generating
  field), an element's "Other type…", the `CommandParameter` row of a template `Button`,
  `designer.diagnostics` for the untyped template, and Build with a failed `project.built`.
- Standalone the designer does not build: it would run the user's MSBuild logic outside the
  IDE, may lack the workloads and environment the IDE has, a Finder-launched app has no
  `dotnet` on its `PATH`, and only the IDE knows the active configuration. The note says to
  build instead.

**Deferred**, and why:

- Templates on the canvas: only an items view's `ItemTemplate`, as one sample item. The
  canvas does not evaluate bindings, so bound labels are empty; `BindableLayout.ItemTemplate`,
  `EmptyViewTemplate` and the Preview mode do not render templates. Dropping into a layout on the canvas
  may be off by one when the layout also has a `BindableLayout.ItemTemplate` node (rare: the
  layout's own children are replaced at runtime); the hierarchy drops by node index.
- Hosts do not resend `project.info` after builds: the designer's watcher sees the new
  assembly. Rider does not send `assemblyPath`; the designer's `obj/` search finds it.
- Go to in Rider and Visual Studio is best effort: Rider's locator reads C# text (no PSI
  lookup), Visual Studio's code model finds types in loaded projects only. Neither was
  tried in a running IDE.

**Not verified**: the Windows UI of the new sections (it compiles, Windows compile check),
Visual Studio's `TargetPath` at runtime, and the watcher inside a real IDE build (it is
unit-tested with files written by the tests, and the e2e run used an existing build).

## Open decisions

1. **MAUI 10 vs 11 for the designer.** Recommendation: as in section 4: keep 10 for Phase 3,
   then one designer per MAUI major chosen from the project's MAUI version, defaulting to 11.
2. **How the designer gets the assembly path.** Recommendation: the host sends `project.info`
   (it knows the active configuration and target), with the `obj/` heuristic as fallback.
   Running `dotnet msbuild -getProperty` in the designer is slower and evaluates the user's
   build logic.
3. **Asking the host to build** ("Build to refresh" button, `designer.requestBuild`).
   Done in M4 for hosts that declare `requestBuild`; standalone there is no button.
4. **Severity of unknown members.** Recommendation: Error when the scope is compiled
   (`x:DataType`), because the build will fail; Warning when the context is only inferred.
5. **Override storage.** Recommendation: write `x:DataType` (idiomatic, enables compiled
   bindings), no designer-only settings file.
6. **Editing bindings inside templates.** Decided and done in M4: templates are document
   nodes (see Status).
7. **Diagnostics in the IDE.** Done in M4: `designer.diagnostics`, shown by Rider and
   Visual Studio only behind a setting that is off by default, since Rider analyses MAUI
   XAML itself and duplicate squiggles would be noise.
8. **New `xmlns` prefix naming** (`vm`, else the namespace's last segment). Recommendation:
   keep; reuse whatever prefix the page already has.
9. **Design-time data** (`d:` sample values, showing ViewModel values on the canvas). Would
   need running user code or a sample-data format. Recommendation: out of scope for Phase 3.

## Sources

- Compiled bindings, XC0022–XC0025, generics in `x:DataType`, `x:Object` anti-pattern, MAUI 11
  `RelativeSource` compilation: https://learn.microsoft.com/dotnet/maui/fundamentals/data-binding/compiled-bindings
- CommunityToolkit.Mvvm generators: https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/generators/observableproperty,
  https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/generators/relaycommand
- Relative bindings: https://learn.microsoft.com/dotnet/maui/fundamentals/data-binding/relative-bindings
- The generated code itself: `obj/…/generated/CommunityToolkit.Mvvm.SourceGenerators/` of the
  fixture (build with `-p:EmitCompilerGeneratedFiles=true`).
