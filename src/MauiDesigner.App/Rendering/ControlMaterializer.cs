using System.Reflection;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Common;
using MauiDesigner.App.Preview;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Viewport;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Rendering;

/// <summary>
/// Builds the live MAUI controls of the canvas from the document, and draws and handles the
/// canvas's interaction chrome over them (<c>ControlMaterializer.Chrome.cs</c>).
/// </summary>
public sealed partial class ControlMaterializer
{
    private readonly IControlCatalog _catalog;
    // Each element's control (or its placeholder), the root's too. The chrome is drawn
    // around these, so an element's Margin is not part of its outline.
    private readonly Dictionary<ElementId, View> _contents = [];
    private readonly Dictionary<ElementId, View> _views = [];
    // The Grid around each element but the root, which takes its taps and drags.
    private readonly Dictionary<ElementId, Grid> _chromes = [];
    private readonly Dictionary<ElementId, LayoutTarget> _targets = [];
    private readonly LayoutAdapterRegistry _layoutAdapters = new();
    private readonly DesignerWorkspace _workspace;
    private readonly DesignerViewportState _viewport;
    private readonly ElementContextMenu _contextMenu;
    private readonly ProjectResources _resources;
    private readonly DesignerStatus _status;
    private readonly Dictionary<ElementId, string> _placeholderReasons = [];
    // The placeholders' type names, each once, in document order.
    private readonly List<string> _placeholderTypes = [];

    // The project's resources the rendered document sees (ProjectResources.CreateScope).
    private ResourceDictionary _scope = new();
    private ElementId _rootId;

    public ControlMaterializer(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        DesignerViewportState viewport,
        ElementContextMenu contextMenu,
        ProjectResources resources,
        DesignerStatus status)
    {
        _status = status;
        _catalog = catalog;
        _workspace = workspace;
        _viewport = viewport;
        _contextMenu = contextMenu;
        _resources = resources;
        _overlay = new CanvasInteractionOverlay(viewport);
        _snapToGrid = viewport.Snap;
    }

    public View Materialize(DesignerDocument document)
    {
        _contents.Clear();
        _views.Clear();
        _chromes.Clear();
        _targets.Clear();
        _placeholderReasons.Clear();
        _placeholderTypes.Clear();
        ResetChrome();
        _scope = _resources.CreateScope(document);
        _rootId = document.Root.Id;
        View root = Build(document.Root, isRoot: true);
        root.Resources = _scope;
        _contents[_rootId] = root;
        root.SizeChanged += OnElementLayoutChanged;
        ReportPlaceholders();
        return root;
    }

