using MauiDesigner.Core.Geometry;

namespace MauiDesigner.App.Viewport;

public sealed class DesignerViewportState
{
    public const double MinimumZoom = CanvasTransform.MinimumZoom;
    public const double MaximumZoom = CanvasTransform.MaximumZoom;

    public IReadOnlyList<DevicePreset> Devices { get; } =
    [
        new("phone", "Phone 390 x 844", 390, 844),
        new("phone-small", "Small phone 360 x 640", 360, 640),
        new("tablet", "Tablet 768 x 1024", 768, 1024),
        new("desktop", "Desktop 1280 x 800", 1280, 800),
        new("custom", "Desktop 1024 x 720", 1024, 720)
    ];

    public CanvasTransform Transform { get; private set; } = CanvasTransform.Identity;

    public double Zoom => Transform.Zoom;

    public double PanX => Transform.PanX;

    public double PanY => Transform.PanY;

    public double DesignWidth { get; private set; } = 1024;

    public double DesignHeight { get; private set; } = 720;

    public int GridSize { get; private set; } = 8;

    public bool ShowGrid { get; private set; }

    public bool ShowRulers { get; private set; } = true;

    public bool SnapToGrid { get; private set; } = true;

    /// <summary>Whether layout containers are outlined on the canvas (Scene Builder's layout guides).</summary>
    public bool ShowLayoutGuides { get; private set; } = true;

    public DevicePreset SelectedDevice { get; private set; }

    public DesignerViewportState()
    {
        SelectedDevice = Devices[^1];
    }

    public void SelectDevice(DevicePreset device)
    {
        ArgumentNullException.ThrowIfNull(device);
        SelectedDevice = device;
        DesignWidth = device.Width;
        DesignHeight = device.Height;
    }

    public void PanBy(double deltaX, double deltaY) =>
        Transform = Transform.PanBy(deltaX, deltaY);

    public void ZoomAt(double requestedZoom, double focalX, double focalY) =>
        Transform = Transform.ZoomAt(requestedZoom, new PointD(focalX, focalY));

    public void Fit(double viewportWidth, double viewportHeight, double margin = 64)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            return;
        }

        double availableWidth = Math.Max(1, viewportWidth - margin);
        double availableHeight = Math.Max(1, viewportHeight - margin);
        double zoom = Math.Round(
            Math.Clamp(
                Math.Min(availableWidth / DesignWidth, availableHeight / DesignHeight),
                MinimumZoom,
                MaximumZoom),
            2);
        Center(zoom, viewportWidth, viewportHeight);
    }

    public void Reset(double viewportWidth, double viewportHeight)
    {
        Center(1, viewportWidth, viewportHeight);
    }

    public void CenterOn(
        double designX,
        double designY,
        double viewportWidth,
        double viewportHeight)
    {
        Transform = Transform with
        {
            PanX = viewportWidth / 2 - designX * Zoom,
            PanY = viewportHeight / 2 - designY * Zoom
        };
    }

    public double Snap(double value) => CanvasGeometry.Snap(value, GridSize, SnapToGrid);

    public void SetGridSize(int gridSize) =>
        GridSize = Math.Clamp(gridSize, 2, 200);

    public void ToggleGrid() => ShowGrid = !ShowGrid;

    public void ToggleRulers() => ShowRulers = !ShowRulers;

    public void ToggleSnap() => SnapToGrid = !SnapToGrid;

    public void ToggleLayoutGuides() => ShowLayoutGuides = !ShowLayoutGuides;

    private void Center(double zoom, double viewportWidth, double viewportHeight) =>
        Transform = new CanvasTransform(
            zoom,
            (viewportWidth - DesignWidth * zoom) / 2,
            (viewportHeight - DesignHeight * zoom) / 2);
}

public sealed record DevicePreset(
    string Id,
    string Name,
    double Width,
    double Height);
