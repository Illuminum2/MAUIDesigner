using MauiDesigner.App.Catalog;

namespace MauiDesigner.App.PropertyEditing;

public sealed class PropertyEditorRegistry
{
    /// <summary>The opacity of an editor that shows a default because the XAML does not set the property.</summary>
    public const double UnsetOpacity = 0.5;

    private readonly List<IPropertyEditor> _editors =
    [
        new BooleanPropertyEditor(),
        new SegmentedPropertyEditor(),
        new EnumPropertyEditor(),
        new BoxValuePropertyEditor(),
        new GridDefinitionsPropertyEditor(),
        new GridLengthPropertyEditor(),
        new ColorPropertyEditor(),
        new NumericPropertyEditor(),
        new TextPropertyEditor()
    ];

    public void Register(IPropertyEditor editor, bool first = true)
    {
        ArgumentNullException.ThrowIfNull(editor);
        if (first)
        {
            _editors.Insert(0, editor);
        }
        else
        {
            _editors.Add(editor);
        }
    }

    public bool TryCreate(PropertyEditorContext context, out View? editor)
    {
        IPropertyEditor? factory = _editors.FirstOrDefault(candidate => candidate.CanEdit(context.Property));
        editor = factory?.Create(context);
        return editor is not null;
    }

    private sealed class BooleanPropertyEditor : IPropertyEditor
    {
        public bool CanEdit(PropertyDescriptor property) => EditorStyle.ValueType(property) == typeof(bool);

        public View Create(PropertyEditorContext context)
        {
            var editor = new CheckBox
            {
                AutomationId = AutomationId(context),
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Center,
                WidthRequest = EditorStyle.RowHeight,
                HeightRequest = EditorStyle.RowHeight,
                MinimumWidthRequest = 0,
                MinimumHeightRequest = 0,
                IsChecked = bool.TryParse(context.DisplayValue, out bool value) && value,
                Opacity = Opacity(context)
            };
            SemanticProperties.SetDescription(editor, context.Property.Name);
            editor.CheckedChanged += (_, args) => context.Commit(args.Value ? "True" : "False");
            return editor;
        }
    }

    private sealed class EnumPropertyEditor : IPropertyEditor
    {
        public bool CanEdit(PropertyDescriptor property) =>
            (Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType).IsEnum;

        public View Create(PropertyEditorContext context)
        {
            Type enumType = Nullable.GetUnderlyingType(context.Property.ValueType) ?? context.Property.ValueType;
            string[] names = Enum.GetNames(enumType);
            var editor = new Picker
            {
                AutomationId = AutomationId(context),
                FontSize = EditorStyle.FontSize,
                HeightRequest = EditorStyle.RowHeight,
                MinimumHeightRequest = EditorStyle.RowHeight,
                ItemsSource = names,
                Opacity = Opacity(context)
            };
            // An unknown value selects nothing rather than the first name.
            editor.SelectedIndex = Array.FindIndex(
                names,
                name => string.Equals(name, context.DisplayValue?.Trim(), StringComparison.OrdinalIgnoreCase));
            editor.SelectedIndexChanged += (_, _) =>
            {
                if (editor.SelectedItem is string value)
                {
                    context.Commit(value);
                }
            };
            return editor;
        }
    }

    private sealed class GridLengthPropertyEditor : IPropertyEditor
    {
        public bool CanEdit(PropertyDescriptor property) =>
            (Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType) == typeof(GridLength);

        public View Create(PropertyEditorContext context) =>
            new TextValueEditor(context, "Auto, *, 2*, or pixels", Keyboard.Default);
    }

    private sealed class NumericPropertyEditor : IPropertyEditor
    {
        private static readonly HashSet<Type> NumericTypes =
        [
            typeof(byte), typeof(sbyte), typeof(short), typeof(ushort),
            typeof(int), typeof(uint), typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal)
        ];

        public bool CanEdit(PropertyDescriptor property) =>
            NumericTypes.Contains(Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType);

        public View Create(PropertyEditorContext context) =>
            new TextValueEditor(context, context.Property.ValueType.Name, Keyboard.Numeric);
    }

    private sealed class TextPropertyEditor : IPropertyEditor
    {
        public bool CanEdit(PropertyDescriptor property)
        {
            Type type = Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType;
            return type == typeof(string) ||
                System.ComponentModel.TypeDescriptor.GetConverter(type).CanConvertFrom(typeof(string));
        }

        public View Create(PropertyEditorContext context) =>
            new TextValueEditor(context, context.Property.ValueType == typeof(string) ? string.Empty : context.Property.ValueType.Name, Keyboard.Default);
    }

    // An unset property shows its default as the (dimmed) placeholder, so typing replaces it.
    // Clearing a set value removes the attribute.
    private sealed class TextValueEditor : Entry, IPropertyValueView
    {
        private readonly PropertyEditorContext _context;
        private readonly string _placeholder;

        // The XAML text the field shows. The inspector keeps the field after a commit, so the
        // committed text is what it shows from then on.
        private string _shown = string.Empty;

        public TextValueEditor(PropertyEditorContext context, string placeholder, Keyboard keyboard)
        {
            _context = context;
            _placeholder = placeholder;
            EditorStyle.Compact(this, AutomationId(context), keyboard);
            ShowValue(context.Value);
            Completed += (_, _) => Commit();
            Unfocused += (_, _) => Commit();
        }

        public void ShowValue(string? value)
        {
            _shown = value ?? string.Empty;
            Text = _shown;
            Placeholder = value is null ? _context.DefaultValue ?? _placeholder : _placeholder;
        }

        private void Commit()
        {
            if ((Text ?? string.Empty) != _shown)
            {
                _shown = Text ?? string.Empty;
                _context.Commit(string.IsNullOrWhiteSpace(_shown) ? null : _shown);
            }
        }
    }

    private static string AutomationId(PropertyEditorContext context) => EditorStyle.AutomationId(context);

    private static double Opacity(PropertyEditorContext context) => EditorStyle.Opacity(context);
}
