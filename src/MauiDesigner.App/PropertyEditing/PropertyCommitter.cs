using System.Diagnostics;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.PropertyEditing;

/// <summary>
/// Validates and applies a property value from the inspector or an IDE host as one undoable
/// change, updating the live control in place when it can.
/// </summary>
public sealed class PropertyCommitter
{
    private readonly DesignerWorkspace _workspace;
    private readonly ControlMaterializer _materializer;
    private readonly DesignerStatus _status;
    private bool _nextChangeIsIncremental;

    public PropertyCommitter(DesignerWorkspace workspace, ControlMaterializer materializer, DesignerStatus status)
    {
        _workspace = workspace;
        _materializer = materializer;
        _status = status;
    }

    /// <summary>Raised when a value is not applied, so views showing it can show the current value again.</summary>
    public event EventHandler? Rejected;

    /// <summary>
    /// Whether the document change being handled came from a commit, or a canvas move or
    /// resize, that already updated the live control, so the canvas needs no rebuild. Reading
    /// it resets it.
    /// </summary>
    public bool ConsumeIncrementalChange()
    {
        // Both flags are read, so neither outlives the change it was set for.
        bool incremental = _nextChangeIsIncremental | _materializer.ConsumeChangeAppliedInPlace();
        _nextChangeIsIncremental = false;
        return incremental;
    }

    /// <summary>
    /// Sets the property to <paramref name="text"/>, or with null removes its attribute so it
    /// takes its default again.
    /// </summary>
    public void Commit(ElementId elementId, PropertyDescriptor property, string? text)
    {
        DesignerNode? selected = _workspace.Session.Current.Find(elementId);
        if (selected is null)
        {
            Rejected?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!PropertyInspectorDescriptorSource.TryNormalize(property, text, out string? normalized, out string? error))
        {
            Reject(error!);
            return;
        }

        DesignerValue? oldValue = selected.Properties.GetValueOrDefault(property.Name);
        DesignerValue? newValue = normalized is null ? null : DesignerValue.Literal(normalized);
        if (oldValue == newValue)
        {
            Rejected?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (newValue is not null && !DesignerValueConverter.TryConvert(newValue.Text, property.ValueType, out _))
        {
            Reject($"{property.Name}: invalid {property.ValueType.Name}");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        _nextChangeIsIncremental = newValue is not null &&
            _materializer.TryApplyProperty(selected.Id, property.Name, newValue);
        _workspace.Session.Execute(new SetPropertyCommand(selected.Id, property.Name, newValue));
        stopwatch.Stop();
        DesignerPerformance.Report("literal-property-commit", stopwatch.Elapsed, 16);
        _status.Success(newValue is null ? $"{property.Name} reset to its default" : $"{property.Name} updated");
    }

    /// <summary>
    /// Binds <paramref name="propertyName"/> to <paramref name="binding"/>, replacing any value it
    /// had, or removes the binding when it is <c>null</c>; one undoable change either way.
    /// </summary>
    public void CommitBinding(ElementId elementId, string propertyName, BindingMarkup? binding)
    {
        DesignerNode? element = _workspace.Session.Current.Find(elementId);
        DesignerValue? value = binding is null ? null : new DesignerValue(binding.ToString(), DesignerValueKind.MarkupExtension);
        if (element is null || element.Properties.GetValueOrDefault(propertyName) == value)
        {
            Rejected?.Invoke(this, EventArgs.Empty);
            return;
        }

        _workspace.Session.Execute(new SetPropertyCommand(elementId, propertyName, value));
        _status.Success(binding is null ? $"{propertyName} unbound" : $"{propertyName} bound to {binding.Path}");
    }

    /// <summary>Runs a document command from the inspector, reporting a failure in the status bar.</summary>
    public void Execute(IDocumentCommand command, string commandName)
    {
        try
        {
            _workspace.Session.Execute(command);
            _status.Success(command.Description);
        }
        catch (InvalidOperationException exception)
        {
            _status.ReportCommandFailure(commandName, exception.Message);
        }
    }

    private void Reject(string message)
    {
        _status.Error(message);
        Rejected?.Invoke(this, EventArgs.Empty);
    }
}
