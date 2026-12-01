using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The document's element tree. Click to select (Ctrl/⌘-click to add to the selection),
/// drag a row onto another to move it there, right-click for edit commands.
/// </summary>
public partial class HierarchyPane : ContentView
{
    private const string DraggedElementKey = "DesignerElementId";
    private const double RowHeight = 26;
    private const double IndentWidth = 14;

    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly DesignerStatus _status;
    private readonly HashSet<ElementId> _collapsed = [];

    public HierarchyPane(IControlCatalog catalog, DesignerWorkspace workspace, DesignerStatus status)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _status = status;
        Tree.ItemTemplate = new DataTemplate(() =>
        {
            var host = new ContentView();
            host.BindingContextChanged += (_, _) =>
                host.Content = host.BindingContext is HierarchyItem item ? CreateRow(item) : null;
            return host;
        });
    }

    /// <summary>Raised when the user picks an element here, so the canvas can bring it into view.</summary>
    public event EventHandler<ElementId>? ElementActivated;

    public void Refresh() =>
        Tree.ItemsSource = HierarchyProjection.Build(_workspace.Session.Current.Root, _collapsed);

    private View CreateRow(HierarchyItem item)
    {
        DesignerNode node = item.Node;
        bool selected = _workspace.SelectedIds.Contains(node.Id);
        Color restingColor = selected ? (Color)Application.Current!.Resources["AccentSoft"] : Colors.Transparent;
        var content = new Grid
        {
            AutomationId = $"hierarchy-{node.Id.Value}",
            HeightRequest = RowHeight,
            Padding = new Thickness(6 + item.Depth * IndentWidth, 0, 8, 0),
            BackgroundColor = restingColor,
            ColumnSpacing = 4,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(16)),
                new ColumnDefinition(new GridLength(20)),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            }
        };

        if (node.Children.Length > 0)
        {
            var expander = new Label
            {
                Text = item.IsExpanded ? "▾" : "▸",
                FontSize = 11,
                VerticalTextAlignment = TextAlignment.Center,
                HorizontalTextAlignment = TextAlignment.Center,
                TextColor = (Color)Application.Current!.Resources["TextSecondary"]
            };
            SemanticProperties.SetDescription(expander, item.IsExpanded ? "Collapse branch" : "Expand branch");
            var toggle = new TapGestureRecognizer();
            toggle.Tapped += (_, _) =>
            {
                if (!_collapsed.Add(node.Id))
                {
                    _collapsed.Remove(node.Id);
                }

                Refresh();
            };
            expander.GestureRecognizers.Add(toggle);
            content.Add(expander, 0);
        }

        string displayName = DisplayName(node);
        content.Add(new ControlIconView(displayName) { WidthRequest = 16, HeightRequest = 16, VerticalOptions = LayoutOptions.Center }, 1);
        content.Add(new Label
        {
            Text = displayName,
            FontSize = 12,
            FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources["TextPrimary"]
        }, 2);
        if (node.Properties.TryGetValue("x:Name", out DesignerValue? name))
        {
            content.Add(new Label
            {
                Text = name.Text,
                FontSize = 11,
                LineBreakMode = LineBreakMode.TailTruncation,
                VerticalTextAlignment = TextAlignment.Center,
                TextColor = (Color)Application.Current!.Resources["Primary"]
            }, 3);
        }

        var select = new TapGestureRecognizer();
        select.Tapped += (_, _) =>
        {
            if (DesignerModifierKeys.IsSelectionModifierPressed())
            {
                _workspace.ToggleSelection(node.Id);
            }
            else
            {
                _workspace.Select(node.Id);
            }

            ElementActivated?.Invoke(this, node.Id);
        };
        content.GestureRecognizers.Add(select);
        AttachDragDrop(content, node, restingColor);
        AttachContextMenu(content, node.Id);
        return content;
    }

    private string DisplayName(DesignerNode node) =>
        _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) && descriptor is not null
            ? descriptor.DisplayName
            : node.ControlType.XamlName;

    private void AttachDragDrop(View row, DesignerNode node, Color restingColor)
    {
        if (node.Id != _workspace.Session.Current.Root.Id)
        {
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, args) =>
            {
                _workspace.Select(node.Id);
                args.Data.Properties[DraggedElementKey] = node.Id.Value;
            };
            row.GestureRecognizers.Add(drag);
        }

        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, args) =>
        {
            if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != node.Id)
            {
                args.AcceptedOperation = DataPackageOperation.Copy;
                row.BackgroundColor = (Color)Application.Current!.Resources["AccentBorder"];
                _workspace.SetDropTarget(node.Id);
            }
        };
        drop.DragLeave += (_, _) =>
        {
            row.BackgroundColor = restingColor;
            _workspace.ClearDropTarget();
        };
        drop.Drop += (_, args) =>
        {
            try
            {
                if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != node.Id)
                {
                    MoveOnto(sourceId, node);
                }
            }
            catch (InvalidOperationException exception)
            {
                _status.Error(exception.Message);
            }
            finally
            {
                row.BackgroundColor = restingColor;
                _workspace.ClearDropTarget();
            }
        };
        row.GestureRecognizers.Add(drop);
    }

    /// <summary>Moves an element into a container target, or before a non-container target.</summary>
    private void MoveOnto(ElementId sourceId, DesignerNode target)
    {
        if (_catalog.TryGet(target.ControlType, out ControlDescriptor? descriptor) &&
            descriptor?.AcceptsChildren == true)
        {
            _workspace.Reparent(sourceId, target.Id, new LayoutPlacement(target.Children.Length));
            return;
        }

        DesignerDocument document = _workspace.Session.Current;
        if (document.FindParent(target.Id) is not DesignerNode parent)
        {
            return;
        }

        int destinationIndex = parent.Children.IndexOf(target);
        DesignerNode? sourceParent = document.FindParent(sourceId);
        if (sourceParent?.Id == parent.Id &&
            IndexOfChild(sourceParent, sourceId) < destinationIndex)
        {
            destinationIndex--;
        }

        _workspace.Reparent(sourceId, parent.Id, new LayoutPlacement(destinationIndex));
    }

    private static int IndexOfChild(DesignerNode parent, ElementId childId)
    {
        for (int index = 0; index < parent.Children.Length; index++)
        {
            if (parent.Children[index].Id == childId)
            {
                return index;
            }
        }

        return -1;
    }

    private static bool TryGetDraggedElement(DataPackage data, out ElementId elementId)
    {
        data.Properties.TryGetValue(DraggedElementKey, out object? raw);
        return TryCreateElementId(raw, out elementId);
    }

    private static bool TryGetDraggedElement(DataPackageView data, out ElementId elementId)
    {
        data.Properties.TryGetValue(DraggedElementKey, out object? raw);
        return TryCreateElementId(raw, out elementId);
    }

    private static bool TryCreateElementId(object? raw, out ElementId elementId)
    {
        bool valid = raw is string value && !string.IsNullOrWhiteSpace(value);
        elementId = valid ? new ElementId((string)raw!) : default;
        return valid;
    }

    private void AttachContextMenu(View target, ElementId elementId)
    {
        (string Text, Action Action)[] items =
        [
            ("Cut", () => _workspace.CutSelection()),
            ("Copy", () => _workspace.CopySelection()),
            ("Paste", () => _ = _workspace.Paste()),
            ("Duplicate", () => _ = _workspace.DuplicateSelection()),
            ("Move up", () => _ = _workspace.MoveSelection(-1)),
            ("Move down", () => _ = _workspace.MoveSelection(1)),
            ("Delete", () => _workspace.DeleteSelection())
        ];

        // A command applies to the selection, which the right-clicked element joins first.
        Action Command(Action action) => () =>
        {
            if (!_workspace.SelectedIds.Contains(elementId))
            {
                _workspace.Select(elementId);
            }

            action();
        };

#if WINDOWS
        target.HandlerChanged += (_, _) =>
        {
            if (target.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native ||
                native.ContextFlyout is not null)
            {
                return;
            }

            var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
            foreach ((string text, Action action) in items)
            {
                var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = text };
                Action command = Command(action);
                item.Click += (_, _) => command();
                menu.Items.Add(item);
            }

            native.ContextFlyout = menu;
        };
#elif MACCATALYST
        var menu = new MenuFlyout();
        foreach ((string text, Action action) in items)
        {
            var item = new MenuFlyoutItem { Text = text };
            Action command = Command(action);
            item.Clicked += (_, _) => command();
            menu.Add(item);
        }

        FlyoutBase.SetContextFlyout(target, menu);
#endif
    }
}
