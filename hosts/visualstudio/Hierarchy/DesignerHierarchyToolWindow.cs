using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

using MauiDesigner.Host.Protocol;

using Microsoft.VisualStudio.Shell;

using IComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace MauiDesigner.VisualStudio
{
    /// <summary>
    /// The designer's element tree. Docked as a tab beside Solution Explorer by default
    /// (MauiDesignerPackage's ProvideToolWindow); also under View › Other Windows.
    /// </summary>
    [Guid(WindowGuidString)]
    public sealed class DesignerHierarchyToolWindow : ToolWindowPane
    {
        // Visual Studio remembers a tool window's position by this GUID. Version 0.1.0 had no
        // default dock and opened floating; a new GUID lets existing installs start docked.
        public const string WindowGuidString = "19ea1f77-aa55-4a21-9030-539c3889b257";
        private readonly DesignerHierarchyControl _control;

        public DesignerHierarchyToolWindow() : base(null)
        {
            Caption = "MAUI Designer Hierarchy";
            _control = new DesignerHierarchyControl();
            Content = _control;
        }

        internal void SetOwner(DesignerPane? owner) => _control.SetOwner(owner);

        internal void UpdateItems(
            IReadOnlyList<DesignerHierarchyItem> items,
            IReadOnlyList<DesignerWrapContainer> wrapContainers) =>
            _control.UpdateItems(items, wrapContainers);
    }

    internal sealed class DesignerHierarchyControl : UserControl
    {
        private const string DragFormat = "MauiDesigner.HierarchyElement";
        private const string NoDesignerText = "Open a XAML file with MAUI Designer to see its hierarchy.";
        private const string LoadingText = "The hierarchy appears when the designer has loaded the page.";
        private readonly ListBox _items;
        private readonly DockPanel _content;
        private readonly TextBlock _placeholder;
        private DesignerPane? _owner;
        private IReadOnlyList<DesignerWrapContainer> _wrapContainers = new List<DesignerWrapContainer>();
        private DesignerHierarchyItem? _rightClickedRow;
        private bool _updating;
        private Point _dragStart;

        internal DesignerHierarchyControl()
        {
            var root = new DockPanel();
            var toolbar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(4)
            };
            toolbar.Children.Add(ActionButton("Up", "Move selected element up", "moveUp"));
            toolbar.Children.Add(ActionButton("Down", "Move selected element down", "moveDown"));
            toolbar.Children.Add(ActionButton("Delete", "Delete selected element", "delete"));
            DockPanel.SetDock(toolbar, Dock.Top);
            root.Children.Add(toolbar);

            _items = new ListBox
            {
                BorderThickness = new Thickness(0),
                AllowDrop = true
            };
            _items.SelectionChanged += OnSelectionChanged;
            _items.ContextMenu = new ContextMenu();
            _items.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
            _items.ContextMenuOpening += OnContextMenuOpening;
            _items.PreviewKeyDown += OnKeyDown;
            _items.PreviewMouseLeftButtonDown += (_, args) => _dragStart = args.GetPosition(_items);
            _items.PreviewMouseMove += OnMouseMove;
            _items.DragOver += OnDragOver;
            _items.Drop += OnDrop;
            root.Children.Add(_items);
            _content = root;

            // Also what a window restored with the IDE's layout shows until a designer opens.
            _placeholder = new TextBlock
            {
                Text = NoDesignerText,
                Margin = new Thickness(12),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _placeholder.SetResourceReference(
                TextBlock.ForegroundProperty,
                Microsoft.VisualStudio.PlatformUI.EnvironmentColors.ToolWindowTextBrushKey);
            Content = _placeholder;
        }

        /// <summary>
        /// The designer tab whose tree is shown; <c>null</c> when none is open. Another tab's tree
        /// is cleared, so a tab whose designer is still starting shows that it is loading.
        /// </summary>
        internal void SetOwner(DesignerPane? owner)
        {
            if (ReferenceEquals(owner, _owner))
            {
                return;
            }

            _owner = owner;
            _items.Items.Clear();
            _placeholder.Text = owner is null ? NoDesignerText : LoadingText;
            Content = _placeholder;
        }

        internal void UpdateItems(
            IReadOnlyList<DesignerHierarchyItem> items,
            IReadOnlyList<DesignerWrapContainer> wrapContainers)
        {
            _updating = true;
            try
            {
                Content = _content;
                _wrapContainers = wrapContainers;
                string? selectedId = items.FirstOrDefault(item => item.IsSelected)?.ElementId;
                _items.Items.Clear();
                foreach (DesignerHierarchyItem item in items)
                {
                    var row = new TextBlock
                    {
                        Margin = new Thickness(8 + (item.Depth * 16), 4, 4, 4),
                        FontWeight = item.IsSelected ? FontWeights.SemiBold : FontWeights.Normal,
                        ToolTip = $"{item.DisplayName} ({item.ChildCount} children)",
                        Tag = item
                    };
                    row.Inlines.Add(new Run(item.DisplayName));
                    if (item.Name is not null)
                    {
                        // The x:Name, as Scene Builder shows the fx:id next to the type.
                        row.Inlines.Add(new Run("  " + item.Name) { FontStyle = FontStyles.Italic });
                    }

                    _items.Items.Add(row);
                    if (item.ElementId == selectedId)
                    {
                        _items.SelectedItem = row;
                    }
                }

                if (_items.SelectedItem is not null)
                {
                    _items.ScrollIntoView(_items.SelectedItem);
                }
            }
            finally
            {
                _updating = false;
            }
        }

        private Button ActionButton(string text, string tooltip, string command)
        {
            var button = new Button
            {
                Content = text,
                ToolTip = tooltip,
                Margin = new Thickness(0, 0, 4, 0),
                Padding = new Thickness(8, 3, 8, 3)
            };
            button.Click += (_, _) => _owner?.PostDesignerCommand(command);
            return button;
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_updating && SelectedItem() is DesignerHierarchyItem item)
            {
                _owner?.PostHierarchyCommand("selectElement", item.ElementId);
            }
        }

        /// <summary>
        /// Right-clicking a row selects it alone (ListBoxItem does that on mouse down), unless
        /// the row belongs to a selection of several elements: that selection then stays, so
        /// the menu's commands apply to all of it.
        /// </summary>
        private void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            _rightClickedRow = RowAt(e.OriginalSource as DependencyObject);
            if (_rightClickedRow is not null &&
                DesignerStructureCommands.KeepsSelection(_rightClickedRow, _owner?.LastSelection))
            {
                e.Handled = true;
            }
        }

        /// <summary>
        /// Builds the element menu for the right-clicked row (or the selected one, for the
        /// keyboard): move and delete, and the structure commands (Wrap in, Unwrap, Grid rows
        /// and columns) enabled by <see cref="DesignerStructureCommands.ForRow"/>.
        /// </summary>
        private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            DesignerHierarchyItem? item = _rightClickedRow ?? SelectedItem();
            _rightClickedRow = null;
            ContextMenu menu = _items.ContextMenu;
            menu.Items.Clear();
            if (item is null)
            {
                e.Handled = true;
                return;
            }

            DesignerStructureCommands structure = DesignerStructureCommands.ForRow(item, _owner?.LastSelection, _wrapContainers);
            menu.Items.Add(CommandItem("Move up", "moveUp", item.CanMoveUp));
            menu.Items.Add(CommandItem("Move down", "moveDown", item.CanMoveDown));
            menu.Items.Add(CommandItem("Delete", "delete", item.CanDelete));
            menu.Items.Add(new Separator());

            var wrapIn = new MenuItem { Header = "Wrap in" };
            foreach (DesignerWrapContainer container in structure.WrapContainers)
            {
                var containerItem = new MenuItem { Header = container.DisplayName };
                containerItem.Click += (_, _) => _owner?.PostWrapIn(container.ControlType);
                wrapIn.Items.Add(containerItem);
            }

            wrapIn.IsEnabled = wrapIn.Items.Count > 0;
            menu.Items.Add(wrapIn);
            menu.Items.Add(CommandItem("Unwrap", HostCommands.Unwrap, structure.CanUnwrap));

            var grid = new MenuItem
            {
                Header = "Grid",
                IsEnabled = structure.CanEditGridRows || structure.CanEditGridColumns
            };
            grid.Items.Add(CommandItem("Insert row above", HostCommands.InsertRowAbove, structure.CanEditGridRows));
            grid.Items.Add(CommandItem("Insert row below", HostCommands.InsertRowBelow, structure.CanEditGridRows));
            grid.Items.Add(CommandItem("Insert column before", HostCommands.InsertColumnBefore, structure.CanEditGridColumns));
            grid.Items.Add(CommandItem("Insert column after", HostCommands.InsertColumnAfter, structure.CanEditGridColumns));
            grid.Items.Add(new Separator());
            grid.Items.Add(CommandItem("Delete row", HostCommands.DeleteRow, structure.CanDeleteGridRow));
            grid.Items.Add(CommandItem("Delete column", HostCommands.DeleteColumn, structure.CanDeleteGridColumn));
            menu.Items.Add(grid);
        }

        private MenuItem CommandItem(string header, string command, bool enabled)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => _owner?.PostDesignerCommand(command);
            return item;
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete)
            {
                _owner?.PostDesignerCommand("delete");
                e.Handled = true;
            }
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed ||
                SelectedItem() is not DesignerHierarchyItem item ||
                item.ParentElementId is null)
            {
                return;
            }

            Point current = e.GetPosition(_items);
            if (Math.Abs(current.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            DragDrop.DoDragDrop(
                _items,
                new DataObject(DragFormat, item.ElementId),
                DragDropEffects.Move);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = DropTarget(e) is null ? DragDropEffects.None
                : e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move
                : ToolboxControlType(e) is not null ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        /// <summary>
        /// Moves a dragged row onto the target row, or inserts a dragged toolbox item into it
        /// (into the nearest container around it, as a double-click inserts into the selection).
        /// </summary>
        private void OnDrop(object sender, DragEventArgs e)
        {
            if (DropTarget(e) is DesignerHierarchyItem target)
            {
                if (e.Data.GetData(DragFormat) is string sourceId)
                {
                    if (sourceId != target.ElementId)
                    {
                        _owner?.PostHierarchyCommand("reparentElement", sourceId, target.ElementId);
                    }
                }
                else if (ToolboxControlType(e) is string controlType)
                {
                    _owner?.PostHierarchyCommand("selectElement", target.ElementId);
                    _owner?.PostInsertControl(controlType);
                }
            }

            e.Handled = true;
        }

        private static string? ToolboxControlType(DragEventArgs e) =>
            e.Data is IComDataObject data && DesignerToolboxPayload.TryRead(data, out string? controlType)
                ? controlType
                : null;

        private static DesignerHierarchyItem? DropTarget(DragEventArgs e) =>
            RowAt(e.OriginalSource as DependencyObject);

        /// <summary>The row that contains a visual, such as the source of a mouse event.</summary>
        private static DesignerHierarchyItem? RowAt(DependencyObject? source)
        {
            DependencyObject? current = source;
            while (current is not null && current is not ListBoxItem)
            {
                current = VisualTreeHelper.GetParent(current);
            }

            return current is ListBoxItem container &&
                container.Content is TextBlock text
                ? text.Tag as DesignerHierarchyItem
                : null;
        }

        private DesignerHierarchyItem? SelectedItem() =>
            (_items.SelectedItem as TextBlock)?.Tag as DesignerHierarchyItem;
    }
}
