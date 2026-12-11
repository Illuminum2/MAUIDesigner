using System.Diagnostics;
using System.Text.RegularExpressions;
using MauiDesigner.App.Catalog;
using MauiDesigner.App.Controls;
using MauiDesigner.App.Rendering;
using MauiDesigner.App.Common;
using MauiDesigner.App.Viewport;
using MauiDesigner.App.Workspace;
using MauiDesigner.Core.Documents;
using MauiDesigner.Core.Geometry;
using MauiDesigner.Core.Xaml;

namespace MauiDesigner.App.Panes;

/// <summary>
/// The design surface: the rendered document on a zoomable, pannable canvas with device
/// sizes, grid, snapping and rulers, and marquee selection. Below it, as in Scene Builder,
/// the path from the root to the selection; click a step to select it.
/// </summary>
public partial class CanvasPane : ContentView
{
    private readonly List<SelectionCrumb> _crumbs = [];
    private readonly IControlCatalog _catalog;
    private readonly DesignerWorkspace _workspace;
    private readonly ControlMaterializer _materializer;
    private readonly DesignerViewportState _viewport;
    private readonly DesignerStatus _status;
    // Fit until the user zooms or pans by hand; the canvas then stays where they put it.
    private bool _fitsViewport = true;

    public CanvasPane(
        IControlCatalog catalog,
        DesignerWorkspace workspace,
        ControlMaterializer materializer,
        DesignerViewportState viewport,
        DesignerStatus status)
    {
        InitializeComponent();
        _catalog = catalog;
        _workspace = workspace;
        _materializer = materializer;
        _viewport = viewport;
        _status = status;
        GridOverlay.Drawable = new CanvasGridDrawable(viewport);
        RulerOverlay.Drawable = new CanvasRulerDrawable(viewport);
        DevicePicker.ItemDisplayBinding = new Binding(nameof(DevicePreset.Name));
        DevicePicker.ItemsSource = _viewport.Devices.ToList();
        DevicePicker.SelectedItem = _viewport.SelectedDevice;
#if MACCATALYST
        DeviceMenuButton.HandlerChanged += (_, _) => UpdateDeviceMenu();
        UpdateDeviceMenu();
#endif
        GridSizeStepper.Value = _viewport.GridSize;
        _materializer.AttachCanvas(TransformHost, InteractionOverlay, SelectionHandleLayer);
        UpdateViewportVisuals();
    }

    /// <summary>
    /// Raised when a control from the IDE's toolbox is dropped on the canvas, with its
    /// position in design coordinates.
    /// </summary>
    public event EventHandler<(string? ControlType, LayoutPlacement Placement)>? ToolboxItemDropped;

    /// <summary>Whether the toolbar and the selection path are shown, or only the canvas.</summary>
    public bool IsChromeVisible
    {
        get => Toolbar.IsVisible;
        set
        {
            Toolbar.IsVisible = value;
            SelectionBar.IsVisible = value;
            PaneLayout.RowDefinitions[0].Height = value ? new GridLength(44) : new GridLength(0);
            PaneLayout.RowDefinitions[2].Height = value ? new GridLength(28) : new GridLength(0);
        }
    }

    /// <summary>Renders the current document.</summary>
    public void Render()
    {
        var stopwatch = Stopwatch.StartNew();
        View content = _materializer.Materialize(_workspace.Session.Current);
        DesignerPerformance.Report("canvas-materialize", stopwatch.Elapsed, 25);
        stopwatch.Restart();
        try
        {
            DesignHost.Content = content;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            // Attaching creates the platform views. A control whose handler fails here (and
            // was not caught by DesignerHandlerProbe) must not end the process. The reason
            // goes to the status bar: the canvas shows only XAML load errors.
            DesignHost.Content = null;
            _status.Error($"The canvas could not be rendered: {exception.Message}");
        }

        DesignerPerformance.Report("canvas-attach", stopwatch.Elapsed, 25);
    }

