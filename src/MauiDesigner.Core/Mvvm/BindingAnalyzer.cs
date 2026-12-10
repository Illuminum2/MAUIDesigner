using System.Collections.Immutable;
using System.Xml.Linq;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// Finds the bindings of a XAML page, resolves each against the data type in scope and reports
/// what does not fit, the way the XAML compiler checks compiled bindings but before a build:
/// <list type="bullet">
/// <item>The page's scope is its <c>x:DataType</c>, or else its ViewModel found by <see cref="PageDataContext"/>.</item>
/// <item>An <c>x:DataType</c> on any element opens a new scope; <c>{x:Null}</c> turns checking off.</item>
/// <item>A <c>DataTemplate</c> without <c>x:DataType</c> binds to the item type of the <c>ItemsSource</c>
/// (or <c>BindableLayout.ItemsSource</c>) of the element it belongs to.</item>
/// <item>A binding with <c>Source={RelativeSource AncestorType={x:Type vm:...}}</c> binds to that type;
/// other sources are not checked.</item>
/// </list>
/// It reads the XAML text rather than the designer's document, because item templates are not
/// part of that document.
/// </summary>
public sealed class BindingAnalyzer
{
    private static readonly XNamespace X = XamlTypeNames.XamlLanguageNamespace;
    private static readonly string[] ItemsSourceProperties = ["ItemsSource", "BindableLayout.ItemsSource"];

    private readonly ProjectTypes _types;
    private readonly IBindingTargetTypes? _targetTypes;
    private readonly XamlTypeNames _names;
    private readonly BindingRules _rules;

    /// <param name="types">The project's compiled types.</param>
    /// <param name="targetTypes">The types of control properties; without them, type mismatches are not reported.</param>
    /// <param name="rules">The compiler's rules; by default those of the MAUI version the project was built against.</param>
    public BindingAnalyzer(ProjectTypes types, IBindingTargetTypes? targetTypes = null, BindingRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(types);
        _types = types;
        _targetTypes = targetTypes;
        _names = new XamlTypeNames(types);
        _rules = rules ?? BindingRules.For(types.MauiVersion);
    }

    /// <exception cref="System.Xml.XmlException"><paramref name="xaml"/> is not well-formed.</exception>
    public BindingAnalysis Analyze(string xaml)
    {
        ArgumentNullException.ThrowIfNull(xaml);
        XElement root = XamlImplicitNamespaces.Parse(xaml, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo).Root
            ?? throw new System.Xml.XmlException("The XAML document has no root element.");
        PageDataContext context = PageDataContext.Resolve(root, _types);
        var run = new Run(this, new XamlSourceScanner(xaml));

        DataScope pageScope = context.Source is DataContextSource.None or DataContextSource.DataType
            ? DataScope.Unknown
            : new DataScope(context.Type, DataScopeOrigin.PageContext);
        run.Visit(root, pageScope, itemType: null);
        run.ReportMissingDataType(root, context);
        return new BindingAnalysis(context, run.Sites.ToImmutable(), run.Diagnostics.ToImmutable(), run.Scopes.ToImmutable());
    }

    /// <summary>The state of one analysis: the text's scanner and what was found so far.</summary>
    private sealed class Run(BindingAnalyzer analyzer, XamlSourceScanner scanner)
    {
        public ImmutableArray<BindingSite>.Builder Sites { get; } = ImmutableArray.CreateBuilder<BindingSite>();

        public ImmutableArray<BindingDiagnostic>.Builder Diagnostics { get; } = ImmutableArray.CreateBuilder<BindingDiagnostic>();

        public ImmutableArray<ElementScope>.Builder Scopes { get; } = ImmutableArray.CreateBuilder<ElementScope>();

        private ProjectTypes Types => analyzer._types;

