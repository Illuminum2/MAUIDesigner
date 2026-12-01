using MauiDesigner.App.Catalog;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Panes;

/// <summary>
/// Edits the selected control. Like Scene Builder's inspector, its sections are an
/// accordion: Properties (content, appearance, behavior) and Layout (size, spacing,
/// alignment, grid placement). A search filters both.
/// </summary>
public partial class InspectorPane : ContentView
{
    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly PropertyEditorRegistry _editors;
    private readonly PropertyCommitter _committer;
    private readonly DesignerStatus _status;

    public InspectorPane(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        PropertyEditorRegistry editors,
        PropertyCommitter committer,
        DesignerStatus status)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _editors = editors;
        _committer = committer;
        _status = status;
    }

    public void Refresh()
    {
        PropertiesHost.Clear();
        LayoutHost.Clear();
        if (_workspace.SelectionCount > 1)
        {
            SelectionTitle.Text = $"{_workspace.SelectionCount} controls selected";
            SelectionDetail.Text = string.Empty;
            PropertiesHost.Add(Note(
                "Use the toolbar, keyboard shortcuts, or context menu to copy, duplicate, move, or delete the selection.",
                "TextMuted"));
            return;
        }

        DesignerNode? selected = _workspace.Session.Current.Find(_workspace.SelectedId);
        if (selected is null ||
            !_catalog.TryGet(selected.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            SelectionTitle.Text = "No selection";
            SelectionDetail.Text = string.Empty;
            return;
        }

        SelectionTitle.Text = descriptor.DisplayName;
        SelectionDetail.Text = selected.Properties.TryGetValue("x:Name", out DesignerValue? name)
            ? $"x:Name {name.Text}"
            : selected.Id.Value;
        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            PropertiesHost.Add(Note(placeholderReason!, "AccentBlue"));
        }

        string filter = Search.Text?.Trim() ?? string.Empty;
        DesignerNode? parent = _workspace.Session.Current.FindParent(selected.Id);
        IEnumerable<PropertyDescriptor> properties = InspectorProperties
            .Ordered(PropertyInspectorDescriptorSource.Compose(descriptor, selected, parent))
            .Where(property => filter.Length == 0 || property.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
        foreach (IGrouping<string, PropertyDescriptor> group in properties.GroupBy(InspectorProperties.Group))
        {
            VerticalStackLayout host = InspectorProperties.Section(group.First()) == InspectorSection.Layout
                ? LayoutHost
                : PropertiesHost;
            host.Add(new Label
            {
                Text = group.Key.ToUpperInvariant(),
                FontSize = 9,
                FontAttributes = FontAttributes.Bold,
                TextColor = (Color)Application.Current!.Resources["Primary"],
                Margin = new Thickness(0, 6, 0, 0)
            });
            foreach (PropertyDescriptor property in group)
            {
                if (CreateRow(selected, property) is View row)
                {
                    host.Add(row);
                }
            }
        }

        // While searching, open a section that has matches.
        if (filter.Length > 0 && PropertiesHost.Count == 0 && LayoutHost.Count > 0)
        {
            LayoutSection.IsExpanded = true;
        }
        else if (filter.Length > 0 && PropertiesHost.Count > 0 && !LayoutSection.IsExpanded)
        {
            PropertiesSection.IsExpanded = true;
        }
    }

    private View? CreateRow(DesignerNode selected, PropertyDescriptor property)
    {
        string? value = selected.Properties.TryGetValue(property.Name, out DesignerValue? designerValue)
            ? designerValue.Text
            : PropertyInspectorDescriptorSource.DefaultValue(property.Name);
        var context = new PropertyEditorContext(
            property,
            value,
            newValue => _committer.Commit(selected.Id, property, newValue),
            _status.Error);
        if (!_editors.TryCreate(context, out View? editor) || editor is null)
        {
            return null;
        }

        return new VerticalStackLayout
        {
            Spacing = 3,
            Children =
            {
                new Label
                {
                    Text = property.Name,
                    FontSize = 10,
                    TextColor = (Color)Application.Current!.Resources["TextSecondary"]
                },
                editor
            }
        };
    }

    private static Label Note(string text, string colorKey) =>
        new()
        {
            Text = text,
            FontSize = 11,
            LineBreakMode = LineBreakMode.WordWrap,
            TextColor = (Color)Application.Current!.Resources[colorKey]
        };

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => Refresh();
}
