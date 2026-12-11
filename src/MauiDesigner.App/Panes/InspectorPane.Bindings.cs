using System.Collections.Immutable;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Mvvm;
using MauiDesigner.App.PropertyEditing;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The Bindings section (docs/mvvm.md section 8): what the selected element is connected to in
/// the ViewModel. The data context row sets the page's <c>x:DataType</c>, command properties get
/// a dropdown of the context's commands, bound properties open the binding editor, and the
/// element's binding problems come with their quick fixes. Every change is one undoable
/// document command, written into the XAML like any other edit.
/// </summary>
public partial class InspectorPane
{
    private const string NoContextOption = "None";
    private const string DefaultOption = "Default";

    // The binding being edited, kept while the analysis refreshes so typing is not lost.
    private (ElementId Element, string Property)? _editing;

    // Whether the editor for _editing is on screen: it is not while the analysis is still running,
    // and then a new analysis must render it.
    private bool _editorShown;

    /// <summary>Shows a new analysis or project state, unless the user is editing a binding.</summary>
    public void RefreshBindings()
    {
        DesignerNode? selected = _workspace.SelectionCount == 1 ? _workspace.Session.Current.Find(_workspace.SelectedId) : null;
        if (_editorShown && _editing is { } editing && editing.Element == selected?.Id)
        {
            return;
        }

        RenderBindings(selected);
    }

    /// <summary>Opens the Bindings section.</summary>
    public void ShowBindings() => BindingsSection.IsExpanded = true;

    /// <summary>Opens the binding editor for <paramref name="propertyName"/> of the selected element.</summary>
    public void EditBinding(string propertyName)
    {
        _editing = (_workspace.SelectedId, propertyName);
        BindingsSection.IsExpanded = true;
        RenderBindings(_workspace.Session.Current.Find(_workspace.SelectedId));
    }

    private void RenderBindings(DesignerNode? selected)
    {
        _editorShown = false;
        if (_editing is { } editing && editing.Element != selected?.Id)
        {
            _editing = null;
        }

        // A closed section is rendered when it opens, not on every selection.
        if (!BindingsSection.IsExpanded)
        {
            return;
        }

        BindingsHost.Clear();

        // An item template has no properties to bind, but shows its item type and its problems.
        ControlDescriptor? descriptor = null;
        if (selected is null || (!selected.IsTemplate && (!_catalog.TryGet(selected.ControlType, out descriptor) || descriptor is null)))
        {
            BindingsHost.Add(Note(_workspace.SelectionCount > 1 ? "Select one control to see its bindings." : "Select a control to see its bindings.", "TextMuted"));
            return;
        }

        ProjectTypesStatus status = _bindings.Status;
        string? unavailable = status.State switch
        {
            ProjectTypesState.NoProject => "Open a page of a .NET MAUI project to see its ViewModels.",
            ProjectTypesState.NotBuilt => "Build the project to see its ViewModels.",
            ProjectTypesState.Failed => $"The project's build could not be read ({status.Message}). It is read again after the next build.",
            _ => null
        };
        if (unavailable is not null)
        {
            if (status.State == ProjectTypesState.NotBuilt)
            {
                AddBuildRow(unavailable);
            }
            else
            {
                BindingsHost.Add(Note(unavailable, status.State == ProjectTypesState.Failed ? "Danger" : "TextMuted"));
            }

            return;
        }

        DesignerDocument document = _workspace.Session.Current;
        BindingSnapshot? snapshot = _bindings.Snapshot;
        XamlSourceMap? map = snapshot is null ? null : _xamlWorkspace.SourceMap(document);
        if (snapshot is null || map is null || !map.TryGetRange(selected.Id, out XamlSourceRange range))
        {
            BindingsHost.Add(Note(
                status.State == ProjectTypesState.Loading ? "Reading the project's ViewModels..." : "Checking bindings...",
                "TextMuted"));
            return;
        }

        AddBuildRow(status.IsStale && status.BuiltUtc is { } built
            ? $"ViewModel info is from the last build ({built.ToLocalTime():HH:mm}). Build to refresh."
            : null);

        DesignerNode? parent = document.FindParent(selected.Id);
        IReadOnlyList<BindingTargetProperty> properties = descriptor is null
            ? []
            : CatalogBindingTargetTypes.BindableProperties(PropertyInspectorDescriptorSource.Compose(descriptor, selected, parent));
        BindingsInspection inspection = BindingsInspection.Create(
            snapshot,
            range,
            properties,
            _bindings.Problems(document).GetValueOrDefault(selected.Id, []));

        AddContextRow(inspection, snapshot);
        AddContextActions(inspection, snapshot, selected);
        foreach (BindingDiagnostic diagnostic in inspection.Diagnostics)
        {
            BindingsHost.Add(DiagnosticRow(diagnostic, inspection, snapshot, selected.Id, map, document));
        }

        if (inspection.Commands.Length > 0)
        {
            BindingsHost.Add(GroupHeader("Commands"));
            AncestorCommands? parentCommands = AncestorCommands.For(snapshot, inspection.Context);
            foreach (CommandBindingRow command in inspection.Commands)
            {
                BindingsHost.Add(WithReveal(CommandRow(selected.Id, command, parentCommands, properties, snapshot), RevealCommandButton(command)));
                if (command.ParameterProperty is not null)
                {
                    BindingsHost.Add(CommandParameterRow(selected.Id, command, inspection, snapshot));
                }
            }
        }

        if (inspection.Bindings.Length > 0)
        {
            BindingsHost.Add(GroupHeader("Bound properties"));
            foreach (BoundPropertyRow row in inspection.Bindings)
            {
                BindingsHost.Add(BoundRow(selected.Id, row));
                if (_editing?.Property == row.Site.PropertyName && row.CanEdit)
                {
                    BindingsHost.Add(BindingEditor(selected.Id, row.Site.PropertyName, row.Site.Binding, inspection.Context.Type, PropertyType(properties, row.Site.PropertyName), snapshot));
                }
            }
        }

        if (_editing is { } open && inspection.Unbound.FirstOrDefault(property => property.Name == open.Property) is { } unbound)
        {
            BindingsHost.Add(GroupHeader($"Bind {unbound.Name}"));
            BindingsHost.Add(BindingEditor(selected.Id, unbound.Name, null, inspection.Context.Type, unbound.Type, snapshot));
        }
        else if (inspection.Unbound.Length > 0)
        {
            BindingsHost.Add(BindPropertyPicker(selected.Id, inspection.Unbound));
        }
    }