        public void Visit(XElement element, DataScope scope, ClrTypeName? itemType)
        {
            if (IsPropertyElement(element))
            {
                // <CollectionView.ItemTemplate>: the template inside belongs to the owning element.
                VisitChildren(element, scope, itemType);
                return;
            }

            ElementSpan span = scanner.Scan(element);
            var elementRange = new XamlSourceRange(span.Start, span.End);
            DataScope outer = scope;
            if (element.Attribute(X + "DataType") is { } dataType)
            {
                scope = DeclaredScope(dataType.Value, element, elementRange, ValueRange(span, dataType));
            }
            else if (element.Name.LocalName == "DataTemplate")
            {
                scope = itemType is null ? DataScope.Unknown : new DataScope(itemType, DataScopeOrigin.ItemsSource);
            }

            Scopes.Add(new ElementScope(elementRange, scope, element.Attribute(X + "DataType") is not null));

            if (element.Name.LocalName == BindingMarkup.ExtensionName &&
                element.Ancestors().FirstOrDefault(IsPropertyElement) is { Parent: { } owner } propertyElement)
            {
                // <Label.Text><Binding Path="Name" /></Label.Text>: the property element names the property.
                BindingMarkup elementBinding = BindingMarkup.FromArguments(element.Attributes()
                    .Where(attribute => !attribute.IsNamespaceDeclaration)
                    .Select(attribute => new MarkupArgument(WrittenName(element, attribute), MarkupValue.Of(attribute.Value))));
                string property = propertyElement.Name.LocalName[(propertyElement.Name.LocalName.LastIndexOf('.') + 1)..];
                AddSite(owner, property, elementBinding, elementRange, isPropertyElement: true, scope);
                return;
            }

            int sitesBefore = Sites.Count;
            foreach (XAttribute attribute in element.Attributes())
            {
                if (!attribute.IsNamespaceDeclaration &&
                    attribute.Name.Namespace != X &&
                    BindingMarkup.TryParse(attribute.Value, out BindingMarkup? binding))
                {
                    AddSite(element, WrittenName(element, attribute), binding!, ValueRange(span, attribute), isPropertyElement: false, scope);
                }
            }

            VisitChildren(element, scope, ItemTypeOf(sitesBefore));
            if (element.Name.LocalName == "DataTemplate" && element.Attribute(X + "DataType") is null &&
                outer.Type is not null && Sites.Count > sitesBefore)
            {
                Diagnostics.Add(new BindingDiagnostic(
                    BindingDiagnosticCode.TemplateWithoutDataType,
                    BindingDiagnosticSeverity.Warning,
                    $"This DataTemplate has no x:DataType, so the compiler binds it to {outer.Type.DisplayName}" +
                    (itemType is null ? "." : $"; its items are {itemType.DisplayName}."),
                    elementRange,
                    new XamlSourceRange(span.Start, span.StartTagEnd),
                    itemType));
            }
        }

        public void ReportMissingDataType(XElement root, PageDataContext context)
        {
            if (context.Source == DataContextSource.DataType ||
                !Sites.Any(site => site.Scope.Origin is DataScopeOrigin.PageContext or DataScopeOrigin.None))
            {
                return;
            }

            ElementSpan span = scanner.Scan(root);
            string message = context.Type is null
                ? "The page has no x:DataType, so its bindings are neither compiled nor checked."
                : $"The page has no x:DataType, so its bindings are not compiled. Its ViewModel appears to be {context.Type.DisplayName} ({Describe(context.Source)}).";
            Diagnostics.Add(new BindingDiagnostic(
                BindingDiagnosticCode.MissingDataType,
                BindingDiagnosticSeverity.Info,
                message,
                new XamlSourceRange(span.Start, span.End),
                new XamlSourceRange(span.Start, span.StartTagEnd),
                context.Type));
        }

        private void VisitChildren(XElement element, DataScope scope, ClrTypeName? itemType)
        {
            foreach (XElement child in element.Elements())
            {
                Visit(child, scope, itemType);
            }
        }

