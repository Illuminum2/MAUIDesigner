using System.Collections.Immutable;
using System.Text;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// A CLR type as metadata names it, independent of any loaded <see cref="Type"/>: the user's
/// assembly is read, never loaded, so its types exist only as names. <see cref="FullName"/> is
/// the metadata name (<c>Namespace.Outer+Inner</c>, generic definitions with their arity, as in
/// <c>System.Collections.ObjectModel.ObservableCollection`1</c>); a constructed generic type
/// carries its <see cref="TypeArguments"/> and an array its <see cref="ArrayElementType"/>.
/// A type parameter of a generic definition is named <c>!0</c>, <c>!1</c>, ... by position.
/// </summary>
public sealed record ClrTypeName
{
    public ClrTypeName(string fullName, ImmutableArray<ClrTypeName> typeArguments = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        FullName = fullName;
        TypeArguments = typeArguments.IsDefault ? [] : typeArguments;
    }

    private ClrTypeName(ClrTypeName element)
    {
        FullName = element.FullName + "[]";
        TypeArguments = [];
        ArrayElementType = element;
    }

    public static ClrTypeName Object { get; } = new("System.Object");

    public static ClrTypeName String { get; } = new("System.String");

    public string FullName { get; }

    public ImmutableArray<ClrTypeName> TypeArguments { get; }

    public ClrTypeName? ArrayElementType { get; }

    public static ClrTypeName ArrayOf(ClrTypeName element) => new(element);

    /// <summary>The name of a loaded type, such as a control property's type in the designer's own MAUI.</summary>
    public static ClrTypeName Of(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (type.IsArray)
        {
            return ArrayOf(Of(type.GetElementType()!));
        }

        if (type.IsGenericParameter)
        {
            return TypeParameter(type.GenericParameterPosition);
        }

        if (type.IsConstructedGenericType)
        {
            return new ClrTypeName(
                type.GetGenericTypeDefinition().FullName!,
                type.GetGenericArguments().Select(Of).ToImmutableArray());
        }

        return new ClrTypeName(type.FullName ?? type.Name);
    }

    /// <summary>The type parameter at <paramref name="position"/> of a generic type definition.</summary>
    public static ClrTypeName TypeParameter(int position) => new($"!{position}");

    public bool IsTypeParameter => FullName.StartsWith('!');

    /// <summary>The CLR namespace, or an empty string for the global namespace.</summary>
    public string Namespace
    {
        get
        {
            if (ArrayElementType is not null)
            {
                return ArrayElementType.Namespace;
            }

            string outermost = FullName.Split('+')[0];
            int dot = outermost.LastIndexOf('.');
            return dot < 0 ? string.Empty : outermost[..dot];
        }
    }

    /// <summary>The type's own name without namespace, declaring types or generic arity.</summary>
    public string Name
    {
        get
        {
            if (ArrayElementType is not null)
            {
                return ArrayElementType.Name + "[]";
            }

            string name = FullName[(FullName.LastIndexOfAny(['.', '+']) + 1)..];
            int arity = name.IndexOf('`');
            return arity < 0 ? name : name[..arity];
        }
    }

    /// <summary>The name as C# would show it, without namespaces: <c>ObservableCollection&lt;Product&gt;</c>, <c>int?</c>.</summary>
    public string DisplayName
    {
        get
        {
            if (ArrayElementType is not null)
            {
                return ArrayElementType.DisplayName + "[]";
            }

            if (FullName == "System.Nullable`1" && TypeArguments.Length == 1)
            {
                return TypeArguments[0].DisplayName + "?";
            }

            if (Keywords.TryGetValue(FullName, out string? keyword))
            {
                return keyword;
            }

            if (TypeArguments.IsEmpty)
            {
                return Name;
            }

            var builder = new StringBuilder(Name).Append('<');
            builder.AppendJoin(", ", TypeArguments.Select(argument => argument.DisplayName));
            return builder.Append('>').ToString();
        }
    }

    /// <summary>The generic definition this type was constructed from, or the type itself.</summary>
    public ClrTypeName Definition => TypeArguments.IsEmpty ? this : new ClrTypeName(FullName);

    /// <summary>Replaces the type parameters <c>!0</c>, <c>!1</c>, ... with <paramref name="arguments"/>.</summary>
    public ClrTypeName Substitute(ImmutableArray<ClrTypeName> arguments)
    {
        if (arguments.IsDefaultOrEmpty)
        {
            return this;
        }

        if (IsTypeParameter &&
            int.TryParse(FullName.AsSpan(1), out int position) &&
            position < arguments.Length)
        {
            return arguments[position];
        }

        if (ArrayElementType is not null)
        {
            return ArrayOf(ArrayElementType.Substitute(arguments));
        }

        return TypeArguments.IsEmpty
            ? this
            : new ClrTypeName(FullName, TypeArguments.Select(argument => argument.Substitute(arguments)).ToImmutableArray());
    }

    public bool Equals(ClrTypeName? other) =>
        other is not null &&
        FullName == other.FullName &&
        Equals(ArrayElementType, other.ArrayElementType) &&
        TypeArguments.SequenceEqual(other.TypeArguments);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(FullName);
        foreach (ClrTypeName argument in TypeArguments)
        {
            hash.Add(argument);
        }

        return hash.ToHashCode();
    }

    public override string ToString() =>
        TypeArguments.IsEmpty
            ? FullName
            : $"{FullName}[{string.Join(", ", TypeArguments)}]";

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["System.Object"] = "object",
        ["System.String"] = "string",
        ["System.Boolean"] = "bool",
        ["System.Char"] = "char",
        ["System.Byte"] = "byte",
        ["System.SByte"] = "sbyte",
        ["System.Int16"] = "short",
        ["System.UInt16"] = "ushort",
        ["System.Int32"] = "int",
        ["System.UInt32"] = "uint",
        ["System.Int64"] = "long",
        ["System.UInt64"] = "ulong",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Decimal"] = "decimal",
        ["System.Void"] = "void"
    };
}
