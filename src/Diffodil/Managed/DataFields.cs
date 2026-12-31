using Mono.Cecil;

namespace Diffodil.Managed;

/// <summary>Finds the fields that Unity fills from the game's files, which a data export can read.</summary>
internal static class DataFields
{
    /// <summary>Whether Unity stores objects of this type: components, scriptable objects and [Serializable] types.</summary>
    public static bool AreIn(TypeDefinition type)
    {
        if (type.IsEnum)
            return false;
        if (type.IsSerializable)
            return true;
        for (var parent = type.BaseType; parent is not null; )
        {
            // A base in another assembly, such as Mirror's NetworkBehaviour, is known by its name only.
            if (parent.GetElementType() is not TypeDefinition here)
                return parent.Name.EndsWith("Behaviour", StringComparison.Ordinal)
                    || parent.Name.EndsWith("ScriptableObject", StringComparison.Ordinal);
            parent = here.BaseType;
        }

        return false;
    }

    /// <summary>The field's type in short, or null when Unity doesn't store the field.</summary>
    public static string? TypeOf(FieldDefinition field)
    {
        bool isStored =
            !field.IsStatic
            && !field.IsInitOnly
            && !field.IsNotSerialized
            && (
                field.IsPublic
                || field.CustomAttributes.Any(attribute =>
                    attribute.AttributeType.Name is "SerializeField" or "SerializeReference"
                )
            );
        var element = field.FieldType.GetElementType();
        // Of .NET's own classes, Unity stores only lists.
        bool isStorable =
            field.FieldType.IsArray
            || element.IsPrimitive
            || element.FullName is "System.String" or "System.Collections.Generic.List`1"
            || !element.Namespace.StartsWith("System", StringComparison.Ordinal);
        return isStored && isStorable ? Short(field.FieldType) : null;
    }

    /// <summary>The class that a type extends, or null when that says nothing.</summary>
    public static string? Base(TypeDefinition type) =>
        type.BaseType is null || type.BaseType.Namespace == "System" ? null : Short(type.BaseType);

    private static string Short(TypeReference type) =>
        type switch
        {
            ArrayType array => Short(array.ElementType) + "[]",
            GenericInstanceType generic =>
                $"{generic.Name.Split('`')[0]}<{string.Join(", ", generic.GenericArguments.Select(Short))}>",
            _ => type.FullName switch
            {
                "System.Int32" => "int",
                "System.Int64" => "long",
                "System.Single" => "float",
                "System.Boolean" => "bool",
                "System.String" => "string",
                _ => type.Name,
            },
        };
}