        private DataScope DeclaredScope(string text, XElement element, XamlSourceRange elementRange, XamlSourceRange valueRange)
        {
            XamlTypeReference reference = analyzer._names.ResolveDataType(text, element);
            if (DisablesCompiledBindings(reference))
            {
                return new DataScope(null, DataScopeOrigin.Disabled);
            }

            if (reference.Type is null && reference.InProject)
            {
                Diagnostics.Add(new BindingDiagnostic(
                    BindingDiagnosticCode.UnresolvedDataType,
                    BindingDiagnosticSeverity.Error,
                    $"x:DataType '{text}' is not a type of the project. If it is new, build the project.",
                    elementRange,
                    valueRange));
            }

            return new DataScope(reference.Type, reference.Type is null ? DataScopeOrigin.None : DataScopeOrigin.DataType);
        }

        /// <param name="element">The element whose property is bound.</param>
        /// <param name="valueRange">The binding's text: an attribute value or a <c>&lt;Binding&gt;</c> element.</param>
        private void AddSite(
            XElement element,
            string propertyName,
            BindingMarkup binding,
            XamlSourceRange valueRange,
            bool isPropertyElement,
            DataScope scope)
        {
            ElementSpan span = scanner.Scan(element);
            var elementRange = new XamlSourceRange(span.Start, span.End);
            DataScope source = SourceScope(binding, element, scope);
            PathResolution path = source.Type is null ? PathResolution.Unknown : Resolve(source.Type, binding.Path);
            Sites.Add(new BindingSite(
                element.Name.LocalName,
                elementRange,
                propertyName,
                binding,
                valueRange,
                isPropertyElement,
                source,
                path.Type,
                path.Member));

            if (path.MissingMember is { } missing)
            {
                Diagnostics.Add(new BindingDiagnostic(
                    BindingDiagnosticCode.UnknownMember,
                    source.IsCompiled ? BindingDiagnosticSeverity.Error : BindingDiagnosticSeverity.Warning,
                    $"{propertyName}: '{missing}' is not a public property of {path.MissingOn!.DisplayName}.",
                    elementRange,
                    valueRange));
                return;
            }

            if (path.Type is { } resolved &&
                binding.Converter is null &&
                analyzer._targetTypes?.PropertyType(element.Name, propertyName) is { } target &&
                BindingTypeCompatibility.Check(Types, resolved, target) == TypeCompatibility.Incompatible)
            {
                Diagnostics.Add(new BindingDiagnostic(
                    BindingDiagnosticCode.TypeMismatch,
                    BindingDiagnosticSeverity.Warning,
                    $"{propertyName} is {target.DisplayName}, but '{binding.Path}' is {resolved.DisplayName}. Bind a matching member or add a Converter.",
                    elementRange,
                    valueRange));
            }
        }

        private DataScope SourceScope(BindingMarkup binding, XElement element, DataScope scope)
        {
            if (binding.DataType is { } inline)
            {
                XamlTypeReference reference = analyzer._names.ResolveDataType(inline.Text ?? inline.ToString(), element);
                return DisablesCompiledBindings(reference)
                    ? new DataScope(null, DataScopeOrigin.Disabled)
                    : new DataScope(reference.Type, reference.Type is null ? DataScopeOrigin.None : DataScopeOrigin.Binding);
            }

            if (binding.Source is null)
            {
                return scope;
            }

            // {RelativeSource AncestorType={x:Type vm:MainViewModel}}: for a type that is not an
            // element, MAUI binds to the nearest ancestor whose BindingContext has that type.
            if (binding.Source.Extension is { Name: "RelativeSource" } relative &&
                relative.Named("Mode")?.Text is null or "FindAncestorBindingContext" &&
                relative.Named("AncestorType")?.Extension is { } ancestorType &&
                analyzer._names.ResolveDataType(ancestorType.ToString(), element).Type is { } ancestor &&
                Types.IsAssignableTo(ancestor, WellKnownTypes.BindableObject) != true)
            {
                return new DataScope(ancestor, DataScopeOrigin.RelativeSource) { IsCompiled = analyzer._rules.CompilesRelativeSourceBindings };
            }

            return DataScope.Unknown;
        }

