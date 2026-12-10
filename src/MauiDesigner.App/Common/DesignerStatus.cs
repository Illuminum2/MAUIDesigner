namespace MauiDesigner.App.Common;

public enum DesignerStatusKind
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record DesignerStatusMessage(string Text, DesignerStatusKind Kind);

/// <summary>A command that failed: its name (the <c>host.command</c> name where there is one, docs/PROTOCOL.md) and the error.</summary>
public sealed record DesignerCommandFailure(string Command, string Message);

/// <summary>The message shown in the status bar: progress, results and errors from any pane.</summary>
public sealed class DesignerStatus
{
    public event EventHandler<DesignerStatusMessage>? Changed;

    /// <summary>
    /// Raised by <see cref="ReportCommandFailure"/>. The shell forwards these to an IDE host,
    /// whose user may not see this status bar (an embedded designer shows only the canvas).
    /// </summary>
    public event EventHandler<DesignerCommandFailure>? CommandFailed;

    public DesignerStatusMessage Current { get; private set; } = new(string.Empty, DesignerStatusKind.Info);

    public void Info(string text) => Show(text, DesignerStatusKind.Info);

    public void Success(string text) => Show(text, DesignerStatusKind.Success);

    /// <summary>Something the designer could not show as the app would, such as a missing resource.</summary>
    public void Warning(string text) => Show(text, DesignerStatusKind.Warning);

    public void Error(string text) => Show(text, DesignerStatusKind.Error);

    /// <summary>Shows the error of a command that failed and raises <see cref="CommandFailed"/>.</summary>
    /// <param name="command">The command's name, such as <c>wrapIn</c>.</param>
    public void ReportCommandFailure(string command, string text)
    {
        Error(text);
        CommandFailed?.Invoke(this, new DesignerCommandFailure(command, text));
    }

    private void Show(string text, DesignerStatusKind kind)
    {
        Current = new DesignerStatusMessage(text, kind);
        Changed?.Invoke(this, Current);
    }
}
