namespace MauiDesigner.App.Controls;

/// <summary>
/// A titled section whose header collapses its body, like a Scene Builder titled pane.
/// Inside a <see cref="PaneStack"/>, expanded sections share the stack's height.
/// </summary>
[ContentProperty(nameof(Body))]
public sealed class PaneSection : ContentView
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title),
        typeof(string),
        typeof(PaneSection),
        string.Empty,
        propertyChanged: (bindable, _, value) => ((PaneSection)bindable)._title.Text = ((string)value).ToUpperInvariant());

    public static readonly BindableProperty IsExpandedProperty = BindableProperty.Create(
        nameof(IsExpanded),
        typeof(bool),
        typeof(PaneSection),
        true,
        propertyChanged: (bindable, _, _) => ((PaneSection)bindable).OnExpandedChanged());

    public static readonly BindableProperty BodyProperty = BindableProperty.Create(
        nameof(Body),
        typeof(View),
        typeof(PaneSection),
        propertyChanged: (bindable, _, value) => ((PaneSection)bindable)._body.Content = (View?)value);

    public static readonly BindableProperty AccessoryProperty = BindableProperty.Create(
        nameof(Accessory),
        typeof(View),
        typeof(PaneSection),
        propertyChanged: (bindable, _, value) => ((PaneSection)bindable)._accessory.Content = (View?)value);

    private readonly Label _chevron;
    private readonly Label _title;
    private readonly ContentView _accessory = new() { VerticalOptions = LayoutOptions.Center };
    private readonly ContentView _body = new();

    public PaneSection()
    {
        _chevron = new Label
        {
            Text = "▾",
            FontSize = 11,
            WidthRequest = 14,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources["TextSecondary"]
        };
        _title = new Label
        {
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            CharacterSpacing = 0.8,
            VerticalTextAlignment = TextAlignment.Center,
            TextColor = (Color)Application.Current!.Resources["TextSecondary"]
        };
        var headerContent = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 4
        };
        headerContent.Add(_chevron, 0);
        headerContent.Add(_title, 1);
        headerContent.Add(_accessory, 2);
        var header = new Border
        {
            HeightRequest = 30,
            Padding = new Thickness(10, 0),
            BackgroundColor = (Color)Application.Current!.Resources["SurfaceMuted"],
            Stroke = (Color)Application.Current!.Resources["Border"],
            StrokeThickness = 1,
            Content = headerContent
        };
        SemanticProperties.SetHeadingLevel(header, SemanticHeadingLevel.Level2);
        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) => IsExpanded = !IsExpanded;
        header.GestureRecognizers.Add(toggle);

        var layout = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star)
            }
        };
        layout.Add(header, 0, 0);
        layout.Add(_body, 0, 1);
        Content = layout;
    }

    public event EventHandler? ExpandedChanged;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    /// <summary>A small view at the end of the header, such as a count or a button.</summary>
    public View? Accessory
    {
        get => (View?)GetValue(AccessoryProperty);
        set => SetValue(AccessoryProperty, value);
    }

    private void OnExpandedChanged()
    {
        _chevron.Text = IsExpanded ? "▾" : "▸";
        _body.IsVisible = IsExpanded;
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
    }
}
