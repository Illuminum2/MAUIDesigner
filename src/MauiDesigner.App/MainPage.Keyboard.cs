using MauiDesigner.App.Common;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App;

// Keyboard shortcuts. On Windows they are accelerators on the page's native root; on
// macOS the Edit and Design menus send them to an invisible first responder. Either way
// they are ignored while a text field is being edited.
public partial class MainPage
{
#if WINDOWS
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

        bool alt = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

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
        }
    }

    private void AttachKeyboardAccelerators(Microsoft.UI.Xaml.FrameworkElement root)
    {
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.C, () => _workspace.CopySelection());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.X, () => _workspace.CutSelection());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.V, () => _ = _workspace.Paste());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.D, () => _ = _workspace.DuplicateSelection());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.A, () => _workspace.SelectAll());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.Z, () => _workspace.Session.Undo());
        AddKeyboardAccelerator(root, Windows.System.VirtualKey.Y, () => _workspace.Session.Redo());
    }

    private void AddKeyboardAccelerator(
        Microsoft.UI.Xaml.FrameworkElement root,
        Windows.System.VirtualKey key,
        Action action)
    {
        var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator
        {
            Key = key,
            Modifiers = Windows.System.VirtualKeyModifiers.Control
        };
        accelerator.Invoked += (_, args) =>
        {
            if (IsTextInputFocused())
            {
                return;
            }

            action();
            args.Handled = true;
        };
        root.KeyboardAccelerators.Add(accelerator);
        _keyboardAccelerators.Add(accelerator);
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
            "selectAll" => true,
            _ => false
        };
    }

    private bool CanDeleteGridTrack(GridAxis axis) =>
        _workspace.TryGetSelectedGridCell(axis, out DesignerNode? grid, out _) && GridTracks.Count(grid!, axis) > 1;
#endif
}