    /// <summary>
    /// Covers the canvas with the reason the document's XAML could not be loaded, so that a
    /// designer embedded without its status bar (an IDE tab on Windows) shows it too. The
    /// next successful load hides it (<see cref="HideLoadError"/>).
    /// </summary>
    public void ShowLoadError(XamlDiagnostic diagnostic)
    {
        // XmlException messages end with "Line 7, position 10.", which the badge shows.
        LoadErrorMessage.Text = diagnostic.Line is null
            ? diagnostic.Message
            : XmlPositionSuffix().Replace(diagnostic.Message, string.Empty);
        LoadErrorLocation.Text = diagnostic.Line is int line
            ? diagnostic.Column is int column ? $"Line {line}, column {column}" : $"Line {line}"
            : string.Empty;
        LoadErrorLocationBadge.IsVisible = diagnostic.Line is not null;
        LoadErrorPanel.IsVisible = true;
    }

    public void HideLoadError() => LoadErrorPanel.IsVisible = false;

    public bool IsShowingLoadError => LoadErrorPanel.IsVisible;

    [GeneratedRegex(@"\s*Line \d+, position \d+\.\s*$")]
    private static partial Regex XmlPositionSuffix();

    /// <summary>Centres the canvas on an element and refreshes its selection chrome.</summary>
    public void FocusElement(ElementId elementId)
    {
        if (_workspace.Session.Current.Find(elementId)?.Bounds is { } bounds)
        {
            _fitsViewport = false;
            _viewport.CenterOn(
                bounds.X + bounds.Width / 2,
                bounds.Y + bounds.Height / 2,
                CanvasViewport.Width,
                CanvasViewport.Height);
            UpdateViewportVisuals();
        }

        _materializer.UpdateInteraction();
    }

    /// <summary>Shows the path from the document root to the selected element.</summary>
    /// <summary>
    /// Shows the path from the page to the selected element. Crumbs are reused: selecting
    /// rebuilds only the part of the path that changed (often just its tail).
    /// </summary>
    public void RefreshSelectionPath()
    {
        var stopwatch = Stopwatch.StartNew();
        var path = new List<(ElementId? Id, string Text)>();
        if (_workspace.SelectionCount != 1)
        {
            path.Add((null, $"{_workspace.SelectionCount} controls selected"));
        }
        else
        {
            DesignerDocument document = _workspace.Session.Current;
            for (DesignerNode? node = document.Find(_workspace.SelectedId); node is not null; node = document.FindParent(node.Id))
            {
                path.Insert(0, (node.Id, CrumbText(node)));
            }
        }

        int kept = 0;
        while (kept < path.Count && kept < _crumbs.Count &&
               _crumbs[kept].ElementId == path[kept].Id && _crumbs[kept].Text == path[kept].Text)
        {
            kept++;
        }

        // Crumbs and separators alternate: crumb i is child 2i.
        int keptChildren = Math.Max(0, kept * 2 - 1);
        while (Breadcrumbs.Count > keptChildren)
        {
            Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
        }

        _crumbs.RemoveRange(kept, _crumbs.Count - kept);
        for (int index = kept; index < path.Count; index++)
        {
            if (index > 0)
            {
                Breadcrumbs.Add(new Label
                {
                    Text = "›",
                    FontSize = 12,
                    VerticalTextAlignment = TextAlignment.Center,
                    TextColor = DesignerPalette.Get("TextMuted")
                });
            }

            var crumb = new SelectionCrumb(path[index].Id, path[index].Text, OnCrumbTapped);
            _crumbs.Add(crumb);
            Breadcrumbs.Add(crumb);
        }

        for (int index = 0; index < _crumbs.Count; index++)
        {
            _crumbs[index].IsCurrent = index == _crumbs.Count - 1;
        }

        stopwatch.Stop();
        DesignerPerformance.Report("selection-path", stopwatch.Elapsed, 2);
    }

    private string CrumbText(DesignerNode node)
    {
        string name = _catalog.TryGet(node.ControlType, out ControlDescriptor? descriptor) && descriptor is not null
            ? descriptor.DisplayName
            : node.ControlType.XamlName;
        return node.Properties.TryGetValue("x:Name", out DesignerValue? xName) ? $"{name} {xName.Text}" : name;
    }

    private void OnCrumbTapped(ElementId id)
    {
        _workspace.Select(id);
        FocusElement(id);
    }

    /// <summary>Redraws the selection, drop-target and drag chrome over the rendered controls.</summary>
    public void RefreshSelectionChrome() => _materializer.UpdateInteraction();

    public void ZoomIn()
    {
        _fitsViewport = false;
        ZoomAtCenter(_viewport.Zoom + 0.1);
    }