    private void AddContextRow(BindingsInspection inspection, BindingSnapshot snapshot)
    {
        BindingsHost.Add(FieldLabel("Data context"));
        string source = inspection.ContextSource.Length == 0
            ? string.Empty
            : inspection.Context.IsCompiled ? inspection.ContextSource : $"{inspection.ContextSource}, not compiled";
        if (!inspection.SetsPageContext)
        {
            BindingsHost.Add(Value(
                inspection.Context.Type is { } type
                    ? source.Length == 0 ? type.DisplayName : $"{type.DisplayName}  ({source})"
                    : "Unknown: these bindings are not checked"));
            return;
        }

        ImmutableArray<(ClrTypeName Type, string? AssemblyName)> viewModels = snapshot.ViewModels;
        var picker = new Picker { AutomationId = "bindings-data-context" };
        picker.Items.Add(NoContextOption);
        foreach ((ClrTypeName type, _) in viewModels)
        {
            picker.Items.Add(viewModels.Count(candidate => candidate.Type.Name == type.Name) > 1 ? type.FullName : type.DisplayName);
        }

        ClrTypeName? current = snapshot.Analysis.DataContext.Type;
        int index = viewModels.Select(entry => entry.Type).ToList().IndexOf(current!);
        picker.Items.Add(OtherTypeOption);
        picker.SelectedIndex = index < 0 ? 0 : index + 1;
        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedIndex == picker.Items.Count - 1)
            {
                ChooseOtherType(null, snapshot);
                return;
            }

            ClrTypeName? chosen = picker.SelectedIndex <= 0 ? null : viewModels[picker.SelectedIndex - 1].Type;
            if (chosen == current && snapshot.Analysis.DataContext.Source == DataContextSource.DataType)
            {
                return;
            }

