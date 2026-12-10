using System.Collections.Immutable;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// What the designer knows about the bindings of one XAML text: the analysis and the data types
/// it involves, read from <see cref="ProjectTypes"/> off the UI thread once, so the inspector
/// and the hierarchy can use it on the UI thread without touching the (not thread-safe) types.
/// </summary>
/// <param name="Xaml">The text that was analysed; results apply only while the document still has it.</param>
/// <param name="Generation">The <see cref="ProjectTypesService.Generation"/> of the types used.</param>
/// <param name="DataTypes">The members of every data type in scope somewhere in the page.</param>
/// <param name="ViewModels">The project's ViewModels, for the data context picker, with the assembly to name for each.</param>
/// <param name="ProjectAssemblyName">The page's own assembly, whose types need no <c>assembly=</c> in their <c>xmlns</c>.</param>
public sealed record BindingSnapshot(
    string Xaml,
    int Generation,
    BindingAnalysis Analysis,
    ImmutableDictionary<ClrTypeName, DataTypeInfo> DataTypes,
    ImmutableArray<(ClrTypeName Type, string? AssemblyName)> ViewModels,
    ImmutableArray<string> ConverterKeys,
    string? ProjectAssemblyName)
{
    /// <exception cref="System.Xml.XmlException"><paramref name="xaml"/> is not well-formed.</exception>
    public static BindingSnapshot Create(ProjectTypes types, string xaml, int generation, IBindingTargetTypes? targetTypes)
    {
        ArgumentNullException.ThrowIfNull(types);
        BindingAnalysis analysis = new BindingAnalyzer(types, targetTypes).Analyze(xaml);
        var dataTypes = ImmutableDictionary.CreateBuilder<ClrTypeName, DataTypeInfo>();
        IEnumerable<ClrTypeName?> scopes = analysis.Scopes.Select(scope => scope.Scope.Type)
            .Concat(analysis.Sites.Select(site => site.Scope.Type))
            .Append(analysis.DataContext.Type);
        foreach (ClrTypeName type in scopes.OfType<ClrTypeName>().Distinct())
        {
            if (types.Describe(type) is { } info)
            {
                dataTypes[type] = info;
            }
        }

        string? projectAssembly = types.ProjectAssemblyNames.FirstOrDefault();
        return new BindingSnapshot(
            xaml,
            generation,
            analysis,
            dataTypes.ToImmutable(),
            types.ViewModels
                .Select(type => (type, types.AssemblyOf(type) is { } assembly && assembly != projectAssembly ? assembly : null))
                .ToImmutableArray(),
            PageResources.ConverterKeys(xaml, types),
            projectAssembly);
    }

    public DataTypeInfo? Describe(ClrTypeName? type) =>
        type is not null && DataTypes.TryGetValue(type, out DataTypeInfo? info) ? info : null;

    /// <summary>The assembly to write in <c>x:DataType</c>'s <c>xmlns</c> for <paramref name="type"/>, when it is not the page's.</summary>
    public string? AssemblyNameFor(ClrTypeName type) =>
        ViewModels.FirstOrDefault(candidate => candidate.Type == type).AssemblyName;
}

/// <summary>A control property that can be bound, with its type.</summary>
public sealed record BindingTargetProperty(string Name, ClrTypeName Type)
{
    public bool IsCommand => Type.FullName == WellKnownTypes.ICommand;
}

/// <summary>A command property of the element and the commands it can bind to.</summary>
/// <param name="ParameterProperty">The property that passes the command's parameter (<c>CommandParameter</c>), if the element has one.</param>
/// <param name="ParameterSite">The binding of <paramref name="ParameterProperty"/>, if it is bound.</param>
public sealed record CommandBindingRow(
    string PropertyName,
    BindingSite? Site,
    ImmutableArray<DataTypeMember> Commands,
    string? ParameterProperty = null,
    BindingSite? ParameterSite = null)
{
    /// <summary>The parameter type of the bound command (<c>IRelayCommand&lt;T&gt;</c>), when it has one.</summary>
    public ClrTypeName? ParameterType => Site?.Member?.CommandParameterType;
}

/// <summary>A bound property: <see cref="Detail"/> is what it resolves to, as in <c>string · Title (observable)</c>.</summary>
/// <param name="CanEdit">Written as an attribute; a <c>&lt;Binding&gt;</c> property element is shown only.</param>
public sealed record BoundPropertyRow(BindingSite Site, string Detail, bool CanEdit);

