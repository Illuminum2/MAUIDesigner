using System.Diagnostics;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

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
    /// Whether the document change being handled came from a commit that already updated the
    /// live control, so the canvas needs no rebuild. Reading it resets it.
    /// </summary>
    public bool ConsumeIncrementalChange()
    {
        bool incremental = _nextChangeIsIncremental;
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

    private void Reject(string message)
    {
        _status.Error(message);
        Rejected?.Invoke(this, EventArgs.Empty);
    }
}
