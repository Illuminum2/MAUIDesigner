using MauiDesigner.App.Catalog;
using MauiDesigner.App.Mvvm;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.App.Xaml;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Panes;

/// <summary>
/// Edits the selected control. Its sections are an accordion: Properties and Bindings (the
/// ViewModel it is connected to). Properties come in collapsible groups, most useful first
/// (<see cref="InspectorProperties.Groups"/>), one compact row each: name, editor, reset. A
/// filter narrows them by name.
/// </summary>
public partial class InspectorPane : ContentView
{
    private const double NameColumnWidth = 104;
    private const double ResetColumnWidth = 18;
    private const double RowHeight = 26;

    // Keeps the app's implicit Button style (large, accent-coloured hover) off the row buttons.
    private static readonly Style PlainButtonStyle = new(typeof(Button));

    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly PropertyEditorRegistry _editors;
    private readonly PropertyCommitter _committer;
    private readonly PropertyDefaultValues _defaults;
    private readonly DesignerStatus _status;
    private readonly DesignerBindings _bindings;
    private readonly XamlWorkspace _xamlWorkspace;

    // Groups the user opened or closed; the others use DefaultExpanded.
    private readonly Dictionary<string, bool> _groupExpanded = new(StringComparer.Ordinal);

    public InspectorPane(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        PropertyEditorRegistry editors,
        PropertyCommitter committer,
        PropertyDefaultValues defaults,
        DesignerStatus status,
        DesignerBindings bindings,
        XamlWorkspace xamlWorkspace)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _editors = editors;
        _committer = committer;
        _defaults = defaults;
        _status = status;
        _bindings = bindings;
        _xamlWorkspace = xamlWorkspace;
    }

    public void Refresh()
    {
        PropertiesHost.Clear();
        RenderBindings(_workspace.SelectionCount == 1 ? _workspace.Session.Current.Find(_workspace.SelectedId) : null);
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
        if (selected is { IsTemplate: true })
        {
            SelectionTitle.Text = HierarchyProjection.TemplateDisplayName(selected);
            SelectionDetail.Text = selected.Properties.TryGetValue("x:DataType", out DesignerValue? dataType)
                ? $"x:DataType {dataType.Text}"
                : selected.Id.Value;
            PropertiesHost.Add(Note(
                "An item template. Select the elements inside it to edit them; the type its bindings use is in Bindings.",
                "TextMuted"));
            return;
        }

        if (selected is null ||
            !_catalog.TryGet(selected.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            SelectionTitle.Text = "No selection";
            SelectionDetail.Text = string.Empty;
            return;
        }

        SelectionTitle.Text = selected.Properties.TryGetValue(PropertyInspectorDescriptorSource.NameProperty, out DesignerValue? name)
            ? $"{descriptor.DisplayName}  ·  {name.Text}"
            : descriptor.DisplayName;
        SelectionDetail.Text = descriptor.Id.FullName;
        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            PropertiesHost.Add(Note(placeholderReason!, "AccentBlue"));
        }

        string filter = Search.Text?.Trim() ?? string.Empty;
        DesignerNode? parent = _workspace.Session.Current.FindParent(selected.Id);
        // A property the XAML sets is shown even without an editor for its type, e.g. a Style resource.
        IEnumerable<PropertyDescriptor> properties = InspectorProperties
            .Ordered(
                PropertyInspectorDescriptorSource.Compose(descriptor, selected, parent),
                property => InspectorProperties.IsEditable(property) || selected.Properties.ContainsKey(property.Name))
            .Where(property => filter.Length == 0 || property.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
        bool any = false;
        foreach (IGrouping<string, PropertyDescriptor> group in properties.GroupBy(InspectorProperties.Group))
        {
            AddGroup(group.Key, group.ToList(), selected, descriptor, forceOpen: filter.Length > 0);
            any = true;
        }

        if (filter.Length > 0)
        {
            PropertiesSection.IsExpanded = true;
            if (!any)
            {
                PropertiesHost.Add(Note($"No property matches \"{filter}\".", "TextMuted"));
            }
        }
    }

    private static bool DefaultExpanded(string group) => group != InspectorProperties.OtherGroup;

    // A group header that collapses its rows; a closed group's rows are created when it opens.
    private void AddGroup(
        string group,
        IReadOnlyList<PropertyDescriptor> properties,
        DesignerNode selected,
        ControlDescriptor descriptor,
        bool forceOpen)
    {
        var body = new VerticalStackLayout { Spacing = 1, Padding = new Thickness(0, 0, 0, 4) };
        var chevron = new Label { FontSize = 10, WidthRequest = 12, VerticalTextAlignment = TextAlignment.Center };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var title = new Label
        {
            Text = group.ToUpperInvariant(),
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            CharacterSpacing = 0.6,
            VerticalTextAlignment = TextAlignment.Center
        };
        title.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
        var count = new Label
        {
            Text = properties.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FontSize = 10,
            VerticalTextAlignment = TextAlignment.Center
        };
        count.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var header = new Grid
        {
            AutomationId = $"inspector-group-{group}",
            HeightRequest = 24,
            ColumnSpacing = 2,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(chevron, 0);
        header.Add(title, 1);
        header.Add(count, 2);
        SemanticProperties.SetHeadingLevel(header, SemanticHeadingLevel.Level3);

        void Show(bool open)
        {
            chevron.Text = open ? "▾" : "▸";
            body.IsVisible = open;
            SemanticProperties.SetDescription(header, $"{group}, {properties.Count} properties, {(open ? "expanded" : "collapsed")}");
            if (open && body.Count == 0)
            {
                foreach (PropertyDescriptor property in properties)
                {
                    if (CreateRow(selected, descriptor, property) is View row)
                    {
                        body.Add(row);
                    }
                }
            }
        }

        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) =>
        {
            bool open = !body.IsVisible;
            _groupExpanded[group] = open;
            Show(open);
        };
        header.GestureRecognizers.Add(toggle);
        Show(forceOpen || _groupExpanded.GetValueOrDefault(group, DefaultExpanded(group)));
        if (PropertiesHost.Count > 0)
        {
            PropertiesHost.Add(Divider());
        }

        PropertiesHost.Add(header);
        PropertiesHost.Add(body);
    }

    // A property the XAML sets has a bold name and a reset button that removes the attribute;
    // an unset one shows its default, dimmed (see PropertyEditorContext). A bound one is
    // read-only here and edited in the Bindings section; another markup value, such as a
    // resource, is shown as written until the user overrides it.
    private View? CreateRow(DesignerNode selected, ControlDescriptor descriptor, PropertyDescriptor property)
    {
        DesignerValue? written = selected.Properties.GetValueOrDefault(property.Name);
        if (written is { Kind: DesignerValueKind.MarkupExtension } &&
            BindingMarkup.TryParse(written.Text, out BindingMarkup? binding))
        {
            return BoundPropertyRow(property.Name, binding!);
        }

        Label name = NameLabel(property.Name);
        ToolTipProperties.SetText(name, $"{property.Name} ({property.ValueType.Name})");
        Button reset = EditorButton("↺", $"property-reset-{property.Name}", $"Reset {property.Name} to its default");
        reset.FontSize = 12;
        ToolTipProperties.SetText(reset, "Reset to default");
        reset.Clicked += (_, _) => _committer.Commit(selected.Id, property, null);
        Grid row = PropertyRow(name, reset);
        View? editor = null;
        View? panel = null;

        void ShowSetState(bool isSet)
        {
            name.FontAttributes = isSet ? FontAttributes.Bold : FontAttributes.None;
            name.SetDynamicResource(Label.TextColorProperty, isSet ? "TextPrimary" : "TextSecondary");
            reset.IsVisible = isSet;
            if (isSet)
            {
                editor?.Opacity = 1;
                panel?.Opacity = 1;
            }
        }

        // Puts the literal editor in the row: at once, or for a markup value when the user overrides it.
        bool PlaceEditor(string? value)
        {
            var context = new PropertyEditorContext(
                property,
                value,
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
                return false;
            }

            if (editor is IWidePropertyEditor)
            {
                row.Add(editor, 0, 1);
                Grid.SetColumnSpan(editor, 3);
            }
            else
            {
                editor.VerticalOptions = LayoutOptions.Center;
                row.Add(editor, 1, 0);
            }

            if (editor is IPropertyEditorPanel { Panel: { } editorPanel })
            {
                panel = editorPanel;
                editorPanel.Margin = new Thickness(0, 2, 0, 4);
                row.Add(editorPanel, 0, 1);
                Grid.SetColumnSpan(editorPanel, 3);
            }

            return true;
        }

        bool editable = InspectorProperties.IsEditable(property);
        if (written is not null && (written.Kind != DesignerValueKind.Literal || !editable))
        {
            View markup = null!;
            markup = MarkupValue(property.Name, written.Text, !editable ? null : () =>
            {
                row.Remove(markup);
                PlaceEditor(null);
            });
            row.Add(markup, 1, 0);
            ShowSetState(true);
            return row;
        }

        if (!PlaceEditor(written?.Text))
        {
            return null;
        }

        ShowSetState(written is not null);
        return row;
    }

    // Name, editor and reset columns; a second row holds a wide editor or an editor's panel.
    private static Grid PropertyRow(Label name, Button reset)
    {
        var row = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(NameColumnWidth)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(ResetColumnWidth))
            },
            RowDefinitions = { new RowDefinition(new GridLength(RowHeight)), new RowDefinition(GridLength.Auto) }
        };
        row.Add(name, 0, 0);
        row.Add(reset, 2, 0);
        return row;
    }

    private static Label NameLabel(string propertyName) =>
        new()
        {
            Text = propertyName,
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalTextAlignment = TextAlignment.Center
        };

    /// <summary>
    /// A value written as markup, such as <c>{StaticResource Accent}</c>, or one the inspector has
    /// no editor for, shown as written so no visual editor replaces it by accident. For a type it
    /// can edit, Override offers the literal editor instead.
    /// </summary>
    private static View MarkupValue(string propertyName, string text, Action? overrideValue)
    {
        string shown = text.ReplaceLineEndings(" ");
        var line = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        var value = new Label
        {
            AutomationId = $"property-{propertyName}-markup",
            Text = shown,
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalTextAlignment = TextAlignment.Center
        };
        value.SetDynamicResource(Label.TextColorProperty, "Primary");
        ToolTipProperties.SetText(value, text);
        SemanticProperties.SetDescription(value, $"{propertyName} is set to {shown}");
        line.Add(value, 0);
        if (overrideValue is not null)
        {
            Button edit = EditorButton("Override", $"property-override-{propertyName}", $"Replace the markup of {propertyName} with a value");
            edit.Padding = new Thickness(6, 0);
            edit.Clicked += (_, _) => overrideValue();
            line.Add(edit, 1);
        }

        return line;
    }

    /// <summary>
    /// A bound property, read-only so a literal editor never overwrites the binding by
    /// accident; Edit opens it in the Bindings section.
    /// </summary>
    private View BoundPropertyRow(string propertyName, BindingMarkup binding)
    {
        Label name = NameLabel(propertyName);
        name.FontAttributes = FontAttributes.Bold;
        name.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        var line = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        var text = new Label
        {
            Text = $"⇄ {binding}",
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalTextAlignment = TextAlignment.Center
        };
        text.SetDynamicResource(Label.TextColorProperty, "Primary");
        ToolTipProperties.SetText(text, binding.ToString());
        SemanticProperties.SetDescription(text, $"{propertyName} is bound: {binding}");
        Button edit = EditorButton("Edit", $"property-edit-binding-{propertyName}", $"Edit the binding of {propertyName}");
        edit.Padding = new Thickness(6, 0);
        edit.Clicked += (_, _) => EditBinding(propertyName);
        line.Add(text, 0);
        line.Add(edit, 1);
        var row = new Grid
        {
            ColumnSpacing = 6,
            HeightRequest = RowHeight,
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(NameColumnWidth)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(new GridLength(ResetColumnWidth))
            }
        };
        row.Add(name, 0);
        row.Add(line, 1);
        return row;
    }

    // A small flat button in the theme's colours.
    private static Button EditorButton(string text, string automationId, string description)
    {
        var button = new Button
        {
            Style = PlainButtonStyle,
            AutomationId = automationId,
            Text = text,
            FontSize = 10,
            HeightRequest = 20,
            MinimumHeightRequest = 20,
            MinimumWidthRequest = 0,
            Padding = 0,
            CornerRadius = 4,
            BorderWidth = 0,
            VerticalOptions = LayoutOptions.Center
        };
        button.SetDynamicResource(Button.BackgroundColorProperty, "SurfaceMuted");
        button.SetDynamicResource(Button.TextColorProperty, "TextSecondary");
        SemanticProperties.SetDescription(button, description);
        return button;
    }

    private static BoxView Divider()
    {
        var line = new BoxView { HeightRequest = 1, Margin = new Thickness(0, 2, 0, 0) };
        line.SetDynamicResource(BoxView.ColorProperty, "Border");
        return line;
    }

    private static Label Note(string text, string colorKey) =>
        new()
        {
            Text = text,
            FontSize = 11,
            Margin = new Thickness(0, 4),
            LineBreakMode = LineBreakMode.WordWrap,
            TextColor = (Color)Application.Current!.Resources[colorKey]
        };

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => Refresh();
}
