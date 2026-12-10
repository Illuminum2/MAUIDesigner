using System.Reflection;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Rendering;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Preview;

public sealed class PreviewDocumentRenderer
{
    private readonly IControlCatalog _catalog;
    private readonly ProjectResources _resources;
    private readonly LayoutAdapterRegistry _layoutAdapters = new();
    private ResourceDictionary _scope = new();

    public PreviewDocumentRenderer(IControlCatalog catalog, ProjectResources resources)
    {
        _catalog = catalog;
        _resources = resources;
    }

    public View Materialize(DesignerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();
        _scope = _resources.CreateScope(document);
        View root = Build(document.Root);
        root.Resources = _scope;
        _resources.ReportWarnings();
        return root;
    }

    private View Build(DesignerNode node)
    {
        if (!_catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            return CreatePlaceholder(
                node,
                $"Control type '{node.ControlType.XamlName}' is not registered.");
        }

        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            return CreatePlaceholder(node, placeholderReason!);
        }

        View view;
        try
        {
            view = _catalog.Create(node.ControlType);
            ApplyProperties(view, descriptor, node);
            if (DesignerHandlerProbe.TryGetPlaceholderReason(
                    descriptor.Id,
                    view,
                    out string? handlerFailure))
            {
                return CreatePlaceholder(node, handlerFailure!);
            }

            if (!node.Properties.ContainsKey(nameof(VisualElement.AutomationId)))
            {
                view.AutomationId = $"preview-{node.Id.Value}";
            }
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            return CreatePlaceholder(node, GetReason(exception));
        }

        ILayoutAdapter? adapter;
        try
        {
            adapter = descriptor.AcceptsChildren
                ? _layoutAdapters.Resolve(descriptor)
                : null;
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
            return CreatePlaceholder(node, GetReason(exception));
        }

        foreach (DesignerNode childNode in node.Children.Where(child => !child.IsTemplate))
        {
            View child = Build(childNode);
            try
            {
                if (childNode.ParentPropertyName is string propertyName)
                {
                    SetVisualProperty(view, propertyName, child);
                }
                else if (adapter is not null)
                {
                    adapter.AddChild(view, child, childNode);
                }
                else
                {
                    throw new InvalidOperationException(
                        $"'{node.ControlType.XamlName}' does not accept visual children.");
                }
            }
            catch (Exception exception) when (IsRecoverable(exception))
            {
                TryAddAttachmentPlaceholder(
                    view,
                    adapter,
                    childNode,
                    CreatePlaceholder(childNode, GetReason(exception)));
            }
        }

        return view;
    }

    private void ApplyProperties(
        View view,
        ControlDescriptor descriptor,
        DesignerNode node)
    {
        if (!node.Properties.ContainsKey(nameof(VisualElement.Style)))
        {
            _resources.ApplyImplicitStyle(view, _scope);
        }

        foreach ((string name, DesignerValue designerValue) in node.Properties)
        {
            PropertyDescriptor? propertyDescriptor = descriptor.Properties.FirstOrDefault(
                property =>
                    string.Equals(property.Name, name, StringComparison.Ordinal) &&
                    !property.IsReadOnly);
            if (propertyDescriptor is null)
            {
                continue;
            }

            object? value;
            if (designerValue.Kind == DesignerValueKind.MarkupExtension &&
                _resources.TryResolveResource(designerValue.Text, propertyDescriptor.ValueType, _scope, out object? resource))
            {
                value = resource;
            }
            else if (!TryGetPreviewText(designerValue, out string text))
            {
                continue;
            }
            else if (typeof(ImageSource).IsAssignableFrom(propertyDescriptor.ValueType) && _resources.ResolveImage(text) is { } image)
            {
                value = image;
            }
            else if (!DesignerValueConverter.TryConvert(text, propertyDescriptor.ValueType, out value))
            {
                continue;
            }

            if (GetWritableProperties(descriptor.RuntimeType)
                .TryGetValue(name, out PropertyInfo? property))
            {
                property.SetValue(view, value);
            }
        }
    }

    private static IReadOnlyDictionary<string, PropertyInfo> GetWritableProperties(Type type) =>
        RuntimePropertyCache.GetWritableProperties(type);

    private static bool TryGetPreviewText(DesignerValue value, out string text)
    {
        if (value.Kind == DesignerValueKind.Literal)
        {
            text = value.Text;
            return true;
        }

        if (value.Kind == DesignerValueKind.MarkupExtension &&
            DesignerMarkupPreview.TryGetLiteral(value.Text, out string preview))
        {
            text = preview;
            return true;
        }

        text = string.Empty;
        return false;
    }

    private static void SetVisualProperty(View parent, string propertyName, View child)
    {
        PropertyInfo property = VisualContentProperty.FindAll(parent.GetType())
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Name, propertyName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"Visual property '{propertyName}' is unavailable on '{parent.GetType().FullName}'.");
        property.SetValue(parent, child);
    }

    private static void TryAddAttachmentPlaceholder(
        View parent,
        ILayoutAdapter? adapter,
        DesignerNode childNode,
        View placeholder)
    {
        try
        {
            if (childNode.ParentPropertyName is string propertyName)
            {
                SetVisualProperty(parent, propertyName, placeholder);
            }
            else
            {
                adapter?.AddChild(parent, placeholder, childNode);
            }
        }
        catch (Exception exception) when (IsRecoverable(exception))
        {
        }
    }

    private static Border CreatePlaceholder(DesignerNode node, string reason) =>
        new()
        {
            AutomationId = $"preview-error-{node.Id.Value}",
            Padding = 12,
            Margin = 4,
            BackgroundColor = Color.FromArgb("#FFF1F2"),
            Stroke = Color.FromArgb("#E11D48"),
            StrokeThickness = 1,
            Content = new VerticalStackLayout
            {
                Spacing = 4,
                Children =
                {
                    new Label
                    {
                        Text = $"Could not render {node.ControlType.XamlName}",
                        FontAttributes = FontAttributes.Bold,
                        TextColor = Color.FromArgb("#9F1239")
                    },
                    new Label
                    {
                        Text = reason,
                        FontSize = 12,
                        TextColor = Color.FromArgb("#881337"),
                        LineBreakMode = LineBreakMode.WordWrap
                    }
                }
            }
        };

    private static string GetReason(Exception exception) =>
        exception.InnerException?.Message ?? exception.Message;

    private static bool IsRecoverable(Exception exception) =>
        exception is not OutOfMemoryException and
        not StackOverflowException and
        not AccessViolationException and
        not AppDomainUnloadedException and
        not BadImageFormatException;
}
