using System.Collections.Immutable;
using MauiDesigner.App.Mvvm;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Mvvm;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The Bindings section's actions beyond editing bindings (docs/mvvm.md, M4): "Build" next to
/// the stale note, "Go to" for ViewModel types and members, <c>CommandParameter</c> rows, and an
/// element's own <c>x:DataType</c> with "Other type…". Build and Go to need a host that declares
/// the <c>requestBuild</c> and <c>revealSymbol</c> features; standalone they are not shown.
/// </summary>
public partial class InspectorPane
{
    private const string InheritOption = "None (inherit)";
    private const string OtherTypeOption = "Other type…";
    private const string NoParameterOption = "—";
    private const string LiteralOption = "Text…";
    private const int MaxTypeMatches = 30;

    // The element whose "Other type…" list is open; null for the page's x:DataType.
    private (ElementId? Element, int Generation)? _choosingType;

    // The command parameter whose text entry is open, until a text is applied.
    private (ElementId Element, string Property)? _editingParameter;

    /// <summary>The note that the ViewModel info predates the sources, or that a requested build failed, with "Build".</summary>
    private void AddBuildRow(string? note)
    {
        BuildRequest build = _bindings.Build;
        if (note is null && build.State != BuildRequestState.Failed)
        {
            return;
        }

        if (!_bindings.CanRequestBuild)
        {
            if (note is not null)
            {
                BindingsHost.Add(Note(note, "TextMuted"));
            }

            return;
        }

        var row = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        row.Add(Note(note ?? string.Empty, "TextMuted"), 0);
        Button button = SmallButton(build.IsRunning ? "Building…" : "Build", "Build the project in the IDE", "bindings-build");
        button.IsEnabled = !build.IsRunning;
        button.Clicked += (_, _) => _bindings.RequestBuild();
        row.Add(button, 1);
        BindingsHost.Add(row);
        if (build.State == BuildRequestState.Failed)
        {
            BindingsHost.Add(Note(build.Message!, "Danger"));
        }
    }

    /// <summary>"Go to" for a ViewModel type or member, when the host can show it; <c>null</c> otherwise.</summary>
    private Button? RevealButton(ClrTypeName? type, string? memberName, string automationId)
    {
        if (type is null || !_bindings.CanRevealSymbols)
        {
            return null;
        }

        string target = memberName is null ? type.DisplayName : $"{type.DisplayName}.{memberName}";
        Button button = SmallButton("Go to", $"Show {target} in the source", automationId);
        button.Clicked += async (_, _) => await _bindings.RevealAsync(type, memberName);
        return button;
    }

    /// <summary>"Go to" for the member a binding resolves to, on the type that declares it.</summary>
    private Button? RevealButton(BindingSite site, string automationId) =>
        site.Member is { } member ? RevealButton(member.DeclaringType, member.Name, automationId) : null;

    /// <summary>Adds <paramref name="view"/> with a "Go to" button after it, when there is one.</summary>
    private static View WithReveal(View view, Button? reveal)
    {
        if (reveal is null)
        {
            return view;
        }

        var row = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        row.Add(view, 0);
        row.Add(reveal, 1);
        return row;
    }

    /// <summary>
    /// Below the data context: "Go to" the context type, and for any element but the page its own
    /// <c>x:DataType</c>, set or removed with <see cref="SetDataTypeCommand"/> on the element.
    /// </summary>
    private void AddContextActions(BindingsInspection inspection, BindingSnapshot snapshot, DesignerNode selected)
    {
        if (RevealButton(inspection.Context.Type, null, "bindings-reveal-context") is { } reveal)
        {
            BindingsHost.Add(reveal);
        }

        if (!inspection.IsPage)
        {
            AddElementDataTypeRow(inspection, snapshot, selected);
        }

        if (_choosingType is { } choosing && choosing.Generation == snapshot.Generation &&
            choosing.Element == (inspection.IsPage ? null : selected.Id))
        {
            BindingsHost.Add(OtherTypeList(choosing.Element, snapshot));
        }
    }

