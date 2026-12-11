using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Host.Protocol;

namespace MauiDesigner.App;

// Keyboard shortcuts (the table is in docs/designer.md). On Windows they are accelerators
// on the page's native root; on macOS the menus send them to an invisible first responder.
// Either way they are ignored while a text field is being edited.
public partial class MainPage
{
    // Arrow keys move elements that AbsoluteLayout positions, in design units; with Shift
    // they move ten times as far.
    private static readonly IReadOnlyDictionary<string, (double X, double Y)> NudgeOffsets =
        new Dictionary<string, (double X, double Y)>
        {
            ["nudgeLeft"] = (-1, 0),
            ["nudgeRight"] = (1, 0),
            ["nudgeUp"] = (0, -1),
            ["nudgeDown"] = (0, 1),
            ["nudgeLeftFar"] = (-10, 0),
            ["nudgeRightFar"] = (10, 0),
            ["nudgeUpFar"] = (0, -10),
            ["nudgeDownFar"] = (0, 10)
        };

#if WINDOWS
    private const Windows.System.VirtualKeyModifiers Ctrl = Windows.System.VirtualKeyModifiers.Control;
    private const Windows.System.VirtualKeyModifiers CtrlShift =
        Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift;

    // Ctrl shortcuts; Scene Builder's, with Ctrl for ⌘. Keys without a VirtualKey name are
    // the US-layout OEM codes: 187 '=', 189 '-', 219 '[', 221 ']'.
    private static readonly (Windows.System.VirtualKey Key, Windows.System.VirtualKeyModifiers Modifiers, string Command)[]
        Accelerators =
        [
            (Windows.System.VirtualKey.C, Ctrl, "copy"),
            (Windows.System.VirtualKey.X, Ctrl, "cut"),
            (Windows.System.VirtualKey.V, Ctrl, "paste"),
            (Windows.System.VirtualKey.D, Ctrl, "duplicate"),
            (Windows.System.VirtualKey.A, Ctrl, "selectAll"),
            (Windows.System.VirtualKey.A, CtrlShift, "selectNone"),
            (Windows.System.VirtualKey.Z, Ctrl, "undo"),
            (Windows.System.VirtualKey.Y, Ctrl, "redo"),
            (Windows.System.VirtualKey.Up, Ctrl, "selectParent"),
            (Windows.System.VirtualKey.Down, Ctrl, "selectFirstChild"),
            (Windows.System.VirtualKey.Right, Ctrl, "selectNextSibling"),
            (Windows.System.VirtualKey.Left, Ctrl, "selectPreviousSibling"),
            ((Windows.System.VirtualKey)221, CtrlShift, "bringToFront"),
            ((Windows.System.VirtualKey)221, Ctrl, "bringForward"),
            ((Windows.System.VirtualKey)219, Ctrl, "sendBackward"),
            ((Windows.System.VirtualKey)219, CtrlShift, "sendToBack"),
            (Windows.System.VirtualKey.U, Ctrl, "unwrap"),
            (Windows.System.VirtualKey.P, Ctrl, "runPreview"),
            ((Windows.System.VirtualKey)187, Ctrl, "zoomIn"),
            ((Windows.System.VirtualKey)189, Ctrl, "zoomOut"),
            (Windows.System.VirtualKey.Number7, Ctrl, "toggleLeftPanel"),
            (Windows.System.VirtualKey.Number8, Ctrl, "toggleRightPanel")
        ];

    private Microsoft.UI.Xaml.FrameworkElement? _platformRoot;
    private readonly List<Microsoft.UI.Xaml.Input.KeyboardAccelerator> _keyboardAccelerators = [];

    // RemoveHandler needs the instance AddHandler was given.
    private Microsoft.UI.Xaml.Input.KeyEventHandler? _nativeKeyDown;
#elif MACCATALYST
    private DesignerCommandResponder? _commandResponder;
#endif

    protected override void OnHandlerChanged()
    {
#if WINDOWS
        if (_platformRoot is not null)
        {
            DetachKeyboardAccelerators();
            _platformRoot.RemoveHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent, _nativeKeyDown);
            _platformRoot.GotFocus -= OnNativeFocusChanged;
            _platformRoot.LostFocus -= OnNativeFocusChanged;
        }
#endif
        base.OnHandlerChanged();
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement root)
        {
            _platformRoot = root;
            _nativeKeyDown = OnNativeKeyDown;
            root.AddHandler(Microsoft.UI.Xaml.UIElement.KeyDownEvent, _nativeKeyDown, true);
            root.GotFocus += OnNativeFocusChanged;
            root.LostFocus += OnNativeFocusChanged;
            AttachKeyboardAccelerators(root);
        }