    public bool TryApplyProperty(
        ElementId elementId,
        string propertyName,
        DesignerValue? designerValue)
    {
        if (designerValue is null ||
            !_views.TryGetValue(elementId, out View? view) ||
            propertyName is nameof(Grid.RowDefinitions) or nameof(Grid.ColumnDefinitions))
        {
            return false;
        }

        DesignerNode? node = _workspace.Session.Current.Find(elementId);
        if (node is null ||
            !_catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            return false;
        }

        try
        {
            View layoutTarget = _chromes.GetValueOrDefault(elementId) ?? view;
            if (TryApplyGridPlacement(layoutTarget, propertyName, designerValue))
            {
                return true;
            }

            return TryApplyPropertyValue(view, descriptor, propertyName, designerValue);
        }
        catch (Exception exception) when (IsRecoverableMaterializationFailure(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// Moves or resizes a child of an AbsoluteLayout in place, as <see cref="DesignerWorkspace.SetBounds"/>
    /// does in the document. False when the element is not one, so that the canvas re-renders.
    /// </summary>
    public bool TryApplyBounds(ElementId elementId, RectD bounds)
    {
        if (!_chromes.TryGetValue(elementId, out Grid? chrome) || chrome.Parent is not AbsoluteLayout)
        {
            return false;
        }

        AbsoluteLayout.SetLayoutBounds(chrome, new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        AbsoluteLayout.SetLayoutFlags(chrome, Microsoft.Maui.Layouts.AbsoluteLayoutFlags.None);
        return true;
    }

    /// <summary>
    /// Sets WidthRequest and HeightRequest (null leaves one as it is) of a rendered element in
    /// place, as <see cref="DesignerWorkspace.SetRequestedSize"/> does in the document. False
    /// when the element is not rendered live (a placeholder, say), so that the canvas re-renders.
    /// </summary>
    public bool TryApplyRequestedSize(ElementId elementId, double? width, double? height)
    {
        if (!_views.TryGetValue(elementId, out View? view))
        {
            return false;
        }

        if (width is double widthRequest)
        {
            view.WidthRequest = widthRequest;
        }

        if (height is double heightRequest)
        {
            view.HeightRequest = heightRequest;
        }

        return true;
    }

    private View Build(DesignerNode node, bool isRoot)
    {
        if (!_catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) || descriptor is null)
        {
            View unknown = CreatePlaceholder(node, PlaceholderKind.Unknown, $"{node.ControlType.XamlName} is not in the control catalog.", isContainer: false);
            return isRoot ? unknown : CreateChrome(unknown, node);
        }

        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            View placeholder = CreatePlaceholder(node, PlaceholderKind.DesignTime, placeholderReason!, descriptor.AcceptsChildren);
            return isRoot ? placeholder : CreateChrome(placeholder, node);
        }

        try
        {
            View view = _catalog.Create(node.ControlType);
            ApplyProperties(view, descriptor, node);
            if (DesignerHandlerProbe.TryGetPlaceholderReason(
                    descriptor.Id,
                    view,
                    out string? handlerFailure))
            {
                View placeholder = CreatePlaceholder(node, PlaceholderKind.DesignTime, handlerFailure!, descriptor.AcceptsChildren);
                return isRoot ? placeholder : CreateChrome(placeholder, node);
            }

            if (!isRoot && DesignerInputPolicy.SuppressRuntimeInput(descriptor))
            {
                view.InputTransparent = true;
            }

            if (!node.Properties.ContainsKey(nameof(VisualElement.AutomationId)))
            {
                view.AutomationId = $"designer-{node.Id.Value}";
            }

            _views[node.Id] = view;
            ILayoutAdapter? layoutAdapter = descriptor.AcceptsChildren
                ? _layoutAdapters.Resolve(descriptor)
                : null;
            // Item templates are not views; an items view shows its item template as a sample item.
            foreach (DesignerNode childNode in node.Children.Where(child => !child.IsTemplate))
            {
                View child = Build(childNode, isRoot: false);
                if (childNode.ParentPropertyName is string propertyName)
                {
                    SetVisualProperty(view, propertyName, child);
                }
                else
                {
                    layoutAdapter!.AddChild(view, child, childNode);
                }
            }

            ShowItemTemplateSample(view, node);
            EnsureDesignSize(view, descriptor);
            if (layoutAdapter is not null)
            {
                _targets[node.Id] = new LayoutTarget(
                    view,
                    layoutAdapter,
                    descriptor.DisplayName,
                    IsEmpty: node.Children.All(child => child.IsTemplate) && ShowsNoContent(view));
            }

            if (view is ScrollView scrollView)
            {
                // Scrolling moves the content without laying anything out.
                scrollView.Scrolled += OnElementLayoutChanged;
            }

            return isRoot ? view : CreateChrome(view, node);
        }
        catch (Exception exception) when (IsRecoverableMaterializationFailure(exception))
        {
            View failed = CreatePlaceholder(
                node,
                PlaceholderKind.Failed,
                $"{node.ControlType.XamlName} could not be rendered: {exception.InnerException?.Message ?? exception.Message}",
                descriptor.AcceptsChildren);
            return isRoot ? failed : CreateChrome(failed, node);
        }
    }

    private View CreateChrome(View content, DesignerNode node)
    {
        var chrome = new Grid
        {
            MinimumWidthRequest = 24,
            MinimumHeightRequest = 24,
            AutomationId = $"chrome-{node.Id.Value}"
        };
        _chromes[node.Id] = chrome;
        _contents[node.Id] = content;
        chrome.Add(content);
        chrome.SizeChanged += OnElementLayoutChanged;
        chrome.PropertyChanged += OnChromePropertyChanged;

        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
#if WINDOWS
            if (IsControlPressed())
            {
                _workspace.ToggleSelection(node.Id);
                return;
            }
#elif MACCATALYST
            if (MacDesignerInput.IsSelectionModifierPressed)
            {
                _workspace.ToggleSelection(node.Id);
                return;
            }
#endif
            _workspace.Select(node.Id);
        };
        chrome.GestureRecognizers.Add(tap);
        _contextMenu.Attach(chrome, node.Id);

        var reparent = new PanGestureRecognizer();
        reparent.PanUpdated += (_, args) =>
        {
            switch (args.StatusType)
            {
                case GestureStatus.Started:
                    BeginManualDrag(chrome, node.Id);
                    break;
                case GestureStatus.Running:
                    _ = UpdateManualDrag(args.TotalX, args.TotalY);
                    break;
                case GestureStatus.Completed:
                    CompleteManualMove(node.Id);
                    break;
                case GestureStatus.Canceled:
                    CancelManualDrag();
                    break;
            }
        };
        chrome.GestureRecognizers.Add(reparent);
        return chrome;
    }

#if WINDOWS
    private static bool IsControlPressed() =>
        Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
#endif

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
            _ = TryApplyPropertyValue(view, descriptor, name, designerValue);
        }