    private void AddElementDataTypeRow(BindingsInspection inspection, BindingSnapshot snapshot, DesignerNode selected)
    {
        ClrTypeName? declared = inspection.DeclaresDataType ? inspection.Context.Type : null;
        List<(ClrTypeName Type, string? AssemblyName)> choices = [.. snapshot.ViewModels];
        if (declared is not null && !choices.Any(choice => choice.Type == declared))
        {
            choices.Insert(0, (declared, snapshot.AssemblyNameFor(declared)));
        }

        var picker = new Picker { AutomationId = "bindings-element-data-type" };
        picker.Items.Add(InheritOption);
        foreach ((ClrTypeName type, _) in choices)
        {
            picker.Items.Add(choices.Count(candidate => candidate.Type.Name == type.Name) > 1 ? type.FullName : type.DisplayName);
        }

        picker.Items.Add(OtherTypeOption);
        int current = declared is null ? -1 : choices.FindIndex(choice => choice.Type == declared);
        bool unresolved = inspection.DeclaresDataType && declared is null;
        if (unresolved)
        {
            // An x:DataType the build does not have: shown as written, until another is chosen.
            picker.Items.Insert(1, selected.Properties.GetValueOrDefault("x:DataType")?.Text ?? "x:DataType");
        }

        int offset = unresolved ? 2 : 1;
        picker.SelectedIndex = unresolved ? 1 : current + 1;
        picker.SelectedIndexChanged += (_, _) =>
        {
            int index = picker.SelectedIndex;
            if (index == picker.Items.Count - 1)
            {
                ChooseOtherType(selected.Id, snapshot);
            }
            else if (index == 0 && inspection.DeclaresDataType)
            {
                _committer.Execute(new SetDataTypeCommand(null, null, selected.Id), "setDataType");
            }
            else if (index >= offset && choices[index - offset] is var chosen && chosen.Type != declared)
            {
                _committer.Execute(new SetDataTypeCommand(chosen.Type, chosen.AssemblyName, selected.Id), "setDataType");
            }
        };

        BindingsHost.Add(FieldLabel(selected.IsTemplate ? "x:DataType (the item type)" : "This element's x:DataType"));
        BindingsHost.Add(picker);
    }

    /// <summary>Opens the list of the build's other types for the element's, or with <c>null</c> the page's, <c>x:DataType</c>.</summary>
    private void ChooseOtherType(ElementId? element, BindingSnapshot snapshot)
    {
        _choosingType = (element, snapshot.Generation);
        Dispatcher.Dispatch(() => RenderBindings(_workspace.Session.Current.Find(_workspace.SelectedId)));
    }

    /// <summary>"Other type…": a filter over the build's public types, beyond its ViewModels.</summary>
    private View OtherTypeList(ElementId? element, BindingSnapshot snapshot)
    {
        var layout = new VerticalStackLayout { Spacing = 3 };
        var filter = new Entry { Placeholder = "Filter types, e.g. Product", AutomationId = "bindings-other-type-filter" };
        var matches = new VerticalStackLayout { Spacing = 2 };
        Button cancel = SmallButton("Cancel", "Close the type list", "bindings-other-type-cancel");
        cancel.Clicked += (_, _) =>
        {
            _choosingType = null;
            Dispatcher.Dispatch(() => RenderBindings(_workspace.Session.Current.Find(_workspace.SelectedId)));
        };
        layout.Add(FieldLabel("Other type"));
        layout.Add(WithReveal(filter, cancel));
        layout.Add(matches);
        _ = LoadOtherTypesAsync(element, snapshot, filter, matches);
        return layout;
    }

