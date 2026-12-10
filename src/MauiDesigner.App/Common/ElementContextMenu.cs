using MauiDesigner.App.Catalog;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Common;

/// <summary>An entry of a context menu: a command, a submenu, or (without text) a separator.</summary>
public sealed record ContextMenuEntry(string? Text, Action? Action = null, IReadOnlyList<ContextMenuEntry>? Children = null)
{
    public static ContextMenuEntry Separator { get; } = new(Text: null);
}

/// <summary>
/// The right-click menu of an element on the canvas and in the hierarchy: edit commands,
/// Wrap in / Unwrap, and row and column commands for elements in a Grid. A command
/// applies to the selection, which the right-clicked element joins first.
/// </summary>
public sealed class ElementContextMenu
{
    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly DesignerStatus _status;

    public ElementContextMenu(IControlCatalog catalog, DesignerWorkspace workspace, DesignerStatus status)
    {
        _catalog = catalog;
        _workspace = workspace;
        _status = status;
    }

    public void Attach(View target, ElementId elementId)
    {
#if WINDOWS
        // WinUI asks for the menu when it is opened, so it reflects the document then.
        target.HandlerChanged += (_, _) =>
        {
            if (target.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native)
            {
                return;
            }

            native.ContextRequested -= OnContextRequested;
            native.ContextRequested += OnContextRequested;
        };

        void OnContextRequested(Microsoft.UI.Xaml.UIElement sender, Microsoft.UI.Xaml.Input.ContextRequestedEventArgs args)
        {
            var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
            foreach (ContextMenuEntry entry in Entries(elementId))
            {
                menu.Items.Add(WinUiItem(entry));
            }

            // At the pointer for a right-click; at the element for Shift+F10 or the menu key.
            if (args.TryGetPosition(sender, out Windows.Foundation.Point point))
            {
                menu.ShowAt(sender, point);
            }
            else
            {
                menu.ShowAt((Microsoft.UI.Xaml.FrameworkElement)sender);
            }

            args.Handled = true;
        }
#elif MACCATALYST
        // Views are recreated whenever the document changes, so the menu is built for the
        // document they show.
        var menu = new MenuFlyout();
        foreach (ContextMenuEntry entry in Entries(elementId))
        {
            menu.Add(MauiItem(entry));
        }

        FlyoutBase.SetContextFlyout(target, menu);
#endif
    }

    /// <summary>The menu entries for an element in the current document.</summary>
    public IReadOnlyList<ContextMenuEntry> Entries(ElementId elementId)
    {
        DesignerDocument document = _workspace.Session.Current;
        DesignerNode? node = document.Find(elementId);
        var entries = new List<ContextMenuEntry>
        {
            Command("Cut", "cut", _workspace.CutSelection),
            Command("Copy", "copy", _workspace.CopySelection),
            Command("Paste", "paste", () => _workspace.Paste()),
            Command("Duplicate", "duplicate", () => _workspace.DuplicateSelection()),
            Command("Delete", "delete", _workspace.DeleteSelection),
            ContextMenuEntry.Separator,
            Command("Move up", "moveUp", () => _workspace.MoveSelection(-1)),
            Command("Move down", "moveDown", () => _workspace.MoveSelection(1))
        };
        if (node is null || node.Id == document.Root.Id)
        {
            return entries;
        }

        entries.Add(ContextMenuEntry.Separator);
        entries.Add(new ContextMenuEntry(
            "Wrap in",
            Children: _workspace.WrapContainers
                .Select(container => Command(container.DisplayName, "wrapIn", () => _workspace.WrapSelection(container)))
                .ToArray()));
        if (node.Children.Length > 0)
        {
            entries.Add(Command("Unwrap", "unwrap", _workspace.UnwrapSelection));
        }

        if (document.FindParent(node.Id) is DesignerNode parent &&
            _catalog.TryGet(parent.ControlType, out ControlDescriptor? descriptor) &&
            descriptor?.RuntimeType == typeof(Grid))
        {
            entries.Add(new ContextMenuEntry("Grid", Children:
            [
                Command("Insert row above", "insertRowAbove", () => _workspace.InsertGridTrack(GridAxis.Row, after: false)),
                Command("Insert row below", "insertRowBelow", () => _workspace.InsertGridTrack(GridAxis.Row, after: true)),
                Command("Insert column before", "insertColumnBefore", () => _workspace.InsertGridTrack(GridAxis.Column, after: false)),
                Command("Insert column after", "insertColumnAfter", () => _workspace.InsertGridTrack(GridAxis.Column, after: true)),
                ContextMenuEntry.Separator,
                Command("Delete row", "deleteRow", () => _workspace.DeleteGridTrack(GridAxis.Row)),
                Command("Delete column", "deleteColumn", () => _workspace.DeleteGridTrack(GridAxis.Column))
            ]));
        }

        return entries;

        // command: the host.command name, which a failure reports to the IDE host.
        ContextMenuEntry Command(string text, string command, Action action) => new(text, () =>
        {
            try
            {
                if (_workspace.Session.Current.Find(elementId) is null)
                {
                    return;
                }

                if (!_workspace.SelectedIds.Contains(elementId))
                {
                    _workspace.Select(elementId);
                }

                action();
            }
            catch (InvalidOperationException exception)
            {
                _status.ReportCommandFailure(command, $"{text}: {exception.Message}");
            }
        });
    }

#if WINDOWS
    private static Microsoft.UI.Xaml.Controls.MenuFlyoutItemBase WinUiItem(ContextMenuEntry entry)
    {
        if (entry.Text is null)
        {
            return new Microsoft.UI.Xaml.Controls.MenuFlyoutSeparator();
        }

        if (entry.Children is not null)
        {
            var submenu = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem { Text = entry.Text };
            foreach (ContextMenuEntry child in entry.Children)
            {
                submenu.Items.Add(WinUiItem(child));
            }

            return submenu;
        }

        var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = entry.Text };
        item.Click += (_, _) => entry.Action?.Invoke();
        return item;
    }
#elif MACCATALYST
    private static IMenuElement MauiItem(ContextMenuEntry entry)
    {
        if (entry.Text is null)
        {
            return new MenuFlyoutSeparator();
        }

        if (entry.Children is not null)
        {
            var submenu = new MenuFlyoutSubItem { Text = entry.Text };
            foreach (ContextMenuEntry child in entry.Children)
            {
                submenu.Add(MauiItem(child));
            }

            return submenu;
        }

        var item = new MenuFlyoutItem { Text = entry.Text };
        item.Clicked += (_, _) => entry.Action?.Invoke();
        return item;
    }
#endif
}
