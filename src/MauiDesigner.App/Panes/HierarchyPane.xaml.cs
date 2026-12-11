using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using System.Collections.Immutable;
using MauiDesigner.App.Common;
using MauiDesigner.App.Mvvm;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The document's element tree. Click to select (Ctrl/⌘-click to add to the selection),
/// drag a row onto another to move it there, right-click for edit commands. A row whose
/// bindings have problems shows a warning glyph; a collapsed row shows those inside it too.
/// </summary>
public partial class HierarchyPane : ContentView
{
    private const string DraggedElementKey = "DesignerElementId";
    private const double RowHeight = 26;
    private const double IndentWidth = 14;

    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly DesignerStatus _status;
    private readonly ElementContextMenu _contextMenu;
    private readonly DesignerBindings _bindings;
    private readonly HashSet<ElementId> _collapsed = [];

    public HierarchyPane(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        DesignerStatus status,
        ElementContextMenu contextMenu,
        DesignerBindings bindings)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _status = status;
        _contextMenu = contextMenu;
        _bindings = bindings;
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
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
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
        // An item template's row is set apart: what is below it is template content, not page content.
        content.Add(new Label
        {
            Text = displayName,
            FontSize = 12,
            FontAttributes = (selected ? FontAttributes.Bold : FontAttributes.None) | (node.IsTemplate ? FontAttributes.Italic : FontAttributes.None),
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources[node.IsTemplate ? "TextSecondary" : "TextPrimary"]
        }, 2);
        if (node.Properties.TryGetValue(node.IsTemplate ? "x:DataType" : "x:Name", out DesignerValue? name))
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

        if (ProblemGlyph(node, item.IsExpanded) is { } glyph)
        {
            content.Add(glyph, 4);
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
        _contextMenu.Attach(content, node.Id);
        return content;
    }

    /// <summary>The worst binding problem of the element, and inside it while it is collapsed.</summary>
    private Label? ProblemGlyph(DesignerNode node, bool expanded)
    {
        IReadOnlyDictionary<ElementId, ImmutableArray<BindingDiagnostic>> problems = _bindings.Problems(_workspace.Session.Current);
        if (problems.Count == 0)
        {
            return null;
        }

        IEnumerable<DesignerNode> nodes = expanded || node.Children.Length == 0 ? [node] : Descendants(node).Prepend(node);
        BindingDiagnostic[] found = nodes
            .SelectMany(candidate => problems.GetValueOrDefault(candidate.Id, []))
            .ToArray();
        if (found.Length == 0)
        {
            return null;
        }

        BindingDiagnosticSeverity worst = found.Max(diagnostic => diagnostic.Severity);
        var glyph = new Label
        {
            Text = worst == BindingDiagnosticSeverity.Info ? "ⓘ" : "⚠",
            FontSize = 11,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = worst switch
            {
                BindingDiagnosticSeverity.Error => (Color)Application.Current!.Resources["Danger"],
                BindingDiagnosticSeverity.Warning => DesignerPalette.Get("Warning"),
                _ => (Color)Application.Current!.Resources["TextMuted"]
            },
            AutomationId = $"hierarchy-binding-problem-{node.Id.Value}"
        };
        string text = string.Join(Environment.NewLine, found.Select(diagnostic => diagnostic.Message));
        ToolTipProperties.SetText(glyph, text);
        SemanticProperties.SetDescription(glyph, text);
        return glyph;
    }

    private static IEnumerable<DesignerNode> Descendants(DesignerNode node) =>
        node.Children.SelectMany(child => Descendants(child).Prepend(child));

    private string DisplayName(DesignerNode node) =>
        node.IsTemplate ? HierarchyProjection.TemplateDisplayName(node)
        : _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) && descriptor is not null
            ? descriptor.DisplayName
            : node.ControlType.XamlName;

    private void AttachDragDrop(View row, DesignerNode node, Color restingColor)
    {
        if (node.Id != _workspace.Session.Current.Root.Id && !node.IsTemplate)
        {
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, args) =>
            {
                _workspace.Select(node.Id);
                args.Data.Properties[DraggedElementKey] = node.Id.Value;
            };
            row.GestureRecognizers.Add(drag);
        }

        // Only rows are moved here. MAUI would accept any other drag too (its default operation
        // is Copy) and, for a drop left unhandled, apply the dropped text or image itself.
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, args) =>
        {
            if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != node.Id)
            {
                args.AcceptedOperation = DataPackageOperation.Copy;
                row.BackgroundColor = (Color)Application.Current!.Resources["AccentBorder"];
                _workspace.SetDropTarget(node.Id);
            }
            else
            {
                args.AcceptedOperation = DataPackageOperation.None;
            }
        };
        drop.DragLeave += (_, _) =>
        {
            row.BackgroundColor = restingColor;
            _workspace.ClearDropTarget();
        };
        drop.Drop += (_, args) =>
        {
            args.Handled = true;
            try
            {
                if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != node.Id)
                {
                    MoveOnto(sourceId, node);
                }
            }
            catch (InvalidOperationException exception)
            {
                _status.ReportCommandFailure("reparentElement", exception.Message);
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
}
