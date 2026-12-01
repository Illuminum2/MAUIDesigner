namespace MauiDesigner.App.Hosting;

/// <summary>A <c>host.command</c> received from the IDE (docs/PROTOCOL.md section 3).</summary>
public sealed record HostedDesignerCommand(
    string Name,
    string? ControlType = null,
    string? ElementId = null,
    string? PropertyName = null,
    string? Value = null,
    int? Offset = null);
