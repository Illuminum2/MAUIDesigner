using System.Collections.Immutable;
using System.Reflection.Metadata;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// Decodes metadata type signatures and attribute arguments into <see cref="ClrTypeName"/>s.
/// Type parameters stay positional (<c>!0</c>, method type parameters <c>!!0</c>), so the
/// generic context is unused.
/// </summary>
internal sealed class TypeNameProvider(Dictionary<string, string> referenceScopes) :
    ISignatureTypeProvider<ClrTypeName, object?>,
    ICustomAttributeTypeProvider<ClrTypeName>
{
    // Stands in for pointers and function pointers, which bindings cannot use.
    private static readonly ClrTypeName Unbindable = new("System.IntPtr");

    public static string Join(string clrNamespace, string name) =>
        clrNamespace.Length == 0 ? name : $"{clrNamespace}.{name}";

    public ClrTypeName GetPrimitiveType(PrimitiveTypeCode typeCode) => new($"System.{typeCode}");

    public ClrTypeName GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        TypeDefinition definition = reader.GetTypeDefinition(handle);
        string name = reader.GetString(definition.Name);
        TypeDefinitionHandle declaring = definition.GetDeclaringType();
        return declaring.IsNil
            ? new ClrTypeName(Join(reader.GetString(definition.Namespace), name))
            : new ClrTypeName($"{GetTypeFromDefinition(reader, declaring, rawTypeKind).FullName}+{name}");
    }

    public ClrTypeName GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        TypeReference reference = reader.GetTypeReference(handle);
        string name = reader.GetString(reference.Name);
        if (reference.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            ClrTypeName declaring = GetTypeFromReference(reader, (TypeReferenceHandle)reference.ResolutionScope, rawTypeKind);
            return new ClrTypeName($"{declaring.FullName}+{name}");
        }

        string fullName = Join(reader.GetString(reference.Namespace), name);
        if (reference.ResolutionScope.Kind == HandleKind.AssemblyReference)
        {
            referenceScopes.TryAdd(
                fullName,
                reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope).Name));
        }

        return new ClrTypeName(fullName);
    }

    public ClrTypeName GetTypeFromSpecification(
        MetadataReader reader,
        object? genericContext,
        TypeSpecificationHandle handle,
        byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public ClrTypeName GetGenericInstantiation(ClrTypeName genericType, ImmutableArray<ClrTypeName> typeArguments) =>
        new(genericType.FullName, typeArguments);

    public ClrTypeName GetGenericTypeParameter(object? genericContext, int index) => ClrTypeName.TypeParameter(index);

    public ClrTypeName GetGenericMethodParameter(object? genericContext, int index) => new($"!!{index}");

    public ClrTypeName GetSZArrayType(ClrTypeName elementType) => ClrTypeName.ArrayOf(elementType);

    public ClrTypeName GetArrayType(ClrTypeName elementType, ArrayShape shape) => ClrTypeName.ArrayOf(elementType);

    public ClrTypeName GetByReferenceType(ClrTypeName elementType) => elementType;

    public ClrTypeName GetModifiedType(ClrTypeName modifier, ClrTypeName unmodifiedType, bool isRequired) => unmodifiedType;

    public ClrTypeName GetPinnedType(ClrTypeName elementType) => elementType;

    public ClrTypeName GetPointerType(ClrTypeName elementType) => Unbindable;

    public ClrTypeName GetFunctionPointerType(MethodSignature<ClrTypeName> signature) => Unbindable;

    public ClrTypeName GetSystemType() => new("System.Type");

    public bool IsSystemType(ClrTypeName type) => type.FullName == "System.Type";

    public ClrTypeName GetTypeFromSerializedName(string name) => new(name.Split(',')[0]);

    // Only attributes with string arguments are decoded, so an enum argument never needs its real size.
    public PrimitiveTypeCode GetUnderlyingEnumType(ClrTypeName type) => PrimitiveTypeCode.Int32;
}
