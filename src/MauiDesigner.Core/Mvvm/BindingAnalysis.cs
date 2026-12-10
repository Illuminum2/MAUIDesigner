using System.Collections.Immutable;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>Where the data type of a binding came from.</summary>
public enum DataScopeOrigin
{
    /// <summary>Unknown: no ViewModel was found, or the binding's source cannot be told statically.</summary>
    None,

    /// <summary>An <c>x:DataType</c> on the element or an ancestor: the binding is compiled.</summary>
    DataType,

    /// <summary><c>x:DataType="{x:Null}"</c> or <c>"x:Object"</c>: compiled bindings are off and nothing is checked.</summary>
    Disabled,

    /// <summary>The page's ViewModel found without <c>x:DataType</c> (constructor, naming convention, XAML-created BindingContext).</summary>
    PageContext,

    /// <summary>A <c>DataTemplate</c> without <c>x:DataType</c>: the item type of its items view's <c>ItemsSource</c>.</summary>
    ItemsSource,

    /// <summary>An <c>x:DataType</c> argument of the binding itself.</summary>
    Binding,

    /// <summary><c>Source={RelativeSource AncestorType={x:Type vm:...}}</c>, e.g. a parent ViewModel's command in an item template.</summary>
    RelativeSource
}

/// <summary>The data type bindings in a part of the XAML bind to.</summary>
public sealed record DataScope(ClrTypeName? Type, DataScopeOrigin Origin)
{
    public static DataScope Unknown { get; } = new(null, DataScopeOrigin.None);

    /// <summary>
    /// Whether the XAML compiler compiles bindings in this scope. A <see cref="DataScopeOrigin.RelativeSource"/>
    /// binding is compiled by MAUI 11, not by MAUI 10 (see <see cref="BindingRules"/>).
    /// </summary>
    public bool IsCompiled { get; init; } = Origin is DataScopeOrigin.DataType or DataScopeOrigin.Binding or DataScopeOrigin.RelativeSource;
}

/// <summary>One binding in the XAML text and what it resolves to.</summary>
/// <param name="ElementName">The local name of the element whose property is bound.</param>
/// <param name="ElementRange">The element's extent, as in <see cref="XamlSourceMap"/>.</param>
/// <param name="PropertyName">The bound property as written, e.g. <c>Text</c> or <c>Grid.Row</c>.</param>
/// <param name="ValueRange">The attribute value, or the <c>&lt;Binding&gt;</c> element of a property element.</param>
/// <param name="IsPropertyElement">Written as <c>&lt;Label.Text&gt;&lt;Binding … /&gt;&lt;/Label.Text&gt;</c>, which the designer shows but does not edit.</param>
/// <param name="ResolvedType">The type the path ends at, when it is known.</param>
/// <param name="Member">The member the path ends at, when it names one.</param>
public sealed record BindingSite(
    string ElementName,
    XamlSourceRange ElementRange,
    string PropertyName,
    BindingMarkup Binding,
    XamlSourceRange ValueRange,
    bool IsPropertyElement,
    DataScope Scope,
    ClrTypeName? ResolvedType,
    DataTypeMember? Member);

public enum BindingDiagnosticCode
{
    /// <summary>A path segment names no member of its data type (the compiler's XC0045 when compiled).</summary>
    UnknownMember,

    /// <summary>An <c>x:DataType</c> in the project's namespaces names a type that is not in the build.</summary>
    UnresolvedDataType,

    /// <summary>The page binds without <c>x:DataType</c>, so its bindings are not compiled (XC0022).</summary>
    MissingDataType,

    /// <summary>A <c>DataTemplate</c> without <c>x:DataType</c> inherits the outer one (XC0024).</summary>
    TemplateWithoutDataType,

    /// <summary>The member's type cannot be converted to the bound property's type.</summary>
    TypeMismatch
}

public enum BindingDiagnosticSeverity
{
    Info,
    Warning,
    Error
}