/// <summary>
/// The Bindings section of the inspector for one element (docs/mvvm.md section 8): its data
/// context and where it comes from, a row per command property, the bound properties and the
/// element's binding problems.
/// </summary>
/// <param name="ContextSource">How the context was found: <c>x:DataType</c>, <c>constructor</c>, <c>by name</c>, ...</param>
/// <param name="SetsPageContext">Whether the element binds to the page's context, which the picker sets as the page's <c>x:DataType</c>.</param>
/// <param name="Unbound">The bindable properties that are not bound, for "Bind property".</param>
/// <param name="IsPage">Whether the element is the page's root, whose <c>x:DataType</c> is the page's.</param>
/// <param name="DeclaresDataType">Whether the element has an <c>x:DataType</c> of its own.</param>
public sealed record BindingsInspection(
    DataScope Context,
    string ContextSource,
    bool SetsPageContext,
    ImmutableArray<CommandBindingRow> Commands,
    ImmutableArray<BoundPropertyRow> Bindings,
    ImmutableArray<BindingDiagnostic> Diagnostics,
    ImmutableArray<BindingTargetProperty> Unbound,
    bool IsPage = false,
    bool DeclaresDataType = false)
{
    /// <param name="elementRange">The element's extent in <see cref="BindingSnapshot.Xaml"/>.</param>
    /// <param name="properties">The element's bindable properties.</param>
    /// <param name="diagnostics">The problems to show for the element.</param>
    public static BindingsInspection Create(
        BindingSnapshot snapshot,
        XamlSourceRange elementRange,
        IReadOnlyList<BindingTargetProperty> properties,
        IEnumerable<BindingDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(properties);
        BindingAnalysis analysis = snapshot.Analysis;
        ElementScope? scope = analysis.ScopeOf(elementRange);
        ElementScope? page = analysis.Scopes.FirstOrDefault();
        bool isPage = page is not null && page.ElementRange == elementRange;
        DataScope context = scope?.Scope ?? DataScope.Unknown;
        // The page's content (a page's root is not a designer element) and everything that
        // inherits its context, but not templates or elements with an x:DataType of their own.
        bool setsPageContext = isPage ||
            (scope is { DeclaresDataType: false } && scope.Scope == page?.Scope && scope.Scope.Origin != DataScopeOrigin.ItemsSource);
        BindingSite[] sites = analysis.SitesOf(elementRange).ToArray();
        ImmutableArray<DataTypeMember> commands = snapshot.Describe(context.Type)?.Commands
            .OrderBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray() ?? [];

        string[] propertyNames = properties.Select(property => property.Name).ToArray();
        ImmutableArray<CommandBindingRow> commandRows = properties
            .Where(property => property.IsCommand)
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .Select(property =>
            {
                string? parameter = AncestorCommands.ParameterProperty(property.Name, propertyNames);
                return new CommandBindingRow(
                    property.Name,
                    sites.FirstOrDefault(site => site.PropertyName == property.Name),
                    commands,
                    parameter,
                    parameter is null ? null : sites.FirstOrDefault(site => site.PropertyName == parameter));
            })
            .ToImmutableArray();
        // Command parameters show with their commands.
        var commandNames = commandRows
            .SelectMany(row => row.ParameterProperty is null ? [row.PropertyName] : new[] { row.PropertyName, row.ParameterProperty })
            .ToHashSet(StringComparer.Ordinal);
        ImmutableArray<BoundPropertyRow> bound = sites
            .Where(site => !commandNames.Contains(site.PropertyName))
            .Select(site => new BoundPropertyRow(site, Detail(site), !site.IsPropertyElement))
            .ToImmutableArray();
        var boundNames = sites.Select(site => site.PropertyName).ToHashSet(StringComparer.Ordinal);
        ImmutableArray<BindingTargetProperty> unbound = properties
            .Where(property => !commandNames.Contains(property.Name) && !boundNames.Contains(property.Name))
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToImmutableArray();

        return new BindingsInspection(
            context,
            Source(analysis, scope, setsPageContext),
            setsPageContext,
            commandRows,
            bound,
            diagnostics.ToImmutableArray(),
            unbound,
            isPage,
            scope?.DeclaresDataType == true);
    }

    /// <summary>What a binding resolves to: <c>string · Title (observable)</c>, or why it is not checked.</summary>
    public static string Detail(BindingSite site)
    {
        ArgumentNullException.ThrowIfNull(site);
        if (site.Scope.Type is null)
        {
            return site.Scope.Origin == DataScopeOrigin.Disabled ? "not checked: compiled bindings are off" : "not checked: unknown source";
        }

        if (site.ResolvedType is null)
        {
            return "not checked";
        }

        string type = site.ResolvedType.DisplayName;
        if (site.Member is not { } member)
        {
            return site.Binding.BindsToContext ? $"{type} · the context itself" : type;
        }

        string origin = member.Origin switch
        {
            MemberOrigin.ObservableProperty => " (observable)",
            MemberOrigin.RelayCommand => member.IsAsyncCommand ? " (async command)" : " (command)",
            _ => string.Empty
        };
        return $"{type} · {member.Name}{origin}";
    }

    private static string Source(BindingAnalysis analysis, ElementScope? scope, bool isPage)
    {
        if (isPage || scope?.Scope.Origin == DataScopeOrigin.PageContext)
        {
            return analysis.DataContext.Source switch
            {
                DataContextSource.DataType => "x:DataType",
                DataContextSource.BindingContextElement => "BindingContext in XAML",
                DataContextSource.ConstructorParameter => "constructor",
                DataContextSource.NamingConvention => "by name",
                _ => string.Empty
            };
        }

        return scope?.Scope.Origin switch
        {
            DataScopeOrigin.DataType => scope.DeclaresDataType ? "x:DataType" : "inherited",
            DataScopeOrigin.Disabled => "compiled bindings off",
            DataScopeOrigin.ItemsSource => "items",
            _ => string.Empty
        };
    }
}