#elif MACCATALYST
        MacDesignerInput.TextInputFocusChanged -= OnMacTextInputFocusChanged;
        _commandResponder?.RemoveFromSuperview();
        _commandResponder = null;
        if (Handler?.PlatformView is UIKit.UIView root)
        {
            MacDesignerInput.StartObservingTextInput();
            MacDesignerInput.TextInputFocusChanged += OnMacTextInputFocusChanged;
            _commandResponder = new DesignerCommandResponder(CanExecuteShortcut, ExecuteDesignerCommand);
            root.AddSubview(_commandResponder);
        }
#endif
    }

#if WINDOWS
    private void OnNativeFocusChanged(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) =>
        _platformRoot?.DispatcherQueue.TryEnqueue(() =>
            _hostBridge.SendTextInputFocusChanged(IsTextInputFocused()));

    // Ctrl shortcuts are keyboard accelerators. They run before KeyDown, which still
    // reaches this handler (it sees handled events too), so handling them here as well
    // would paste or duplicate twice.
    private void OnNativeKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (IsTextInputFocused())
        {
            return;
        }

        bool alt = IsKeyDown(Windows.System.VirtualKey.Menu);
        if (alt && e.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down)
        {
            _ = _workspace.MoveSelection(e.Key == Windows.System.VirtualKey.Up ? -1 : 1);
            e.Handled = true;
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Delete)
        {
            _workspace.DeleteSelection();
            e.Handled = true;
            return;
        }

        // Arrows that a list or scroll view used, or that carry Ctrl or Alt, are not nudges.
        if (!e.Handled && !alt && !IsKeyDown(Windows.System.VirtualKey.Control) &&
            NudgeCommand(e.Key, IsKeyDown(Windows.System.VirtualKey.Shift)) is string nudge)
        {
            ExecuteDesignerCommand(nudge);
            e.Handled = true;
            return;
        }

        ForwardUnhandledKey(e, alt);
    }

    // Embedded in an IDE tab, the designer process gets the keys typed into it, so the IDE's
    // key bindings never see them. Keys the designer leaves, such as Ctrl+S or F5, go to the
    // host to run (designer.unhandledKey); the designer's own shortcuts never do.
    private void ForwardUnhandledKey(Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e, bool alt)
    {
        var keyStroke = new DesignerKeyStroke
        {
            VirtualKey = (int)e.Key,
            Control = IsKeyDown(Windows.System.VirtualKey.Control),
            Shift = IsKeyDown(Windows.System.VirtualKey.Shift),
            Alt = alt
        };
        if (e.Handled || e.KeyStatus.WasKeyDown || !keyStroke.BelongsToIde || IsAccelerator(keyStroke))
        {
            return;
        }

        _hostBridge.SendUnhandledKey(keyStroke);
        e.Handled = true;
    }

    private static bool IsAccelerator(DesignerKeyStroke keyStroke)
    {
        Windows.System.VirtualKeyModifiers modifiers =
            (keyStroke.Control ? Windows.System.VirtualKeyModifiers.Control : default) |
            (keyStroke.Shift ? Windows.System.VirtualKeyModifiers.Shift : default) |
            (keyStroke.Alt ? Windows.System.VirtualKeyModifiers.Menu : default);
        return Accelerators.Any(accelerator =>
            (int)accelerator.Key == keyStroke.VirtualKey && accelerator.Modifiers == modifiers);
    }

    private static string? NudgeCommand(Windows.System.VirtualKey key, bool shift) =>
        (key, shift) switch
        {
            (Windows.System.VirtualKey.Left, false) => "nudgeLeft",
            (Windows.System.VirtualKey.Right, false) => "nudgeRight",
            (Windows.System.VirtualKey.Up, false) => "nudgeUp",
            (Windows.System.VirtualKey.Down, false) => "nudgeDown",
            (Windows.System.VirtualKey.Left, true) => "nudgeLeftFar",
            (Windows.System.VirtualKey.Right, true) => "nudgeRightFar",
            (Windows.System.VirtualKey.Up, true) => "nudgeUpFar",
            (Windows.System.VirtualKey.Down, true) => "nudgeDownFar",
            _ => null
        };

    private static bool IsKeyDown(Windows.System.VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(key)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void AttachKeyboardAccelerators(Microsoft.UI.Xaml.FrameworkElement root)
    {
        foreach ((Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers modifiers, string command) in Accelerators)
        {
            var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
            {
                Key = key,
                Modifiers = modifiers
            };
            accelerator.Invoked += (_, args) =>
            {
                if (IsTextInputFocused())
                {
                    return;
                }

                ExecuteDesignerCommand(command);
                args.Handled = true;
            };
            root.KeyboardAccelerators.Add(accelerator);
            _keyboardAccelerators.Add(accelerator);
        }
    }

    private void DetachKeyboardAccelerators()
    {
        if (_platformRoot is not null)
        {
            foreach (Microsoft.UI.Xaml.Input.KeyboardAccelerator accelerator in _keyboardAccelerators)
            {
                _platformRoot.KeyboardAccelerators.Remove(accelerator);
            }
        }

        _keyboardAccelerators.Clear();
    }

    private bool IsTextInputFocused() =>
        _platformRoot?.XamlRoot is not null &&
        Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(_platformRoot.XamlRoot) is
            Microsoft.UI.Xaml.Controls.TextBox or
            Microsoft.UI.Xaml.Controls.RichEditBox or
            Microsoft.UI.Xaml.Controls.PasswordBox;
#endif

#if MACCATALYST
    private void OnMacTextInputFocusChanged(object? sender, bool focused)
    {
        _hostBridge.SendTextInputFocusChanged(focused);
        if (!focused)
        {
            Dispatcher.Dispatch(RestoreMacCommandFocus);
        }
    }

    // Menu shortcuts reach the designer only while its command responder is first
    // responder; a text field takes that role while it is edited.
    private void RestoreMacCommandFocus()
    {
        if (_commandResponder?.Window is not null && !MacDesignerInput.IsTextInputFocused)
        {
            _commandResponder.BecomeFirstResponder();
        }
    }

    private bool CanExecuteShortcut(string command, string? controlType)
    {
        if (MacDesignerInput.IsTextInputFocused)
        {
            return false;
        }

        return command switch
        {
            "wrapIn" => _catalog.Controls.FirstOrDefault(descriptor => descriptor.Id.FullName == controlType) is
                { } container && _workspace.CanWrapSelection(container),
            "unwrap" => _workspace.CanUnwrapSelection,
            "insertRowAbove" or "insertRowBelow" => _workspace.TryGetSelectedGridCell(GridAxis.Row, out _, out _),
            "insertColumnBefore" or "insertColumnAfter" => _workspace.TryGetSelectedGridCell(GridAxis.Column, out _, out _),
            "deleteRow" => CanDeleteGridTrack(GridAxis.Row),
            "deleteColumn" => CanDeleteGridTrack(GridAxis.Column),
            "copy" => _workspace.CanCopy,
            "cut" => _workspace.CanCut,
            "paste" => _workspace.CanPaste,
            "duplicate" => _workspace.CanDuplicate,
            "undo" => _workspace.Session.CanUndo,
            "redo" => _workspace.Session.CanRedo,
            "delete" or "moveUp" or "moveDown" => _workspace.SelectionCount > 0,
            "bringForward" or "bringToFront" => _workspace.CanMoveSelectionDown,
            "sendBackward" or "sendToBack" => _workspace.CanMoveSelectionUp,
            "selectAll" or "zoomIn" or "zoomOut" or "toggleLeftPanel" or "toggleRightPanel" or "runPreview" => true,
            "selectNone" => _workspace.SelectionCount > 1 || _workspace.SelectedId != _workspace.Session.Current.Root.Id,
            "selectParent" => _workspace.FindSelectionStep(SelectionStep.Parent) is not null,
            "selectFirstChild" => _workspace.FindSelectionStep(SelectionStep.FirstChild) is not null,
            "selectNextSibling" => _workspace.FindSelectionStep(SelectionStep.NextSibling) is not null,
            "selectPreviousSibling" => _workspace.FindSelectionStep(SelectionStep.PreviousSibling) is not null,
            _ when NudgeOffsets.ContainsKey(command) => _workspace.CanNudgeSelection,
            _ => false
        };
    }

    private bool CanDeleteGridTrack(GridAxis axis) =>
        _workspace.TryGetSelectedGridCell(axis, out DesignerNode? grid, out _) && GridTracks.Count(grid!, axis) > 1;
#endif
}