    private async Task LoadOtherTypesAsync(ElementId? element, BindingSnapshot snapshot, Entry filter, VerticalStackLayout matches)
    {
        (ClrTypeName Type, string? AssemblyName)[] types = await _bindings.RunAsync(project => project.DataTypeCandidates
            .Select(type => (type, project.AssemblyOf(type)))
            .ToArray()) ?? [];
        void Show()
        {
            matches.Clear();
            string text = filter.Text?.Trim() ?? string.Empty;
            (ClrTypeName Type, string? AssemblyName)[] found = types
                .Where(entry => entry.Type.FullName.Contains(text, StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => !entry.Type.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                .ThenBy(entry => entry.Type.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach ((ClrTypeName type, string? assembly) in found.Take(MaxTypeMatches))
            {
                Button choose = SmallButton(type.FullName, $"Set x:DataType to {type.FullName}", $"bindings-other-type-{type.Name}");
                choose.HorizontalOptions = LayoutOptions.Fill;
                choose.Clicked += (_, _) =>
                {
                    _choosingType = null;
                    _committer.Execute(
                        new SetDataTypeCommand(type, assembly == snapshot.ProjectAssemblyName ? null : assembly, element),
                        "setDataType");
                };
                matches.Add(choose);
            }

            if (found.Length == 0)
            {
                matches.Add(Detail(types.Length == 0 ? "The build has no other public types." : "No type matches."));
            }
            else if (found.Length > MaxTypeMatches)
            {
                matches.Add(Detail($"{found.Length - MaxTypeMatches} more: type more of the name."));
            }
        }

        Dispatcher.Dispatch(() =>
        {
            filter.TextChanged += (_, _) => Show();
            Show();
        });
    }

    /// <summary>
    /// The row for a command's <c>CommandParameter</c>: none, the context itself (<c>{Binding .}</c>,
    /// the item in a template), a member of the context, or a text.
    /// </summary>
    private View CommandParameterRow(ElementId elementId, CommandBindingRow command, BindingsInspection inspection, BindingSnapshot snapshot)
    {
        string property = command.ParameterProperty!;
        DesignerNode? element = _workspace.Session.Current.Find(elementId);
        DesignerValue? written = element?.Properties.GetValueOrDefault(property);
        BindingSite? site = command.ParameterSite;
        ClrTypeName? context = inspection.Context.Type;
        ImmutableArray<DataTypeMember> members = snapshot.Describe(context)?.Members
            .Where(member => member.Kind != DataMemberKind.Command)
            .OrderBy(member => command.ParameterType is { } type && member.Type != type)
            .ThenBy(member => member.Name, StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray() ?? [];

        var picker = new Picker { AutomationId = $"bindings-parameter-{property}" };
        picker.Items.Add(NoParameterOption);
        picker.Items.Add(context is null ? "{Binding .}" : $"{{Binding .}}, the {context.DisplayName}");
        foreach (DataTypeMember member in members)
        {
            picker.Items.Add(member.Name);
        }

        picker.Items.Add(LiteralOption);
        int literalIndex = picker.Items.Count - 1;
        bool isLiteral = written is not null && site is null && written.Kind != DesignerValueKind.MarkupExtension;
        int index = written is null ? 0
            : isLiteral ? literalIndex
            : site is { Binding.Source: null } && site.Binding.Path is null or "." ? 1
            : site is { Binding.Source: null } ? members.Select(member => member.Name).ToList().IndexOf(site.Binding.Path!) is var at && at >= 0 ? at + 2 : -1
            : -1;
        if (index < 0)
        {
            // Bound in a form the list does not offer, such as through a Source.
            picker.Items.Insert(1, written!.Text);
            literalIndex++;
            index = 1;
        }

        int firstMember = picker.Items.Count - 1 - members.Length;
        picker.SelectedIndex = index;
        bool editingText = _editingParameter == (elementId, property);
        var text = new Entry { Text = isLiteral ? written!.Text : string.Empty, Placeholder = "Text passed to the command", AutomationId = $"bindings-parameter-text-{property}" };
        text.IsVisible = isLiteral || editingText;
        text.Completed += (_, _) =>
        {
            _editingParameter = null;
            _committer.Execute(new SetPropertyCommand(elementId, property, string.IsNullOrEmpty(text.Text) ? null : DesignerValue.Literal(text.Text)), "setProperty");
        };
        picker.SelectedIndexChanged += (_, _) =>
        {
            int chosen = picker.SelectedIndex;
            if (chosen == index && !isLiteral)
            {
                return;
            }

            if (chosen == literalIndex)
            {
                _editingParameter = (elementId, property);
                text.IsVisible = true;
                text.Focus();
                return;
            }

            _editingParameter = null;
            if (chosen == 0)
            {
                _committer.Execute(new SetPropertyCommand(elementId, property, null), "setProperty");
            }
            else if (picker.Items[chosen].StartsWith("{Binding .}", StringComparison.Ordinal))
            {
                _committer.CommitBinding(elementId, property, BindingMarkup.Create("."));
            }
            else if (chosen >= firstMember && chosen < literalIndex)
            {
                _committer.CommitBinding(elementId, property, BindingMarkup.Create(members[chosen - firstMember].Name));
            }
        };

        var layout = new VerticalStackLayout { Spacing = 3 };
        layout.Add(FieldLabel(property));
        layout.Add(WithReveal(picker, site is null ? null : RevealButton(site, $"bindings-reveal-{property}")));
        layout.Add(text);
        if (command.ParameterType is { } parameterType)
        {
            layout.Add(Detail($"{command.Site!.Binding.Path} takes a {parameterType.DisplayName}."));
        }

        return layout;
    }

    /// <summary>"Go to" the command a command property is bound to.</summary>
    private Button? RevealCommandButton(CommandBindingRow command) =>
        command.Site is { } site ? RevealButton(site, $"bindings-reveal-{command.PropertyName}") : null;
}
