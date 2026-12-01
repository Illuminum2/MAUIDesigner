using MauiDesigner.App.Common;

namespace MauiDesigner.App;

// Keyboard shortcuts. On Windows they are accelerators on the page's native root; on
// macOS the Edit and Design menus send them to an invisible first responder. Either way
// they are ignored while a text field is being edited.
public partial class MainPage
{
#if WINDOWS
    private Microsoft.UI.Xaml.FrameworkElement? _platformRoot;
    private readonly List<Microsoft.UI.Xaml.Input.KeyboardAccelerator> _keyboardAccelerators = [];
#elif MACCATALYST
    private DesignerCommandResponder? _commandResponder;
#endif

    protected override void OnHandlerChanged()
    {
#if WINDOWS
        if (_platformRoot is not null)
        {
            DetachKeyboardAccelerators();
            _platformRoot.RemoveHandler(
                Microsoft.UI.Xaml.UIElement.KeyDownEvent,
                new Microsoft.UI.Xaml.Input.KeyEventHandler(OnNativeKeyDown));
            _platformRoot.GotFocus -= OnNativeFocusChanged;
            _platformRoot.LostFocus -= OnNativeFocusChanged;
        }
#endif
        base.OnHandlerChanged();
#if WINDOWS
        if (Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement root)
        {
            _platformRoot = root;
            root.AddHandler(
                Microsoft.UI.Xaml.UIElement.KeyDownEvent,
                new Microsoft.UI.Xaml.Input.KeyEventHandler(OnNativeKeyDown),
                true);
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

    private void OnNativeKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (IsTextInputFocused())
        {
            return;
        }

        bool control = DesignerModifierKeys.IsSelectionModifierPressed();
        bool alt = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (control)
        {
            switch (e.Key)
            {
                case Windows.System.VirtualKey.C:
                    _workspace.CopySelection();
                    e.Handled = true;
                    return;
                case Windows.System.VirtualKey.X:
                    _workspace.CutSelection();
                    e.Handled = true;
                    return;
                case Windows.System.VirtualKey.V:
                    _ = _workspace.Paste();
                    e.Handled = true;
                    return;
                case Windows.System.VirtualKey.D:
                    _ = _workspace.DuplicateSelection();
                    e.Handled = true;
                    return;
            }
        }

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

    private bool CanExecuteShortcut(string command)
    {
        if (MacDesignerInput.IsTextInputFocused)
        {
            return false;
        }

        return command switch
        {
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
#endif
}