    public void ZoomOut()
    {
        _fitsViewport = false;
        ZoomAtCenter(_viewport.Zoom - 0.1);
    }

    /// <summary>Fits the design into the canvas, and keeps it fitted as the canvas resizes until the user zooms or pans.</summary>
    public void ZoomToFit()
    {
        _fitsViewport = true;
        _viewport.Fit(CanvasViewport.Width, CanvasViewport.Height);
        UpdateViewportVisuals();
    }

    public void ResetZoom()
    {
        _fitsViewport = false;
        _viewport.Reset(CanvasViewport.Width, CanvasViewport.Height);
        UpdateViewportVisuals();
    }

    public void ToggleGrid()
    {
        _viewport.ToggleGrid();
        UpdateViewportVisuals();
    }

    public void ToggleSnap()
    {
        _viewport.ToggleSnap();
        UpdateViewportVisuals();
    }

    public void ToggleRulers()
    {
        _viewport.ToggleRulers();
        UpdateViewportVisuals();
    }

    public void ToggleLayoutGuides()
    {
        _viewport.ToggleLayoutGuides();
        UpdateViewportVisuals();
    }

    private void OnZoomOutClicked(object? sender, EventArgs e) => ZoomOut();

    private void OnZoomInClicked(object? sender, EventArgs e) => ZoomIn();

    private void OnZoomFitClicked(object? sender, EventArgs e) => ZoomToFit();

    private void OnZoomResetClicked(object? sender, EventArgs e) => ResetZoom();

    private void OnGridClicked(object? sender, EventArgs e) => ToggleGrid();

    private void OnSnapClicked(object? sender, EventArgs e) => ToggleSnap();

    private void OnRulersClicked(object? sender, EventArgs e) => ToggleRulers();

    private void OnGuidesClicked(object? sender, EventArgs e) => ToggleLayoutGuides();

    private void OnHoverChanged(object? sender, CanvasHoverEventArgs e) =>
        _materializer.SetHoveredElement(e.ElementId is string id ? new ElementId(id) : null);

    private void OnDeviceChanged(object? sender, EventArgs e)
    {
        if (DevicePicker.SelectedItem is DevicePreset device)
        {
            _viewport.SelectDevice(device);
#if MACCATALYST
            UpdateDeviceMenu();
#endif
            ZoomToFit();
        }
    }

#if MACCATALYST
    private void UpdateDeviceMenu()
    {
        IReadOnlyList<DevicePreset> devices = _viewport.Devices;
        DeviceMenuButton.Text = $"{_viewport.SelectedDevice.Name}  ▾";
        MacPopUpMenu.Attach(
            DeviceMenuButton,
            devices.Select(device => device.Name).ToList(),
            devices.ToList().IndexOf(_viewport.SelectedDevice),
            index => DevicePicker.SelectedItem = devices[index]);
    }
#endif

    private void OnGridSizeChanged(object? sender, ValueChangedEventArgs e)
    {
        _viewport.SetGridSize((int)e.NewValue);
        UpdateViewportVisuals();
    }

    private void OnPanRequested(object? sender, CanvasPanEventArgs e)
    {
        _fitsViewport = false;
        _viewport.PanBy(e.DeltaX, e.DeltaY);
        UpdateViewportVisuals();
    }

    private void OnZoomRequested(object? sender, CanvasZoomEventArgs e)
    {
        _fitsViewport = false;
        double factor = e.Factor ?? (e.WheelDelta > 0 ? 1.1 : 0.9);
        _viewport.ZoomAt(_viewport.Zoom * factor, e.X, e.Y);
        UpdateViewportVisuals();
    }

