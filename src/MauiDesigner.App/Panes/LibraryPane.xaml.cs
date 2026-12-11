using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The control library: controls by category, searchable. Click a control to add it to
/// the selected container, or drag it onto the canvas.
/// </summary>
public partial class LibraryPane : ContentView
{
    private readonly IControlCatalog _catalog;
    private readonly DesignerPackageRuntime _packageRuntime;
    private readonly DesignerWorkspace _workspace;
    private readonly ControlMaterializer _materializer;
    private readonly DesignerStatus _status;
    private readonly HashSet<string> _collapsedCategories = new(StringComparer.Ordinal);

    public LibraryPane(
        IControlCatalog catalog,
        DesignerPackageRuntime packageRuntime,
        DesignerWorkspace workspace,
        ControlMaterializer materializer,
        DesignerStatus status)
    {
        InitializeComponent();
        _catalog = catalog;
        _packageRuntime = packageRuntime;
        _workspace = workspace;
        _materializer = materializer;
        _status = status;
        _catalog.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(Rebuild);
        _packageRuntime.ProjectChanged += (_, _) => MainThread.BeginInvokeOnMainThread(Rebuild);
        Rebuild();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        string search = Search.Text?.Trim() ?? string.Empty;
        bool searching = search.Length > 0;
        IEnumerable<ControlDescriptor> matches = _catalog.Controls.Where(_packageRuntime.OffersInToolbox);
        if (searching)
        {
            matches = matches.Where(descriptor =>
                descriptor.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                descriptor.RuntimeType.FullName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);
        }

        ItemsHost.Clear();
        foreach (IGrouping<string, ControlDescriptor> category in matches
                     .GroupBy(ControlToolboxCategory.For)
                     .OrderBy(group => ControlToolboxCategory.Order(group.Key))
                     .ThenBy(group => group.Key, StringComparer.Ordinal))
        {
            // Search results are always shown, whether or not their category is collapsed.
            bool expanded = searching || !_collapsedCategories.Contains(category.Key);
            ItemsHost.Add(CreateCategoryHeader(category.Key, category.Count(), expanded));
            if (!expanded)
            {
                continue;
            }

            foreach (ControlDescriptor descriptor in category.OrderBy(d => d.DisplayName, StringComparer.Ordinal))
            {
                ItemsHost.Add(CreateItem(descriptor));
            }
        }
    }

    private View CreateCategoryHeader(string category, int count, bool expanded)
    {
        var header = new Grid
        {
            AutomationId = $"library-category-{category}",
            Padding = new Thickness(4, 10, 4, 4),
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(14)),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            }
        };
        Color accent = DesignerPalette.Get("TextSecondary");
        header.Add(new Label { Text = expanded ? "▾" : "▸", FontSize = 10, TextColor = accent }, 0);
        header.Add(new Label
        {
            Text = category.ToUpperInvariant(),
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            TextColor = accent
        }, 1);
        header.Add(new Label
        {
            Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            FontSize = 10,
            TextColor = (Color)Application.Current!.Resources["TextMuted"]
        }, 2);
        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) =>
        {
            if (!_collapsedCategories.Add(category))
            {
                _collapsedCategories.Remove(category);
            }

            Rebuild();
        };
        header.GestureRecognizers.Add(toggle);
        return header;
    }

    private ToolboxItemView CreateItem(ControlDescriptor descriptor)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(new GridLength(26)),
                new ColumnDefinition(GridLength.Star)
            }
        };
        row.Add(new ControlIconView(descriptor.RuntimeType.Name) { VerticalOptions = LayoutOptions.Center }, 0);
        row.Add(new Label
        {
            Text = descriptor.DisplayName,
            FontSize = 12,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources["TextPrimary"]
        }, 1);
        var item = new ToolboxItemView
        {
            AutomationId = descriptor.AutomationId,
            Descriptor = descriptor,
            HeightRequest = 30,
            Padding = new Thickness(8, 0),
            BackgroundColor = Colors.Transparent,
            StrokeThickness = 0,
            Content = row
        };
        SemanticProperties.SetDescription(item, $"Add {descriptor.DisplayName}");
        item.ItemDragUpdated += OnItemDragUpdated;
        item.ItemTapped += OnItemTapped;
        return item;
    }

    private void OnItemTapped(object? sender, EventArgs e)
    {
        if (sender is ToolboxItemView { Descriptor: ControlDescriptor descriptor })
        {
            try
            {
                _workspace.Add(descriptor);
            }
            catch (InvalidOperationException exception)
            {
                _status.ReportCommandFailure("insertControl", $"{descriptor.DisplayName} could not be added: {exception.Message}");
            }
        }
    }

    private void OnItemDragUpdated(object? sender, ToolboxDragEventArgs e)
    {
        if (sender is not ToolboxItemView { Descriptor: ControlDescriptor descriptor } source)
        {
            return;
        }

        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _status.Info($"Dragging {descriptor.DisplayName}");
                _materializer.BeginManualDrag(source, movingId: null);
                break;
            case GestureStatus.Running:
                ElementId? targetId = _materializer.UpdateManualDrag(e.TotalX, e.TotalY);
                _status.Info(targetId is null
                    ? $"No valid drop target for {descriptor.DisplayName}"
                    : $"Drop {descriptor.DisplayName} into {targetId.Value.Value}");
                break;
            case GestureStatus.Completed:
                _materializer.CompleteManualToolboxDrag(descriptor);
                _status.Info(string.Empty);
                break;
            case GestureStatus.Canceled:
                _materializer.CancelManualDrag();
                _status.Info(string.Empty);
                break;
        }
    }
}