        private PathResolution Resolve(ClrTypeName root, string path)
        {
            if (path is "" or ".")
            {
                return new PathResolution(root, null, null, null);
            }

            ClrTypeName current = root;
            DataTypeMember? member = null;
            foreach (string segment in path.Split('.'))
            {
                int bracket = segment.IndexOf('[');
                string name = (bracket < 0 ? segment : segment[..bracket]).Trim();
                if (name.StartsWith('(') || segment.EndsWith(')'))
                {
                    // An attached property or a cast: not checked.
                    return PathResolution.Unknown;
                }

                if (name.Length > 0)
                {
                    DataTypeInfo? info = Types.Describe(Underlying(current));
                    member = info?.FindMember(name);
                    if (member is null)
                    {
                        return info?.IsComplete == true
                            ? new PathResolution(null, null, name, current)
                            : PathResolution.Unknown;
                    }

                    current = member.Type;
                }

                if (bracket >= 0)
                {
                    if (ItemType(current) is not { } item)
                    {
                        return PathResolution.Unknown;
                    }

                    current = item;
                    member = null;
                }
            }

            return new PathResolution(current, member, null, null);
        }

        private ClrTypeName? ItemTypeOf(int firstSite)
        {
            for (int index = firstSite; index < Sites.Count; index++)
            {
                if (ItemsSourceProperties.Contains(Sites[index].PropertyName) && Sites[index].ResolvedType is { } source)
                {
                    return ItemType(source);
                }
            }

            return null;
        }

        private ClrTypeName? ItemType(ClrTypeName collection) =>
            Types.FindSupertype(collection, WellKnownTypes.GenericIEnumerable)?.TypeArguments[0];

        // {x:Null} turns compiled bindings off explicitly; x:Object does so silently (an anti-pattern,
        // but the bindings then resolve at run time, so they are not errors).
        private static bool DisablesCompiledBindings(XamlTypeReference reference) =>
            reference.IsNull || reference.Type == ClrTypeName.Object;

        private static bool IsPropertyElement(XElement element) => element.Name.LocalName.Contains('.', StringComparison.Ordinal);

        private static string WrittenName(XElement element, XAttribute attribute)
        {
            string? prefix = attribute.Name.Namespace == XNamespace.None ? null : element.GetPrefixOfNamespace(attribute.Name.Namespace);
            return prefix is null ? attribute.Name.LocalName : $"{prefix}:{attribute.Name.LocalName}";
        }

        private static XamlSourceRange ValueRange(ElementSpan span, XAttribute attribute)
        {
            string name = WrittenName(attribute.Parent!, attribute);
            AttributeSpan written = span.Attributes.First(candidate => candidate.Name == name);
            return new XamlSourceRange(written.ValueStart, written.ValueEnd);
        }

        private static ClrTypeName Underlying(ClrTypeName type) =>
            type.FullName == WellKnownTypes.Nullable && type.TypeArguments.Length == 1 ? type.TypeArguments[0] : type;

        private static string Describe(DataContextSource source) =>
            source switch
            {
                DataContextSource.ConstructorParameter => "the page's constructor takes it",
                DataContextSource.NamingConvention => "by its name",
                DataContextSource.BindingContextElement => "set as BindingContext in XAML",
                _ => source.ToString()
            };
    }

    /// <summary>Where a binding path leads: a type and member, a member that is missing, or unknown.</summary>
    private sealed record PathResolution(ClrTypeName? Type, DataTypeMember? Member, string? MissingMember, ClrTypeName? MissingOn)
    {
        public static PathResolution Unknown { get; } = new(null, null, null, null);
    }
}