    private void OnMarqueeRequested(object? sender, CanvasMarqueeEventArgs e)
    {
        RectD marquee = CanvasGeometry.RectFromCorners(
            new PointD(e.StartX, e.StartY),
            new PointD(e.CurrentX, e.CurrentY));
        MarqueeSelection.TranslationX = marquee.X;
        MarqueeSelection.TranslationY = marquee.Y;
        MarqueeSelection.WidthRequest = Math.Max(1, marquee.Width);
        MarqueeSelection.HeightRequest = Math.Max(1, marquee.Height);
        MarqueeSelection.IsVisible = e.StatusType is GestureStatus.Started or GestureStatus.Running;

        if (e.StatusType != GestureStatus.Completed)
        {
            return;
        }

        if (!CanvasGeometry.IsMarqueeDrag(marquee))
        {
            if (!e.Additive)
            {
                _workspace.Select(_workspace.Session.Current.Root.Id);
            }

            return;
        }

        RectD windowBounds = CanvasGeometry.RectFromCorners(
            new PointD(e.WindowStartX, e.WindowStartY),
            new PointD(e.WindowCurrentX, e.WindowCurrentY));
        _workspace.SetSelection(_materializer.FindElementsInside(windowBounds), e.Additive);
    }

    private void OnViewportSizeChanged(object? sender, EventArgs e)
    {
        if (_fitsViewport && CanvasViewport.Width > 0 && CanvasViewport.Height > 0)
        {
            ZoomToFit();
        }
    }

    private void OnToolboxDropRequested(object? sender, CanvasToolboxDropEventArgs e) =>
        ToolboxItemDropped?.Invoke(
            this,
            (e.ControlType, new LayoutPlacement(Bounds: DropBounds(
                _viewport.Transform.ViewportToDesign(new PointD(e.X, e.Y))))));

    private static RectD DropBounds(PointD design) =>
        new(Math.Max(0, design.X), Math.Max(0, design.Y), 0, 0);

    private void OnToolboxDropFailed(object? sender, CanvasToolboxDropFailedEventArgs e) =>
        _status.ReportCommandFailure("insertControl", $"The Toolbox item could not be dropped: {e.Message}");

    private void ZoomAtCenter(double zoom)
    {
        _viewport.ZoomAt(zoom, CanvasViewport.Width / 2, CanvasViewport.Height / 2);
        UpdateViewportVisuals();
    }

    private void UpdateViewportVisuals()
    {
        TransformHost.WidthRequest = _viewport.DesignWidth;
        TransformHost.HeightRequest = _viewport.DesignHeight;
        TransformHost.Scale = _viewport.Zoom;
        TransformHost.TranslationX = _viewport.PanX;
        TransformHost.TranslationY = _viewport.PanY;
        DesignFrame.WidthRequest = _viewport.DesignWidth;
        DesignFrame.HeightRequest = _viewport.DesignHeight;
        ZoomLabel.Text = $"{Math.Round(_viewport.Zoom * 100)}%";
        UpdateToggleButton(GridButton, _viewport.ShowGrid);
        UpdateToggleButton(SnapButton, _viewport.SnapToGrid);
        UpdateToggleButton(RulersButton, _viewport.ShowRulers);
        UpdateToggleButton(GuidesButton, _viewport.ShowLayoutGuides);
        GridSizeLabel.Text = _viewport.GridSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + " px";
        GridOverlay.Invalidate();
        RulerOverlay.Invalidate();
        _materializer.RefreshViewport();
    }

    // Active toggles are tinted with the accent; inactive ones stay flat like the other buttons.
    private static void UpdateToggleButton(Button button, bool active)
    {
        button.BackgroundColor = active ? DesignerPalette.Get("AccentSoft") : Colors.Transparent;
        button.TextColor = DesignerPalette.Get(active ? "PrimaryPressed" : "TextPrimary");
        button.BorderColor = active ? DesignerPalette.Get("AccentBorder") : Colors.Transparent;
    }

    /// <summary>One element of the selection path; all but the current one select their element when tapped.</summary>
    private sealed class SelectionCrumb : Label
    {
        private bool? _isCurrent;

        public SelectionCrumb(ElementId? elementId, string text, Action<ElementId> select)
        {
            ElementId = elementId;
            Text = text;
            FontSize = 11;
            VerticalTextAlignment = TextAlignment.Center;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (ElementId is ElementId id && _isCurrent == false)
                {
                    select(id);
                }
            };
            GestureRecognizers.Add(tap);
        }

        public ElementId? ElementId { get; }

        public bool IsCurrent
        {
            set
            {
                if (_isCurrent == value)
                {
                    return;
                }

                _isCurrent = value;
                FontAttributes = value ? FontAttributes.Bold : FontAttributes.None;
                TextColor = DesignerPalette.Get(value ? "TextPrimary" : "Primary");
            }
        }
    }
}
