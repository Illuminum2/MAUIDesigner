using System.Diagnostics;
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

    // How many property lists keep their rows for the next element that has one of them.
    private const int RecentLayouts = 16;

    // About the rows that fill the pane: built before the selection is drawn, the rest after.
    private const int FirstScreenRows = 24;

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

    // The rows of recently shown property lists, most recent first.
    private readonly List<PropertyLayout> _layouts = [];

    // Shown instead of properties, e.g. for a multiple selection.
    private readonly Label _note = Note(string.Empty, "TextMuted");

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
        PropertiesHost.Add(_note);
        BindingsSection.ExpandedChanged += (_, _) =>
        {
            if (BindingsSection.IsExpanded)
            {
                RefreshBindings();
            }
        };
    }

    /// <summary>
    /// Shows the selection. Rows are reused: an element with the same property list as one shown
    /// recently (<see cref="InspectorLayoutKey"/>) gets that list's rows, and only the rows whose
    /// value differs are built again.
    /// </summary>
    public void Refresh()
    {
        var stopwatch = Stopwatch.StartNew();
        DesignerNode? selected = _workspace.SelectionCount == 1 ? _workspace.Session.Current.Find(_workspace.SelectedId) : null;
        RenderBindings(selected);
        ShowProperties(selected);
        stopwatch.Stop();
        DesignerPerformance.Report("inspector-refresh", stopwatch.Elapsed, 16);
    }

    private void ShowProperties(DesignerNode? selected)
    {
        if (_workspace.SelectionCount > 1)
        {
            SelectionTitle.Text = $"{_workspace.SelectionCount} controls selected";
            SelectionDetail.Text = string.Empty;
            ShowNote("Use the toolbar, keyboard shortcuts, or context menu to copy, duplicate, move, or delete the selection.");
            return;
        }

        if (selected is { IsTemplate: true })
        {
            SelectionTitle.Text = HierarchyProjection.TemplateDisplayName(selected);
            SelectionDetail.Text = selected.Properties.TryGetValue("x:DataType", out DesignerValue? dataType)
                ? $"x:DataType {dataType.Text}"
                : selected.Id.Value;
            ShowNote("An item template. Select the elements inside it to edit them; the type its bindings use is in Bindings.");
            return;
        }

        if (selected is null ||
            !_catalog.TryGet(selected.ControlType, out ControlDescriptor? descriptor) ||
            descriptor is null)
        {
            SelectionTitle.Text = "No selection";
            SelectionDetail.Text = string.Empty;
            ShowContent(null);
            return;
        }

        SelectionTitle.Text = selected.Properties.TryGetValue(PropertyInspectorDescriptorSource.NameProperty, out DesignerValue? name)
            ? $"{descriptor.DisplayName}  ·  {name.Text}"
            : descriptor.DisplayName;
        SelectionDetail.Text = descriptor.Id.FullName;
        string filter = Search.Text?.Trim() ?? string.Empty;
        DesignerNode? parent = _workspace.Session.Current.FindParent(selected.Id);
        // A property the XAML sets is shown even without an editor for its type, e.g. a Style resource.
        PropertyDescriptor[] properties = InspectorProperties
            .Ordered(
                PropertyInspectorDescriptorSource.Compose(descriptor, selected, parent),
                property => InspectorProperties.IsEditable(property) || selected.Properties.ContainsKey(property.Name))
            .Where(property => filter.Length == 0 || property.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var key = new InspectorLayoutKey(descriptor.Id, [.. properties.Select(property => property.Name)], filter);
        PropertyLayout layout = LayoutFor(key, descriptor, properties, selected.Id);
        // Rows are built now for the groups that fill the first screen, and in the next turns for
        // the others, so that a property list shown for the first time appears at once.
        int built = 0;
        var later = new Queue<PropertyGroup>();
        foreach (PropertyGroup group in layout.Groups)
        {
            bool open = filter.Length > 0 || _groupExpanded.GetValueOrDefault(group.Name, DefaultExpanded(group.Name));
            ShowGroupOpen(group, open);
            if (open && built < FirstScreenRows)
            {
                built += UpdateRows(layout, group, selected);
            }
            else if (open)
            {
                later.Enqueue(group);
            }
        }

        ShowContent(layout.Root);
        if (later.Count > 0)
        {
            UpdateRowsLater(layout, later);
        }

        if (filter.Length > 0)
        {
            PropertiesSection.IsExpanded = true;
        }
    }

    private void ShowNote(string text)
    {
        _note.Text = text;
        ShowContent(_note);
    }

    // The properties area holds the note and the recent layouts, all attached: showing another is
    // a change of visibility, while attaching a layout again would recreate its platform views.
    private void ShowContent(View? content)
    {
        if (content is not null && content.Parent != PropertiesHost)
        {
            PropertiesHost.Add(content);
        }

        foreach (View child in PropertiesHost.Cast<View>())
        {
            child.IsVisible = child == content;
        }
    }

    // The rows for the key, recent or new, now showing the element.
    private PropertyLayout LayoutFor(InspectorLayoutKey key, ControlDescriptor descriptor, IReadOnlyList<PropertyDescriptor> properties, ElementId element)
    {
        PropertyLayout? layout = _layouts.Find(candidate => candidate.Key == key);
        if (layout is not null)
        {
            _layouts.Remove(layout);
            // A field being edited belongs to the element it shows. With new rows it loses the
            // focus as it leaves the inspector and commits to that element, not to this one.
            if (layout.Element != element && ContainsFocus(layout.Root))
            {
                PropertiesHost.Remove(layout.Root);
                layout = null;
            }
        }

        layout ??= CreateLayout(key, descriptor, properties);
        _layouts.Insert(0, layout);
        if (_layouts.Count > RecentLayouts)
        {
            PropertiesHost.Remove(_layouts[RecentLayouts].Root);
            _layouts.RemoveAt(RecentLayouts);
        }

        layout.Element = element;
        return layout;
    }

    private static bool ContainsFocus(Element element) =>
        element is VisualElement { IsFocused: true } ||
        ((IVisualTreeElement)element).GetVisualChildren().OfType<Element>().Any(ContainsFocus);

    private PropertyLayout CreateLayout(InspectorLayoutKey key, ControlDescriptor descriptor, IReadOnlyList<PropertyDescriptor> properties)
    {
        var layout = new PropertyLayout(key, descriptor);
        if (DesignerControlSafetyPolicy.TryGetPlaceholderReason(
                descriptor.Id,
                out string? placeholderReason,
                DesignerPackageRuntime.IsProjectHost()))
        {
            layout.Root.Add(Note(placeholderReason!, "AccentBlue"));
        }

        foreach (IGrouping<string, PropertyDescriptor> group in properties.GroupBy(InspectorProperties.Group))
        {
            AddGroup(layout, group.Key, group.ToList());
        }

        if (key.Filter.Length > 0 && properties.Count == 0)
        {
            layout.Root.Add(Note($"No property matches \"{key.Filter}\".", "TextMuted"));
        }

        return layout;
    }

    private static bool DefaultExpanded(string group) => group != InspectorProperties.OtherGroup;

    // A group header that collapses its rows; a closed group's rows are created when it opens.
    private void AddGroup(PropertyLayout layout, string name, IReadOnlyList<PropertyDescriptor> properties)
    {
        var body = new VerticalStackLayout { Spacing = 1, Padding = new Thickness(0, 0, 0, 4) };
        var chevron = new Label { FontSize = 10, WidthRequest = 12, VerticalTextAlignment = TextAlignment.Center };
        chevron.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        var title = new Label
        {
            Text = name.ToUpperInvariant(),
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
            AutomationId = $"inspector-group-{name}",
            HeightRequest = 24,
            ColumnSpacing = 2,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(chevron, 0);
        header.Add(title, 1);
        header.Add(count, 2);
        SemanticProperties.SetHeadingLevel(header, SemanticHeadingLevel.Level3);

        var group = new PropertyGroup(name, header, chevron, body, [.. properties.Select(property => new InspectorRow(property))]);
        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) =>
        {
            bool open = !body.IsVisible;
            _groupExpanded[name] = open;
            ShowGroupOpen(group, open);
            if (open && _workspace.Session.Current.Find(layout.Element) is DesignerNode element)
            {
                UpdateRows(layout, group, element);
            }
        };
        header.GestureRecognizers.Add(toggle);
        if (layout.Root.Count > 0)
        {
            layout.Root.Add(Divider());
        }

        layout.Root.Add(header);
        layout.Root.Add(body);
        layout.Groups.Add(group);
    }

    private static void ShowGroupOpen(PropertyGroup group, bool open)
    {
        group.Chevron.Text = open ? "▾" : "▸";
        group.Body.IsVisible = open;
        SemanticProperties.SetDescription(group.Header, $"{group.Name}, {group.Rows.Count} properties, {(open ? "expanded" : "collapsed")}");
    }

    // Builds the rows of one queued group per main-thread turn, so the panes are drawn in between,
    // for as long as the layout is shown with the same element.
    private void UpdateRowsLater(PropertyLayout layout, Queue<PropertyGroup> groups)
    {
        ElementId element = layout.Element;
        Dispatcher.Dispatch(() =>
        {
            if (layout.Element != element ||
                !layout.Root.IsVisible ||
                _workspace.Session.Current.Find(element) is not DesignerNode node)
            {
                return;
            }

            PropertyGroup group = groups.Dequeue();
            if (group.Body.IsVisible)
            {
                UpdateRows(layout, group, node);
            }

            if (groups.Count > 0)
            {
                UpdateRowsLater(layout, groups);
            }
        });
    }

    // Brings the group's rows up to the element's values; returns how many it built.
    private int UpdateRows(PropertyLayout layout, PropertyGroup group, DesignerNode element)
    {
        int built = 0;
        // The body holds the views of the rows that have one, in row order.
        int index = 0;
        foreach (InspectorRow row in group.Rows)
        {
            DesignerValue? value = element.Properties.GetValueOrDefault(row.Property.Name);
            if (!row.Shows(value) && !row.TryShowInPlace(value))
            {
                if (row.View is not null)
                {
                    group.Body.RemoveAt(index);
                }

                row.ShowInPlace = null;
                row.View = CreateRow(layout, row, value);
                row.Value = value;
                row.IsCurrent = true;
                built++;
                if (row.View is not null)
                {
                    group.Body.Insert(index, row.View);
                }
            }

            if (row.View is not null)
            {
                index++;
            }
        }

        return built;
    }

    // A property the XAML sets has a bold name and a reset button that removes the attribute;
    // an unset one shows its default, dimmed (see PropertyEditorContext). A bound one is
    // read-only here and edited in the Bindings section; another markup value, such as a
    // resource, is shown as written until the user overrides it. The row edits the element its
    // layout shows at the time.
    private View? CreateRow(PropertyLayout layout, InspectorRow inspectorRow, DesignerValue? written)
    {
        PropertyDescriptor property = inspectorRow.Property;
        if (written is { Kind: DesignerValueKind.MarkupExtension } &&
            BindingMarkup.TryParse(written.Text, out BindingMarkup? binding))
        {
            return BoundPropertyRow(property.Name, binding!);
        }

        Label name = NameLabel(property.Name);
        ToolTipProperties.SetText(name, $"{property.Name} ({property.ValueType.Name})");
        Grid row = PropertyRow(name);
        // Created once the property is set: most rows never need one.
        Button? reset = null;
        View? editor = null;
        View? panel = null;

        void ShowSetState(bool isSet)
        {
            name.FontAttributes = isSet ? FontAttributes.Bold : FontAttributes.None;
            name.SetDynamicResource(Label.TextColorProperty, isSet ? "TextPrimary" : "TextSecondary");
            if (isSet && reset is null)
            {
                reset = ResetButton(property.Name);
                reset.Clicked += (_, _) => _committer.Commit(layout.Element, property, null);
                row.Add(reset, 2, 0);
            }

            reset?.IsVisible = isSet;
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
                    _committer.Commit(layout.Element, property, newValue);
                    // The row stays: it shows what was typed. If the document did not take that as
                    // typed (it normalized or rejected it), the next refresh shows what it has.
                    DesignerValue? committed = _workspace.Session.Current.Find(layout.Element)?.Properties.GetValueOrDefault(property.Name);
                    inspectorRow.Value = committed;
                    inspectorRow.IsCurrent = committed?.Text == newValue;
                    ShowSetState(committed is not null);
                },
                _status.Error,
                _defaults.Get(layout.Descriptor, property.Name));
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
                inspectorRow.IsCurrent = false;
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
        inspectorRow.ShowInPlace = value =>
        {
            if (value is { Kind: not DesignerValueKind.Literal } || editor is not IPropertyValueView view)
            {
                return false;
            }

            view.ShowValue(value?.Text);
            ShowSetState(value is not null);
            return true;
        };
        return row;
    }

    // Name, editor and reset columns; a second row holds a wide editor or an editor's panel.
    private static Grid PropertyRow(Label name)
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
        return row;
    }

    private static Button ResetButton(string propertyName)
    {
        Button reset = EditorButton("↺", $"property-reset-{propertyName}", $"Reset {propertyName} to its default");
        reset.FontSize = 12;
        ToolTipProperties.SetText(reset, "Reset to default");
        return reset;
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

    /// <summary>The rows of one property list, and the element they show.</summary>
    private sealed class PropertyLayout(InspectorLayoutKey key, ControlDescriptor descriptor)
    {
        public InspectorLayoutKey Key { get; } = key;

        public ControlDescriptor Descriptor { get; } = descriptor;

        public VerticalStackLayout Root { get; } = new() { Spacing = 0 };

        public List<PropertyGroup> Groups { get; } = [];

        public ElementId Element { get; set; }
    }

    private sealed record PropertyGroup(string Name, Grid Header, Label Chevron, VerticalStackLayout Body, IReadOnlyList<InspectorRow> Rows);

    /// <summary>
    /// One property's row: built when its group first opens, and when its value changes either
    /// shown in place (<see cref="ShowInPlace"/>) or built again.
    /// </summary>
    private sealed class InspectorRow(PropertyDescriptor property)
    {
        public PropertyDescriptor Property { get; } = property;

        /// <summary>The row's view; null before it is built and for a property no editor handles.</summary>
        public View? View { get; set; }

        /// <summary>The value the row shows.</summary>
        public DesignerValue? Value { get; set; }

        /// <summary>False until the row is built, and after an edit the document did not take as shown.</summary>
        public bool IsCurrent { get; set; }

        /// <summary>Shows another literal value with the view as it is, if its editor can; null when it cannot.</summary>
        public Func<DesignerValue?, bool>? ShowInPlace { get; set; }

        public bool Shows(DesignerValue? value) => IsCurrent && Value == value;

        /// <summary>Whether the row now shows the value without being rebuilt.</summary>
        public bool TryShowInPlace(DesignerValue? value)
        {
            if (View is null || ShowInPlace?.Invoke(value) != true)
            {
                return false;
            }

            Value = value;
            IsCurrent = true;
            return true;
        }
    }
}
