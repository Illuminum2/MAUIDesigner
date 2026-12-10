using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace MauiDesigner.Core.Mvvm;

/// <summary>
/// One assembly read with <see cref="System.Reflection.Metadata"/>: nothing is loaded or
/// executed, so the assembly may target any .NET or MAUI version. The file is read into memory
/// and closed, so a build can overwrite it while the designer is open.
/// </summary>
internal sealed class MetadataAssembly
{
    private const string GeneratedCodeAttribute = "System.CodeDom.Compiler.GeneratedCodeAttribute";
    private const string XmlnsDefinitionAttribute = "Microsoft.Maui.Controls.XmlnsDefinitionAttribute";
    private const string ObservablePropertyAttribute = "CommunityToolkit.Mvvm.ComponentModel.ObservablePropertyAttribute";
    private const string RelayCommandAttribute = "CommunityToolkit.Mvvm.Input.RelayCommandAttribute";

    private readonly MetadataReader _reader;
    private readonly TypeNameProvider _provider;
    private readonly Dictionary<string, TypeDefinitionHandle> _definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _forwarders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MetadataType> _types = new(StringComparer.Ordinal);

    private MetadataAssembly(MetadataReader reader, Dictionary<string, string> referenceScopes)
    {
        _reader = reader;
        _provider = new TypeNameProvider(referenceScopes);
        Name = reader.GetString(reader.GetAssemblyDefinition().Name);
        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            string fullName = _provider.GetTypeFromDefinition(reader, handle, 0).FullName;
            if (fullName != "<Module>")
            {
                _definitions[fullName] = handle;
                referenceScopes.TryAdd(fullName, Name);
            }
        }