        GetWritableProperties(descriptor).TryGetValue("Text", out PropertyInfo? textProperty);
        if (!node.Properties.ContainsKey("Text") && textProperty?.CanWrite == true && textProperty.PropertyType == typeof(string))
        {
            textProperty.SetValue(view, descriptor.DisplayName);
        }

        ApplyPreviewTextContrast(view, descriptor, node);
    }

    private bool TryApplyPropertyValue(
        View view,
        ControlDescriptor descriptor,
        string propertyName,
        DesignerValue designerValue)
    {
        if (!GetWritableProperties(descriptor).TryGetValue(propertyName, out PropertyInfo? property))
        {
            return false;
        }

        if (designerValue.Kind == DesignerValueKind.MarkupExtension &&
            _resources.TryResolveResource(designerValue.Text, property.PropertyType, _scope, out object? resource))
        {
            property.SetValue(view, resource);
            return true;
        }

        string text;
        if (designerValue.Kind == DesignerValueKind.Literal)
        {
            text = designerValue.Text;
        }
        else if (designerValue.Kind == DesignerValueKind.MarkupExtension &&
                 DesignerMarkupPreview.TryGetLiteral(designerValue.Text, out string preview))
        {
            text = preview;
        }
        else
        {
            return false;
        }

        object? value;
        if (typeof(ImageSource).IsAssignableFrom(property.PropertyType) && _resources.ResolveImage(text) is { } image)
        {
            value = image;
        }
        else if (!DesignerValueConverter.TryConvert(text, property.PropertyType, out value))
        {
            return false;
        }

        property.SetValue(view, value);
        return true;
    }

    private static bool TryApplyGridPlacement(
        View view,
        string propertyName,
        DesignerValue designerValue)
    {
        if (designerValue.Kind != DesignerValueKind.Literal ||
            !int.TryParse(
                designerValue.Text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out int value))
        {
            return false;
        }

        switch (propertyName)
        {
            case "Grid.Row" when value >= 0:
                Grid.SetRow(view, value);
                return true;
            case "Grid.Column" when value >= 0:
                Grid.SetColumn(view, value);
                return true;
            case "Grid.RowSpan" when value >= 1:
                Grid.SetRowSpan(view, value);
                return true;
            case "Grid.ColumnSpan" when value >= 1:
                Grid.SetColumnSpan(view, value);
                return true;
            default:
                return false;
        }
    }

    private static IReadOnlyDictionary<string, PropertyInfo> GetWritableProperties(
        ControlDescriptor descriptor) =>
        RuntimePropertyCache.GetWritableProperties(descriptor.RuntimeType);

    private void ApplyPreviewTextContrast(
        View view,
        ControlDescriptor descriptor,
        DesignerNode node)
    {
        if (node.Properties.ContainsKey("TextColor") ||
            view.BackgroundColor is Color background && background.Alpha > 0.05f ||
            ProjectResources.StyleSets(view, "TextColor", _scope))
        {
            return;
        }

        PropertyDescriptor? textColorDescriptor = descriptor.Properties
            .FirstOrDefault(property =>
                property.Name == "TextColor" &&
                !property.IsReadOnly &&
                property.ValueType == typeof(Color));
        PropertyInfo? textColorProperty = null;
        if (textColorDescriptor is not null)
        {
            GetWritableProperties(descriptor).TryGetValue(
                textColorDescriptor.Name,
                out textColorProperty);
        }
        textColorProperty?.SetValue(
            view,
            Colors.Black);
    }

    private static void EnsureDesignSize(View view, ControlDescriptor descriptor)
    {
        if (!descriptor.AcceptsChildren)
        {
            return;
        }

        view.MinimumWidthRequest = Math.Max(120, view.MinimumWidthRequest);
        view.MinimumHeightRequest = Math.Max(80, view.MinimumHeightRequest);
    }

    // A placeholder stands in for a control the canvas cannot render. Why goes to the status
    // bar (ReportPlaceholders), never onto the canvas.
    private View CreatePlaceholder(DesignerNode node, PlaceholderKind kind, string reason, bool isContainer)
    {
        _placeholderReasons[node.Id] = reason;
        if (!_placeholderTypes.Contains(node.ControlType.XamlName))
        {
            _placeholderTypes.Add(node.ControlType.XamlName);
        }

        return ControlPlaceholder.Create(node, kind, isContainer);
    }

    /// <summary>Why the element is shown as a placeholder, or null when it is rendered live.</summary>
    public string? PlaceholderReason(ElementId elementId) => _placeholderReasons.GetValueOrDefault(elementId);

    // One warning per render. MainPage reports the render time once Render returns, so the
    // warning is shown after that, not overwritten by it.
    private void ReportPlaceholders()
    {
        int count = _placeholderReasons.Count;
        if (count == 0)
        {
            return;
        }

        string types = string.Join(", ", _placeholderTypes);
        string message = count == 1
            ? $"1 control is shown as a placeholder: {types} (select it for details)"
            : $"{count} controls are shown as placeholders: {types} (select one for details)";
        if (_overlayView is null)
        {
            _status.Warning(message);
            return;
        }

        _overlayView.Dispatcher.Dispatch(() => _status.Warning(message));
    }

    private static bool IsRecoverableMaterializationFailure(Exception exception) =>
        exception is not OutOfMemoryException and
        not StackOverflowException and
        not AccessViolationException and
        not AppDomainUnloadedException and
        not BadImageFormatException;

    /// <summary>
    /// Shows the item template of an items view (docs/mvvm.md, M4) as one sample item, whose
    /// elements are selected and edited like others. The canvas does not evaluate bindings, so the
    /// items view gets a placeholder item when it has none.
    /// </summary>
    private void ShowItemTemplateSample(View view, DesignerNode node)
    {
        if (view is not ItemsView itemsView ||
            node.Children.FirstOrDefault(child => child.IsTemplate && child.ParentPropertyName == nameof(ItemsView.ItemTemplate))
                is not { Children: [DesignerNode content] })
        {
            return;
        }

        View sample = Build(content, isRoot: false);
        itemsView.ItemTemplate = new DataTemplate(() =>
        {
            // A cell the items view creates again takes the one sample over.
            if (sample.Parent is ContentView previous)
            {
                previous.Content = null;
            }

            return new ContentView { Content = sample };
        });
        itemsView.ItemsSource ??= new object[] { new() };
        itemsView.InputTransparent = false;
        if (itemsView is SelectableItemsView selectable)
        {
            selectable.SelectionMode = SelectionMode.None;
        }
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

    /// <summary>A layout container on the canvas: a drop target, outlined by the layout guides.</summary>
    // A control that fills itself, such as AvatarView (a Border showing its own Label), is not
    // an empty container although the document gives it no children.
    private static bool ShowsNoContent(View view) => view switch
    {
        Layout layout => layout.Count == 0,
        Border border => border.Content is null,
        ContentView contentView => contentView.Content is null,
        ScrollView scrollView => scrollView.Content is null,
        _ => true
    };

    private sealed record LayoutTarget(View View, ILayoutAdapter Adapter, string DisplayName, bool IsEmpty);
}
