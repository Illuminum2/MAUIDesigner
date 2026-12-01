namespace MauiDesigner.App.Common;

public enum DesignerStatusKind
{
    Info,
    Success,
    Error
}

public sealed record DesignerStatusMessage(string Text, DesignerStatusKind Kind);

/// <summary>The message shown in the status bar: progress, results and errors from any pane.</summary>
public sealed class DesignerStatus
{
    public event EventHandler<DesignerStatusMessage>? Changed;

    public DesignerStatusMessage Current { get; private set; } = new(string.Empty, DesignerStatusKind.Info);

    public void Info(string text) => Show(text, DesignerStatusKind.Info);

    public void Success(string text) => Show(text, DesignerStatusKind.Success);

    public void Error(string text) => Show(text, DesignerStatusKind.Error);

    private void Show(string text, DesignerStatusKind kind)
    {
        Current = new DesignerStatusMessage(text, kind);
        Changed?.Invoke(this, Current);
    }
}