            _committer.Execute(new SetDataTypeCommand(chosen, chosen is null ? null : snapshot.AssemblyNameFor(chosen)), "setDataType");
        };
        BindingsHost.Add(picker);
        if (current is null && snapshot.Analysis.DataContext.DeclaredDataType is null)
        {
            BindingsHost.Add(Note(
                viewModels.IsEmpty ? "No ViewModel found. Build the project to see its ViewModels, or set x:DataType." : "No ViewModel found. Choose one or set x:DataType.",
                "TextMuted"));
        }
        else if (source.Length > 0)
        {
            BindingsHost.Add(Detail(current is null ? $"{snapshot.Analysis.DataContext.DeclaredDataType} is not in the build" : source));
        }
    }

    private View DiagnosticRow(
        BindingDiagnostic diagnostic,
        BindingsInspection inspection,
        BindingSnapshot snapshot,
        ElementId elementId,
        XamlSourceMap map,
        DesignerDocument document)
    {
        var row = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        row.Add(new Label
        {
            Text = diagnostic.Severity == BindingDiagnosticSeverity.Info ? "ⓘ" : "⚠",
            FontSize = 12,
            TextColor = SeverityColor(diagnostic.Severity)
        }, 0);
        row.Add(new Label
        {
            Text = diagnostic.Message,
            FontSize = 11,
            LineBreakMode = LineBreakMode.WordWrap,
            TextColor = diagnostic.Severity == BindingDiagnosticSeverity.Error ? SeverityColor(diagnostic.Severity) : Resource("TextPrimary")
        }, 1);

        Action? fix = diagnostic switch
        {
            { Code: BindingDiagnosticCode.MissingDataType, SuggestedDataType: { } type } when inspection.SetsPageContext =>
                () => _committer.Execute(new SetDataTypeCommand(type, snapshot.AssemblyNameFor(type)), "setDataType"),
            { Code: BindingDiagnosticCode.TemplateWithoutDataType, SuggestedDataType: { } type } =>
                () => _ = SetTemplateDataTypeAsync(snapshot, map, document, diagnostic.ElementRange, type),
            _ => null
        };
        if (fix is not null)
        {
            var button = new Button
            {
                Text = "Set x:DataType",
                Style = (Style)Application.Current!.Resources["CompactToolbarButton"],
                FontSize = 10,
                HeightRequest = 26,
                MinimumHeightRequest = 26,
                VerticalOptions = LayoutOptions.Start,
                AutomationId = $"bindings-fix-{diagnostic.Code}"
            };
            SemanticProperties.SetDescription(button, $"Set x:DataType to {diagnostic.SuggestedDataType!.DisplayName}");
            button.Clicked += (_, _) => fix();
            row.Add(button, 2);
        }

        return row;
    }

    private async Task SetTemplateDataTypeAsync(
        BindingSnapshot snapshot,
        XamlSourceMap map,
        DesignerDocument document,
        XamlSourceRange templateRange,
        ClrTypeName type)
    {
        string? assembly = await _bindings.RunAsync(types => types.AssemblyOf(type));
        if (!ReferenceEquals(document, _workspace.Session.Current))
        {
            return;
        }

        IDocumentCommand? command = SetTemplateDataTypeCommand.For(
            snapshot.Xaml, document, map, templateRange, type, assembly == snapshot.ProjectAssemblyName ? null : assembly);
        if (command is null)
        {
            _status.ReportCommandFailure("setDataType", "This template cannot be changed here; set its x:DataType in the XAML.");
            return;
        }

        _committer.Execute(command, "setDataType");
    }

    /// <param name="parentCommands">The page ViewModel's commands, offered after the context's own to elements that bind to something else, such as item template content.</param>
    private View CommandRow(
        ElementId elementId,
        CommandBindingRow command,
        AncestorCommands? parentCommands,
        IReadOnlyList<BindingTargetProperty> properties,
        BindingSnapshot snapshot)
    {
        var layout = new VerticalStackLayout { Spacing = 3 };
        layout.Add(FieldLabel(command.PropertyName));
        var picker = new Picker { AutomationId = $"bindings-command-{command.PropertyName}" };
        picker.Items.Add("—");
        foreach (DataTypeMember member in command.Commands)
        {
            picker.Items.Add(member.Name);
        }

        ImmutableArray<DataTypeMember> parents = parentCommands?.Commands ?? [];
        foreach (DataTypeMember member in parents)
        {
            picker.Items.Add(ParentCommandLabel(parentCommands!, member));
        }

        DataTypeMember? boundParent = parentCommands?.BoundBy(command.Site);
        string? bound = boundParent is null ? command.Site?.Binding.Path : null;
        int index = boundParent is not null
            ? command.Commands.Length + parents.IndexOf(boundParent)
            : command.Commands.Select(member => member.Name).ToList().IndexOf(bound ?? string.Empty);
        if (command.Site is not null && index < 0)
        {
            // Bound to something the list does not offer, e.g. a parent ViewModel's command.
            picker.Items.Add(command.Site.Binding.ToString());
            index = picker.Items.Count - 2;
        }

        picker.SelectedIndex = command.Site is null ? 0 : index + 1;
        picker.IsEnabled = !(command.Site?.IsPropertyElement ?? false);
        picker.SelectedIndexChanged += (_, _) =>
        {
            int chosen = picker.SelectedIndex - 1;
            if (chosen >= command.Commands.Length)
            {
                if (chosen - command.Commands.Length < parents.Length)
                {
                    BindParentCommand(elementId, command, parentCommands!, parents[chosen - command.Commands.Length], properties, snapshot);
                }

                return;
            }

            _committer.CommitBinding(
                elementId,
                command.PropertyName,
                chosen < 0 ? null :
                boundParent is null ? command.Site?.Binding.WithPath(command.Commands[chosen].Name) ?? BindingMarkup.Create(command.Commands[chosen].Name) :
                BindingMarkup.Create(command.Commands[chosen].Name));
        };
        layout.Add(picker);
        if (command.Commands.FirstOrDefault(member => member.Name == bound) is { } current)
        {
            layout.Add(Detail(CommandDetail(current)));
        }
        else if (boundParent is not null)
        {
            layout.Add(Detail($"{parentCommands!.Type.DisplayName}, the page's ViewModel · {CommandDetail(boundParent)}"));
        }
        else if (command.Commands.IsEmpty && command.Site is null && parents.IsEmpty)
        {
            layout.Add(Detail("Choose a data context to list its commands."));
        }

        return layout;
    }

    private static string ParentCommandLabel(AncestorCommands parentCommands, DataTypeMember command) =>
        $"{command.Name} ({parentCommands.Type.DisplayName})";

    /// <summary>
    /// Binds a page ViewModel command from inside an item template (docs/mvvm.md, M4): the
    /// <c>RelativeSource</c> form, passing the item as <c>CommandParameter</c>. A binding that
    /// already reaches the ViewModel keeps its form and changes only its path.
    /// </summary>
    private void BindParentCommand(
        ElementId elementId,
        CommandBindingRow command,
        AncestorCommands parentCommands,
        DataTypeMember chosen,
        IReadOnlyList<BindingTargetProperty> properties,
        BindingSnapshot snapshot)
    {
        if (parentCommands.BoundBy(command.Site) is not null)
        {
            _committer.CommitBinding(elementId, command.PropertyName, command.Site!.Binding.WithPath(chosen.Name));
            return;
        }

        _committer.Execute(
            new BindAncestorCommandCommand(
                elementId,
                command.PropertyName,
                parentCommands.Type,
                chosen.Name,
                AncestorCommands.ParameterProperty(command.PropertyName, properties.Select(property => property.Name)),
                snapshot.AssemblyNameFor(parentCommands.Type)),
            "setBinding");
    }

    private View BoundRow(ElementId elementId, BoundPropertyRow row)
    {
        var layout = new VerticalStackLayout { Spacing = 2 };
        layout.Add(FieldLabel(row.Site.PropertyName));
        var line = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) }
        };
        line.Add(Value(row.Site.Binding.ToString()), 0);
        if (RevealButton(row.Site, $"bindings-reveal-{row.Site.PropertyName}") is { } reveal)
        {
            line.Add(reveal, 3);
        }

        if (row.CanEdit)
        {
            Button edit = SmallButton("Edit", $"Edit the binding of {row.Site.PropertyName}", $"bindings-edit-{row.Site.PropertyName}");
            edit.Clicked += (_, _) => EditBinding(row.Site.PropertyName);
            Button unbind = SmallButton("✕", $"Unbind {row.Site.PropertyName}", $"bindings-unbind-{row.Site.PropertyName}");
            unbind.Clicked += (_, _) =>
            {
                _editing = null;
                _committer.CommitBinding(elementId, row.Site.PropertyName, null);
            };
            line.Add(edit, 1);
            line.Add(unbind, 2);
        }

        layout.Add(line);
        layout.Add(Detail(row.CanEdit ? row.Detail : $"{row.Detail}. Written as a <Binding> element: edit it in the XAML."));
        return layout;
    }

    private View BindPropertyPicker(ElementId elementId, ImmutableArray<BindingTargetProperty> unbound)
    {
        var picker = new Picker { Title = "Bind property...", AutomationId = "bindings-bind-property" };
        foreach (BindingTargetProperty property in unbound)
        {
            picker.Items.Add(property.Name);
        }

        picker.SelectedIndexChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0)
            {
                _editing = (elementId, unbound[picker.SelectedIndex].Name);
                Dispatcher.Dispatch(() => RenderBindings(_workspace.Session.Current.Find(elementId)));
            }
        };
        return picker;
    }

    /// <summary>The binding editor: member, Mode, Converter, StringFormat and FallbackValue.</summary>
    private View BindingEditor(
        ElementId elementId,
        string propertyName,
        BindingMarkup? existing,
        ClrTypeName? contextType,
        ClrTypeName? propertyType,
        BindingSnapshot snapshot)
    {
        _editorShown = true;
        BindingEdit edit = existing is null ? new BindingEdit(string.Empty) : BindingEdit.From(existing);
        var layout = new VerticalStackLayout { Spacing = 4 };

        var path = new Entry { Text = edit.Path, Placeholder = "Path, e.g. Name or SelectedItem.Title", AutomationId = "binding-editor-path" };
        if (contextType is not null)
        {
            layout.Add(FieldLabel($"Member of {contextType.DisplayName}"));
            var members = new Picker { Title = "Loading members...", AutomationId = "binding-editor-member", IsEnabled = false };
            layout.Add(members);
            _ = LoadMembersAsync(members, path, contextType, propertyType);
        }

        layout.Add(FieldLabel("Path"));
        layout.Add(path);

        var mode = new Picker { AutomationId = "binding-editor-mode" };
        mode.Items.Add(DefaultOption);
        foreach (string name in BindingEdit.Modes)
        {
            mode.Items.Add(name);
        }

        mode.SelectedIndex = Math.Max(0, mode.Items.IndexOf(edit.Mode ?? DefaultOption));
        layout.Add(FieldLabel("Mode"));
        layout.Add(mode);

        var converter = new Picker { AutomationId = "binding-editor-converter" };
        converter.Items.Add(NoContextOption);
        foreach (string key in snapshot.ConverterKeys)
        {
            converter.Items.Add(key);
        }

        string? writtenConverter = edit.Converter is not null && edit.ConverterKey is null ? edit.Converter.ToString() : null;
        if (writtenConverter is not null)
        {
            converter.Items.Add(writtenConverter);
        }
        else if (edit.ConverterKey is { } key && !converter.Items.Contains(key))
        {
            // Declared outside the page, e.g. in App.xaml.
            converter.Items.Add(key);
        }

        converter.SelectedIndex = edit.Converter is null ? 0 : Math.Max(0, converter.Items.IndexOf(writtenConverter ?? edit.ConverterKey!));
        layout.Add(FieldLabel("Converter"));
        layout.Add(converter);

        // A value written as a markup extension cannot be edited here; an empty field keeps it.
        string KeptOr(string argument, string placeholder) =>
            BindingEdit.WrittenAsExtension(existing, argument) is { } written ? $"Kept as written: {written}" : placeholder;
        var format = new Entry { Text = edit.StringFormat, Placeholder = KeptOr("StringFormat", "e.g. {0:C}"), AutomationId = "binding-editor-string-format" };
        layout.Add(FieldLabel("StringFormat"));
        layout.Add(format);
        var fallback = new Entry
        {
            Text = edit.FallbackValue,
            Placeholder = KeptOr("FallbackValue", "Shown when the path cannot be resolved"),
            AutomationId = "binding-editor-fallback",
        };
        layout.Add(FieldLabel("FallbackValue"));
        layout.Add(fallback);

        var buttons = new HorizontalStackLayout { Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
        var apply = new Button
        {
            Text = existing is null ? "Bind" : "Apply",
            Style = (Style)Application.Current!.Resources["ToolbarPrimaryButton"],
            AutomationId = "binding-editor-apply"
        };
        apply.Clicked += (_, _) =>
        {
            MarkupValue? chosenConverter = converter.SelectedIndex <= 0
                ? null
                : converter.Items[converter.SelectedIndex] == writtenConverter
                    ? edit.Converter
                    : BindingEdit.StaticResource(converter.Items[converter.SelectedIndex]);
            BindingEdit result = edit with
            {
                Path = path.Text ?? string.Empty,
                Mode = mode.SelectedIndex <= 0 ? null : mode.Items[mode.SelectedIndex],
                Converter = chosenConverter,
                StringFormat = format.Text,
                FallbackValue = fallback.Text
            };
            _editing = null;
            _committer.CommitBinding(elementId, propertyName, result.ApplyTo(existing));
        };
        var cancel = new Button { Text = "Cancel", Style = (Style)Application.Current!.Resources["ToolbarButton"], AutomationId = "binding-editor-cancel" };
        cancel.Clicked += (_, _) =>
        {
            _editing = null;
            RenderBindings(_workspace.Session.Current.Find(elementId));
        };
        buttons.Add(apply);
        buttons.Add(cancel);
        layout.Add(buttons);

        return new Border
        {
            Padding = new Thickness(10, 8),
            BackgroundColor = Resource("SurfaceSubtle"),
            Stroke = Resource("Border"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            Content = layout
        };
    }

    private async Task LoadMembersAsync(Picker members, Entry path, ClrTypeName contextType, ClrTypeName? propertyType)
    {
        ImmutableArray<BindingMemberChoice> choices = await _bindings.RunAsync(types => BindingMemberChoices.For(types, contextType, propertyType));
        if (choices.IsDefaultOrEmpty)
        {
            members.Title = "No member fits this property";
            return;
        }

        foreach (BindingMemberChoice choice in choices)
        {
            members.Items.Add($"{choice.Path}  ({choice.Member.Type.DisplayName})");
        }

        members.Title = "Choose a member";
        members.IsEnabled = true;
        int current = choices.Select(choice => choice.Path).ToList().IndexOf(path.Text ?? string.Empty);
        members.SelectedIndex = current;
        members.SelectedIndexChanged += (_, _) =>
        {
            if (members.SelectedIndex >= 0)
            {
                path.Text = choices[members.SelectedIndex].Path;
            }
        };
    }

    private static ClrTypeName? PropertyType(IReadOnlyList<BindingTargetProperty> properties, string name) =>
        properties.FirstOrDefault(property => property.Name == name)?.Type;

    private static string CommandDetail(DataTypeMember command)
    {
        string parameter = command.CommandParameterType is { } type ? $" · parameter {type.DisplayName}" : string.Empty;
        string kind = command.IsAsyncCommand ? " · async" : string.Empty;
        return $"{command.Type.DisplayName}{parameter}{kind}";
    }

    private static Label GroupHeader(string text) =>
        new()
        {
            Text = text.ToUpperInvariant(),
            FontSize = 9,
            FontAttributes = FontAttributes.Bold,
            TextColor = Resource("Primary"),
            Margin = new Thickness(0, 6, 0, 0)
        };

    private static Label FieldLabel(string text) =>
        new() { Text = text, FontSize = 10, TextColor = Resource("TextSecondary") };

    private static Label Value(string text) =>
        new()
        {
            Text = text,
            FontSize = 11,
            LineBreakMode = LineBreakMode.TailTruncation,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = Resource("TextPrimary")
        };

    private static Label Detail(string text) =>
        new() { Text = text, FontSize = 10, LineBreakMode = LineBreakMode.WordWrap, TextColor = Resource("TextMuted") };

    private static Button SmallButton(string text, string description, string automationId)
    {
        var button = new Button
        {
            Text = text,
            AutomationId = automationId,
            Style = (Style)Application.Current!.Resources["CompactToolbarButton"],
            FontSize = 10,
            HeightRequest = 26,
            MinimumHeightRequest = 26
        };
        SemanticProperties.SetDescription(button, description);
        return button;
    }

    private static Color SeverityColor(BindingDiagnosticSeverity severity) =>
        severity switch
        {
            BindingDiagnosticSeverity.Error => Resource("Danger"),
            BindingDiagnosticSeverity.Warning => Color.FromArgb("#B45309"),
            _ => Resource("TextSecondary")
        };

    private static Color Resource(string key) => (Color)Application.Current!.Resources[key];
}
