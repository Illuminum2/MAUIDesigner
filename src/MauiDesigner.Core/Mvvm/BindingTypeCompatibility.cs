namespace MauiDesigner.Core.Mvvm;

public enum TypeCompatibility
{
    /// <summary>The value can be assigned or converted the way MAUI's binding engine does.</summary>
    Compatible,

    /// <summary>The value cannot reach the property; the binding fails at run time.</summary>
    Incompatible,

    /// <summary>Not decidable from metadata, e.g. a type converter may apply. Not reported.</summary>
    Unknown
}

/// <summary>
/// Whether a source member's type fits a bound property's type, without a converter. Kept
/// conservative: MAUI's binding engine assigns, converts with <c>Convert.ChangeType</c> and
/// uses type converters, so only the clear failures are <see cref="TypeCompatibility.Incompatible"/>:
/// a non-command bound to a command property, a non-collection to <c>ItemsSource</c>, an
/// object bound to a number or <c>bool</c>.
/// </summary>
public static class BindingTypeCompatibility
{
    private static readonly HashSet<string> Scalars = new(StringComparer.Ordinal)
    {
        "System.Boolean", "System.Char", "System.String", "System.SByte", "System.Byte",
        "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64",
        "System.UInt64", "System.Single", "System.Double", "System.Decimal"
    };

    public static TypeCompatibility Check(ProjectTypes types, ClrTypeName source, ClrTypeName target)
    {
        ArgumentNullException.ThrowIfNull(types);
        source = Underlying(source);
        target = Underlying(target);
        if (target == ClrTypeName.Object || target == ClrTypeName.String || source == target ||
            types.IsAssignableTo(source, target.FullName) == true ||
            (IsScalar(source) && IsScalar(target)))
        {
            return TypeCompatibility.Compatible;
        }

        if (source == ClrTypeName.Object)
        {
            // Only the run-time value's type tells.
            return TypeCompatibility.Unknown;
        }

        if (target.FullName is WellKnownTypes.ICommand or WellKnownTypes.IEnumerable or WellKnownTypes.GenericIEnumerable)
        {
            return types.IsAssignableTo(source, target.FullName) == false
                ? TypeCompatibility.Incompatible
                : TypeCompatibility.Unknown;
        }

        bool sourceIsPlainObject = !IsScalar(source) &&
            types.IsAssignableTo(source, "System.Enum") == false &&
            types.Describe(source)?.IsComplete == true;
        return IsScalar(target) && sourceIsPlainObject ? TypeCompatibility.Incompatible : TypeCompatibility.Unknown;
    }

    private static bool IsScalar(ClrTypeName type) => Scalars.Contains(type.FullName);

    private static ClrTypeName Underlying(ClrTypeName type) =>
        type.FullName == WellKnownTypes.Nullable && type.TypeArguments.Length == 1 ? type.TypeArguments[0] : type;
}
