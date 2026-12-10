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
    private readonly PropertyDefaultValues _defaults;
    private readonly DesignerStatus _status;

    public InspectorPane(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        PropertyEditorRegistry editors,
        PropertyCommitter committer,
        PropertyDefaultValues defaults,
        DesignerStatus status)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _editors = editors;
        _committer = committer;
        _defaults = defaults;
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
                if (CreateRow(selected, descriptor, property) is View row)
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

    // A property the XAML sets has a bold name and a Reset button that removes the attribute;
    // an unset one shows its default, dimmed (see PropertyEditorContext).
    private View? CreateRow(DesignerNode selected, ControlDescriptor descriptor, PropertyDescriptor property)
    {
        var name = new Label { Text = property.Name, FontSize = 10, VerticalTextAlignment = TextAlignment.Center };
        var reset = new Button
        {
            AutomationId = $"property-reset-{property.Name}",
            Style = (Style)Application.Current!.Resources["ToolbarButton"],
            FontSize = 10,
            HeightRequest = 22,
            MinimumHeightRequest = 22,
            Padding = new Thickness(8, 0),
            Text = "Reset",
            HorizontalOptions = LayoutOptions.End
        };
        SemanticProperties.SetDescription(reset, $"Reset {property.Name} to its default");
        reset.Clicked += (_, _) => _committer.Commit(selected.Id, property, null);
        View? editor = null;

        void ShowSetState(bool isSet)
        {
            name.FontAttributes = isSet ? FontAttributes.Bold : FontAttributes.None;
            name.TextColor = (Color)Application.Current!.Resources[isSet ? "TextPrimary" : "TextSecondary"];
            reset.IsVisible = isSet;
            if (isSet && editor is not null)
            {
                editor.Opacity = 1;
            }
        }

        var context = new PropertyEditorContext(
            property,
            selected.Properties.GetValueOrDefault(property.Name)?.Text,
            newValue =>
            {
                _committer.Commit(selected.Id, property, newValue);
                // A commit applied to the live control does not rebuild the inspector.
                ShowSetState(_workspace.Session.Current.Find(selected.Id)?.Properties.ContainsKey(property.Name) == true);
            },
            _status.Error,
            _defaults.Get(descriptor, property.Name));
        if (!_editors.TryCreate(context, out editor) || editor is null)
        {
            return null;
        }

        ShowSetState(context.IsSet);
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(name);
        header.Add(reset, 1);
        return new VerticalStackLayout
        {
            Spacing = 3,
            Children = { header, editor }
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