/// <summary>A binding problem, located in the XAML text.</summary>
/// <param name="ElementRange">The extent of the element it concerns.</param>
/// <param name="Range">The text to highlight: the binding, the <c>x:DataType</c> value or the element.</param>
/// <param name="SuggestedDataType">For a missing <c>x:DataType</c>, the type to set.</param>
public sealed record BindingDiagnostic(
    BindingDiagnosticCode Code,
    BindingDiagnosticSeverity Severity,
    string Message,
    XamlSourceRange ElementRange,
    XamlSourceRange Range,
    ClrTypeName? SuggestedDataType = null);

/// <summary>The data type the bindings of one element bind to.</summary>
/// <param name="ElementRange">The element's extent, as in <see cref="XamlSourceMap"/>.</param>
/// <param name="DeclaresDataType">Whether the element's own <c>x:DataType</c> sets <see cref="Scope"/>.</param>
public sealed record ElementScope(XamlSourceRange ElementRange, DataScope Scope, bool DeclaresDataType);

/// <summary>The bindings of a XAML document, the page's ViewModel and the problems found.</summary>
/// <param name="Scopes">The data scope of every element, the page's root first.</param>
public sealed record BindingAnalysis(
    PageDataContext DataContext,
    ImmutableArray<BindingSite> Sites,
    ImmutableArray<BindingDiagnostic> Diagnostics,
    ImmutableArray<ElementScope> Scopes = default)
{
    public ImmutableArray<ElementScope> Scopes { get; init; } = Scopes.IsDefault ? [] : Scopes;

    /// <summary>The data scope of the element with extent <paramref name="elementRange"/>, if it was analysed.</summary>
    public ElementScope? ScopeOf(XamlSourceRange elementRange) =>
        Scopes.FirstOrDefault(scope => scope.ElementRange == elementRange);

    /// <summary>The bindings of the element with extent <paramref name="elementRange"/>.</summary>
    public IEnumerable<BindingSite> SitesOf(XamlSourceRange elementRange) =>
        Sites.Where(site => site.ElementRange == elementRange);

    /// <summary>
    /// The problems of the element with extent <paramref name="elementRange"/> and of the
    /// elements inside it, such as those in its item template.
    /// </summary>
    public IEnumerable<BindingDiagnostic> DiagnosticsWithin(XamlSourceRange elementRange) =>
        Diagnostics.Where(diagnostic =>
            diagnostic.ElementRange.Start >= elementRange.Start && diagnostic.ElementRange.End <= elementRange.End);
}

/// <summary>The types of control properties, for checking that a bound member fits.</summary>
public interface IBindingTargetTypes
{
    /// <summary>
    /// The type of <paramref name="propertyName"/> (as written, e.g. <c>Text</c> or <c>Grid.Row</c>)
    /// on the element <paramref name="elementName"/>, or <c>null</c> when it is not known.
    /// </summary>
    ClrTypeName? PropertyType(System.Xml.Linq.XName elementName, string propertyName);
}

/// <summary>
/// What the XAML compiler of a MAUI version compiles, which decides whether an unknown member
/// is an error (the build fails) or a warning (it fails at run time) (docs/mvvm.md section 4).
/// </summary>
/// <param name="CompilesRelativeSourceBindings">
/// Whether a binding with <c>Source={RelativeSource AncestorType=…}</c> and no inline
/// <c>x:DataType</c> is compiled against the ancestor type: MAUI 11's source generator does,
/// MAUI 10 does not (XC0025).
/// </param>
public sealed record BindingRules(bool CompilesRelativeSourceBindings)
{
    public static BindingRules Maui10 { get; } = new(CompilesRelativeSourceBindings: false);

    public static BindingRules Maui11 { get; } = new(CompilesRelativeSourceBindings: true);

    /// <summary>The rules for a project built against <c>Microsoft.Maui.Controls</c> <paramref name="mauiVersion"/>; MAUI 11's when it is unknown.</summary>
    public static BindingRules For(Version? mauiVersion) => mauiVersion is { Major: < 11 } ? Maui10 : Maui11;
}
