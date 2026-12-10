using System.Collections.Immutable;
using System.Globalization;
using MauiDesigner.App.Catalog;
using MauiDesigner.Core.Documents;

namespace MauiDesigner.App.PropertyEditing;

public static class PropertyInspectorDescriptorSource
{
    public const string NameProperty = "x:Name";

    // Every element can be named, so the inspector always offers x:Name.
    private static readonly PropertyDescriptor Name = new(
        NameProperty,
        typeof(string),
        IsBindable: false,
        IsContent: false,
        IsAttached: false,
        IsReadOnly: false);

    private static readonly ImmutableArray<PropertyDescriptor> GridPlacementProperties =
    [
        AttachedInteger("Grid.Row"),
        AttachedInteger("Grid.Column"),
        AttachedInteger("Grid.RowSpan"),
        AttachedInteger("Grid.ColumnSpan")
    ];

    public static IReadOnlyList<PropertyDescriptor> Compose(
        ControlDescriptor descriptor,
        DesignerNode node,
        DesignerNode? parent)
    {
        var properties = descriptor.Properties.ToList();
        var names = properties.Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (names.Add(NameProperty))
        {
            properties.Add(Name);
        }

        if (parent?.ControlType.XamlName == nameof(Grid))
        {
            foreach (PropertyDescriptor property in GridPlacementProperties)
            {
                if (names.Add(property.Name))
                {
                    properties.Add(property);
                }
            }
        }

        foreach (string name in node.Properties.Keys.OrderBy(name => name, StringComparer.Ordinal))
        {
            if (names.Add(name))
            {
                properties.Add(new PropertyDescriptor(
                    name,
                    typeof(string),
                    IsBindable: false,
                    IsContent: false,
                    IsAttached: name.Contains('.', StringComparison.Ordinal),
                    IsReadOnly: false));
            }
        }

        return properties;
    }

    public static string? DefaultValue(string propertyName) =>
        propertyName switch
        {
            "Grid.Row" or "Grid.Column" => "0",
            "Grid.RowSpan" or "Grid.ColumnSpan" => "1",
            _ => null
        };

    public static bool TryNormalize(
        PropertyDescriptor property,
        string? value,
        out string? normalized,
        out string? error)
    {
        normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        error = null;
        if (property.Name == NameProperty && normalized is not null && !IsIdentifier(normalized))
        {
            error = $"x:Name must be an identifier (letters, digits and _, not starting with a digit): {normalized}";
            return false;
        }

        int minimum = property.Name switch
        {
            "Grid.Row" or "Grid.Column" => 0,
            "Grid.RowSpan" or "Grid.ColumnSpan" => 1,
            _ => int.MinValue
        };
        if (minimum == int.MinValue || normalized is null)
        {
            return true;
        }

        if (!int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ||
            parsed < minimum)
        {
            error = $"{property.Name} must be a whole number of at least {minimum}.";
            return false;
        }

        normalized = parsed.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private static PropertyDescriptor AttachedInteger(string name) =>
        new(
            name,
            typeof(int),
            IsBindable: true,
            IsContent: false,
            IsAttached: true,
            IsReadOnly: false);

    private static bool IsIdentifier(string text) =>
        (char.IsLetter(text[0]) || text[0] == '_') &&
        text.All(character => char.IsLetterOrDigit(character) || character == '_');
}
