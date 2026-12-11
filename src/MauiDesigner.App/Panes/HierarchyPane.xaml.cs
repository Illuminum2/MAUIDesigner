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
    private List<HierarchyRow> _rows = [];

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
            HierarchyRow? shown = null;
            RowView? view = null;
            void Draw()
            {
                view = shown is null ? null : CreateRow(shown);
                host.Content = view?.Content;
            }

            void Redraw(object? sender, EventArgs e) => Draw();
            void Restyle(object? sender, EventArgs e) => ShowSelected(view!, shown!);
            host.BindingContextChanged += (_, _) =>
            {
                if (shown is not null)
                {
                    shown.Changed -= Redraw;
                    shown.SelectionChanged -= Restyle;
                }

                shown = host.BindingContext as HierarchyRow;
                if (shown is not null)
                {
                    shown.Changed += Redraw;
                    shown.SelectionChanged += Restyle;
                }

                Draw();
            };
            return host;
        });
    }

    /// <summary>Raised when the user picks an element here, so the canvas can bring it into view.</summary>
    public event EventHandler<ElementId>? ElementActivated;

    /// <summary>
    /// Shows the document and the selection. While the same elements are listed in the same order,
    /// only the rows that look different (selected, renamed, moved in depth) are drawn again.
    /// </summary>
    public void Refresh()
    {
        IReadOnlyList<HierarchyItem> items = HierarchyProjection.Build(_workspace.Session.Current.Root, _collapsed);
        if (!ListsSameElements(items))
        {
            Rebuild(items);
            return;
        }

        for (int index = 0; index < items.Count; index++)
        {
            _rows[index].Show(items[index], _workspace.SelectedIds.Contains(items[index].Node.Id));
        }
    }

    /// <summary>Draws every row again, for the binding problems, which the rows show besides the document.</summary>
    public void Rebuild() => Rebuild(HierarchyProjection.Build(_workspace.Session.Current.Root, _collapsed));

    private void Rebuild(IReadOnlyList<HierarchyItem> items)
    {
        _rows = [.. items.Select(item => new HierarchyRow(item, _workspace.SelectedIds.Contains(item.Node.Id)))];
        Tree.ItemsSource = _rows;
    }

    private bool ListsSameElements(IReadOnlyList<HierarchyItem> items)
    {
        if (items.Count != _rows.Count)
        {
            return false;
        }

        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].Node.Id != _rows[index].Item.Node.Id)
            {
                return false;
            }
        }

        return true;
    }

    private static Color RestingColor(bool selected) =>
        selected ? (Color)Application.Current!.Resources["AccentSoft"] : Colors.Transparent;

    private RowView CreateRow(HierarchyRow row)
    {
        HierarchyItem item = row.Item;
        DesignerNode node = item.Node;
        var content = new Grid
        {
            AutomationId = $"hierarchy-{node.Id.Value}",
            HeightRequest = RowHeight,
            Padding = new Thickness(6 + item.Depth * IndentWidth, 0, 8, 0),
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
        var title = new Label
        {
            Text = displayName,
            FontSize = 12,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources[node.IsTemplate ? "TextSecondary" : "TextPrimary"]
        };
        content.Add(title, 2);
        if (HierarchyProjection.Name(node) is string name)
        {
            content.Add(new Label
            {
                Text = name,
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
        AttachDragDrop(content, node);
        _contextMenu.Attach(content, node.Id);
        var view = new RowView(content, title);
        ShowSelected(view, row);
        return view;
    }

    private static void ShowSelected(RowView view, HierarchyRow row)
    {
        view.Content.BackgroundColor = RestingColor(row.IsSelected);
        // An item template's row is set apart: what is below it is template content, not page content.
        view.Title.FontAttributes = (row.IsSelected ? FontAttributes.Bold : FontAttributes.None) |
            (row.Item.Node.IsTemplate ? FontAttributes.Italic : FontAttributes.None);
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

    private void AttachDragDrop(View row, DesignerNode node)
    {
        ElementId id = node.Id;
        if (node.Id != _workspace.Session.Current.Root.Id && !node.IsTemplate)
        {
            var drag = new DragGestureRecognizer();
            drag.DragStarting += (_, args) =>
            {
                _workspace.Select(id);
                args.Data.Properties[DraggedElementKey] = id.Value;
            };
            row.GestureRecognizers.Add(drag);
        }

        // Only rows are moved here. MAUI would accept any other drag too (its default operation
        // is Copy) and, for a drop left unhandled, apply the dropped text or image itself.
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, args) =>
        {
            if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != id)
            {
                args.AcceptedOperation = DataPackageOperation.Copy;
                row.BackgroundColor = (Color)Application.Current!.Resources["AccentBorder"];
                _workspace.SetDropTarget(id);
            }
            else
            {
                args.AcceptedOperation = DataPackageOperation.None;
            }
        };
        drop.DragLeave += (_, _) =>
        {
            row.BackgroundColor = RestingColor(_workspace.SelectedIds.Contains(id));
            _workspace.ClearDropTarget();
        };
        drop.Drop += (_, args) =>
        {
            args.Handled = true;
            try
            {
                if (TryGetDraggedElement(args.Data, out ElementId sourceId) && sourceId != id)
                {
                    MoveOnto(sourceId, id);
                }
            }
            catch (InvalidOperationException exception)
            {
                _status.ReportCommandFailure("reparentElement", exception.Message);
            }
            finally
            {
                row.BackgroundColor = RestingColor(_workspace.SelectedIds.Contains(id));
                _workspace.ClearDropTarget();
            }
        };
        row.GestureRecognizers.Add(drop);
    }

    /// <summary>Moves an element into a container target, or before a non-container target.</summary>
    private void MoveOnto(ElementId sourceId, ElementId targetId)
    {
        DesignerDocument document = _workspace.Session.Current;
        if (document.Find(targetId) is not DesignerNode target)
        {
            return;
        }

        if (_catalog.TryGet(target.ControlType, out ControlDescriptor? descriptor) &&
            descriptor?.AcceptsChildren == true)
        {
            _workspace.Reparent(sourceId, target.Id, new LayoutPlacement(target.Children.Length));
            return;
        }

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

    /// <summary>
    /// A row of the list: the element it shows and whether it is selected. Its view is drawn again
    /// (<see cref="Changed"/>) only when the element looks different, and restyled
    /// (<see cref="SelectionChanged"/>) when only the selection changed.
    /// </summary>
    private sealed class HierarchyRow(HierarchyItem item, bool isSelected)
    {
        public event EventHandler? Changed;

        public event EventHandler? SelectionChanged;

        public HierarchyItem Item { get; private set; } = item;

        public bool IsSelected { get; private set; } = isSelected;

        public void Show(HierarchyItem item, bool isSelected)
        {
            bool looksSame = HierarchyProjection.ShowsSame(Item, item);
            bool selectionChanged = isSelected != IsSelected;
            Item = item;
            IsSelected = isSelected;
            if (!looksSame)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
            else if (selectionChanged)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    // The parts of a drawn row that show the selection.
    private sealed record RowView(Grid Content, Label Title);
}