        foreach (ExportedTypeHandle handle in reader.ExportedTypes)
        {
            ExportedType exported = reader.GetExportedType(handle);
            if (exported.IsForwarder && exported.Implementation.Kind == HandleKind.AssemblyReference)
            {
                string assembly = reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)exported.Implementation).Name);
                _forwarders[TypeNameProvider.Join(reader.GetString(exported.Namespace), reader.GetString(exported.Name))] = assembly;
            }
        }
    }

    public string Name { get; }

    public IEnumerable<string> TypeNames => _definitions.Keys;

    /// <summary>
    /// Reads the assembly at <paramref name="path"/>, or returns <c>null</c> when it is not a
    /// .NET assembly. The types it defines, and every type it references from another assembly,
    /// are recorded in <paramref name="referenceScopes"/> (full name to assembly name, first
    /// one wins), so that a type named anywhere can be found later.
    /// </summary>
    public static MetadataAssembly? Read(string path, Dictionary<string, string> referenceScopes)
    {
        byte[] image = File.ReadAllBytes(path);
        try
        {
            var peReader = new PEReader(ImmutableArray.Create(image));
            if (!peReader.HasMetadata)
            {
                return null;
            }

            MetadataReader reader = peReader.GetMetadataReader();
            return reader.IsAssembly ? new MetadataAssembly(reader, referenceScopes) : null;
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }

    /// <summary>The assembly a type forwarder for <paramref name="fullName"/> points to, if there is one.</summary>
    public string? ForwardedTo(string fullName) => _forwarders.GetValueOrDefault(fullName);

    public MetadataType? Find(string fullName)
    {
        if (_types.TryGetValue(fullName, out MetadataType? type))
        {
            return type;
        }

        if (!_definitions.TryGetValue(fullName, out TypeDefinitionHandle handle))
        {
            return null;
        }

        type = ReadType(handle);
        _types[fullName] = type;
        return type;
    }

    /// <summary>The version of the assembly named <paramref name="assemblyName"/> this one was compiled against, if it references it.</summary>
    public Version? ReferencedVersion(string assemblyName) =>
        _reader.AssemblyReferences
            .Select(_reader.GetAssemblyReference)
            .Where(reference => _reader.GetString(reference.Name) == assemblyName)
            .Select(reference => reference.Version)
            .FirstOrDefault();

    public ImmutableArray<XmlnsDefinition> ReadXmlnsDefinitions()
    {
        var definitions = ImmutableArray.CreateBuilder<XmlnsDefinition>();
        foreach (CustomAttributeHandle handle in _reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            CustomAttribute attribute = _reader.GetCustomAttribute(handle);
            if (AttributeTypeName(attribute) != XmlnsDefinitionAttribute)
            {
                continue;
            }

            CustomAttributeValue<ClrTypeName> value = attribute.DecodeValue(_provider);
            if (value.FixedArguments is [{ Value: string xmlNamespace }, { Value: string clrNamespace }])
            {
                string assembly = value.NamedArguments
                    .FirstOrDefault(argument => argument.Name == "AssemblyName").Value as string ?? Name;
                definitions.Add(new XmlnsDefinition(xmlNamespace, clrNamespace, assembly));
            }
        }

        return definitions.ToImmutable();
    }

    private MetadataType ReadType(TypeDefinitionHandle handle)
    {
        TypeDefinition definition = _reader.GetTypeDefinition(handle);
        TypeAttributes attributes = definition.Attributes;
        ClrTypeName name = _provider.GetTypeFromDefinition(_reader, handle, 0);
        return new MetadataType(
            name,
            Name,
            IsInterface: (attributes & TypeAttributes.Interface) != 0,
            IsAbstract: (attributes & TypeAttributes.Abstract) != 0,
            IsGenericDefinition: definition.GetGenericParameters().Count > 0,
            IsCompilerGenerated: name.FullName.Contains('<', StringComparison.Ordinal),
            definition.BaseType.IsNil ? null : Decode(definition.BaseType),
            definition.GetInterfaceImplementations()
                .Select(implementation => Decode(_reader.GetInterfaceImplementation(implementation).Interface))
                .ToImmutableArray(),
            ReadProperties(definition),
            ReadConstructors(definition))
        {
            IsPublic = IsPublicType(definition),
            GeneratorSources = ReadGeneratorSources(definition)
        };
    }

    private bool IsPublicType(TypeDefinition definition)
    {
        TypeAttributes visibility = definition.Attributes & TypeAttributes.VisibilityMask;
        return visibility == TypeAttributes.Public ||
            (visibility == TypeAttributes.NestedPublic && IsPublicType(_reader.GetTypeDefinition(definition.GetDeclaringType())));
    }

    /// <summary>
    /// The <c>[ObservableProperty]</c> fields and properties and the <c>[RelayCommand]</c> methods,
    /// by the name of the member CommunityToolkit.Mvvm generates from them.
    /// </summary>
    private ImmutableDictionary<string, GeneratorSource> ReadGeneratorSources(TypeDefinition definition)
    {
        var sources = ImmutableDictionary.CreateBuilder<string, GeneratorSource>(StringComparer.Ordinal);
        foreach (FieldDefinitionHandle handle in definition.GetFields())
        {
            FieldDefinition field = _reader.GetFieldDefinition(handle);
            if (HasAttribute(field.GetCustomAttributes(), ObservablePropertyAttribute))
            {
                string name = _reader.GetString(field.Name);
                sources.TryAdd(ToolkitNames.ObservableProperty(name), new GeneratorSource(name, GeneratorSourceKind.Field));
            }
        }

        foreach (PropertyDefinitionHandle handle in definition.GetProperties())
        {
            PropertyDefinition property = _reader.GetPropertyDefinition(handle);
            if (HasAttribute(property.GetCustomAttributes(), ObservablePropertyAttribute))
            {
                string name = _reader.GetString(property.Name);
                sources.TryAdd(name, new GeneratorSource(name, GeneratorSourceKind.Property));
            }
        }

        foreach (MethodDefinitionHandle handle in definition.GetMethods())
        {
            MethodDefinition method = _reader.GetMethodDefinition(handle);
            if (HasAttribute(method.GetCustomAttributes(), RelayCommandAttribute))
            {
                string name = _reader.GetString(method.Name);
                sources.TryAdd(ToolkitNames.RelayCommand(name), new GeneratorSource(name, GeneratorSourceKind.Method));
            }
        }

        return sources.ToImmutable();
    }

    private bool HasAttribute(CustomAttributeHandleCollection attributes, string fullName) =>
        attributes.Any(handle => AttributeTypeName(_reader.GetCustomAttribute(handle)) == fullName);

    private ImmutableArray<MetadataProperty> ReadProperties(TypeDefinition definition)
    {
        var properties = ImmutableArray.CreateBuilder<MetadataProperty>();
        foreach (PropertyDefinitionHandle handle in definition.GetProperties())
        {
            PropertyDefinition property = _reader.GetPropertyDefinition(handle);
            PropertyAccessors accessors = property.GetAccessors();
            if (!IsPublicInstance(accessors.Getter))
            {
                continue;
            }

            MethodSignature<ClrTypeName> signature = property.DecodeSignature(_provider, null);
            if (signature.ParameterTypes.Length > 0)
            {
                continue;
            }

            properties.Add(new MetadataProperty(
                _reader.GetString(property.Name),
                signature.ReturnType,
                IsPublicInstance(accessors.Setter),
                Origin(property.GetCustomAttributes())));
        }

        return properties.ToImmutable();
    }

    private ImmutableArray<ImmutableArray<ClrTypeName>> ReadConstructors(TypeDefinition definition) =>
        definition.GetMethods()
            .Select(_reader.GetMethodDefinition)
            .Where(method => _reader.GetString(method.Name) == ".ctor" &&
                (method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public &&
                (method.Attributes & MethodAttributes.Static) == 0)
            .Select(method => method.DecodeSignature(_provider, null).ParameterTypes)
            .ToImmutableArray();

    private bool IsPublicInstance(MethodDefinitionHandle accessor)
    {
        if (accessor.IsNil)
        {
            return false;
        }

        MethodAttributes attributes = _reader.GetMethodDefinition(accessor).Attributes;
        return (attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public &&
            (attributes & MethodAttributes.Static) == 0;
    }

    private MemberOrigin Origin(CustomAttributeHandleCollection attributes)
    {
        foreach (CustomAttributeHandle handle in attributes)
        {
            CustomAttribute attribute = _reader.GetCustomAttribute(handle);
            if (AttributeTypeName(attribute) != GeneratedCodeAttribute ||
                attribute.DecodeValue(_provider).FixedArguments is not [{ Value: string tool }, ..])
            {
                continue;
            }

            // The tool names of CommunityToolkit.Mvvm's generators, e.g.
            // "CommunityToolkit.Mvvm.SourceGenerators.ObservablePropertyGenerator".
            if (tool.EndsWith(".ObservablePropertyGenerator", StringComparison.Ordinal))
            {
                return MemberOrigin.ObservableProperty;
            }

            if (tool.EndsWith(".RelayCommandGenerator", StringComparison.Ordinal))
            {
                return MemberOrigin.RelayCommand;
            }
        }

        return MemberOrigin.Declared;
    }

    private string? AttributeTypeName(CustomAttribute attribute)
    {
        EntityHandle type = attribute.Constructor.Kind switch
        {
            HandleKind.MethodDefinition =>
                _reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            HandleKind.MemberReference => _reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            _ => default
        };
        return type.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference ? Decode(type).FullName : null;
    }

    private ClrTypeName Decode(EntityHandle handle) =>
        handle.Kind switch
        {
            HandleKind.TypeDefinition => _provider.GetTypeFromDefinition(_reader, (TypeDefinitionHandle)handle, 0),
            HandleKind.TypeReference => _provider.GetTypeFromReference(_reader, (TypeReferenceHandle)handle, 0),
            HandleKind.TypeSpecification => _reader.GetTypeSpecification((TypeSpecificationHandle)handle)
                .DecodeSignature(_provider, null),
            _ => throw new BadImageFormatException($"Unexpected type handle {handle.Kind}.")
        };
}
