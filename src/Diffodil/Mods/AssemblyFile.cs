using System.Reflection.PortableExecutable;
using Mono.Cecil;
using Mono.Cecil.Rocks;

namespace Diffodil.Mods;

/// <summary>How much of an assembly the caller needs.</summary>
internal enum AssemblyPart
{
    /// <summary>Its name and the assemblies that it uses.</summary>
    Header,

    /// <summary>Also its types and their members.</summary>
    Members,

    /// <summary>
    /// Also the code of its methods. Short instructions such as ldloc.0 are written out, which shows whether each local variable and
    /// parameter exists.
    /// </summary>
    Code,
}

/// <summary>Opens .NET assemblies. An interrupted download or build can leave a damaged one.</summary>
internal static class AssemblyFile
{
    /// <summary>
    /// Opens an assembly and reads the parts that the caller needs. Cecil reads a file only as far as somebody asks, and fails
    /// at any place in a damaged one. So everything is read here, where only the file can be the cause of an error.
    /// </summary>
    public static ModuleDefinition Open(string path, ReaderParameters parameters, AssemblyPart part)
    {
        ModuleDefinition? module = null;
        try
        {
            RequireWhole(path);
            module = ModuleDefinition.ReadModule(path, parameters);
            Read(module, part);
            return module;
        }
        catch (Exception error) when (IsDamage(error))
        {
            module?.Dispose();
            throw new UserErrorException(
                $"{path} can't be read as a .NET assembly. It may be damaged: {error.Message}"
            );
        }
    }

    /// <summary>Whether a file is a .NET assembly, which can be damaged. Native libraries and other files are not.</summary>
    public static bool HoldsNet(string path)
    {
        using FileStream stream = File.OpenRead(path);
        bool isProgram = stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        stream.Position = 0;
        try
        {
            using PEReader reader = new(stream);
            // The header of .NET itself can lie in the part that is missing, so this asks only whether there has to be one.
            return reader.PEHeaders.PEHeader?.CorHeaderTableDirectory.Size > 0;
        }
        catch (BadImageFormatException)
        {
            return isProgram;
        }
    }

    /// <summary>Fails when the end of a file is missing. Cecil would read names from there as empty ones.</summary>
    private static void RequireWhole(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using PEReader reader = new(stream);
        if (
            reader.PEHeaders.SectionHeaders.Any(section =>
                (long)section.PointerToRawData + section.SizeOfRawData > stream.Length
            )
        )
            throw new EndOfStreamException("Its end is missing.");
    }

    /// <summary>
    /// What Cecil throws for a damaged file. It believes every length and number in the file, so it can also ask for more memory
    /// than Diffodil may use.
    /// </summary>
    private static bool IsDamage(Exception error) =>
        error
            is BadImageFormatException
                or EndOfStreamException
                or ArgumentException
                or IndexOutOfRangeException
                or InvalidOperationException
                or NotImplementedException
                or NotSupportedException
                or NullReferenceException
                or OverflowException
                or OutOfMemoryException;

    private static void Read(ModuleDefinition module, AssemblyPart part)
    {
        _ = module.AssemblyReferences.Count;
        if (module.Assembly is null)
            throw new NotSupportedException("It is a part of an assembly.");
        if (part == AssemblyPart.Header)
            return;
        Read(module.Assembly);
        if (module.GetTypeReferences().Any(type => type.Name.Length == 0))
            throw new NotSupportedException("A type has no name.");
        // A full name needs every part of a signature.
        foreach (var member in module.GetMemberReferences())
            _ = member.FullName;
        foreach (var type in module.GetTypes())
        {
            Read(type);
            ReadGenerics(type);
            _ = type.BaseType;
            foreach (var item in type.Interfaces)
                _ = item.InterfaceType;
            foreach (var field in type.Fields)
            {
                Read(field);
                _ = (field.FullName, field.Constant, field.InitialValue);
            }

            foreach (var method in type.Methods)
                Read(method, part);
            foreach (var property in type.Properties)
            {
                Read(property);
                _ = (property.PropertyType, property.GetMethod, property.Parameters.Count);
            }

            foreach (var item in type.Events)
            {
                Read(item);
                _ = (item.EventType, item.AddMethod);
            }
        }
    }

    private static void Read(MethodDefinition method, AssemblyPart part)
    {
        Read(method);
        ReadGenerics(method);
        _ = (method.FullName, method.Overrides.Count, method.PInvokeInfo);
        Read(method.MethodReturnType);
        foreach (var parameter in method.Parameters)
        {
            Read(parameter);
            _ = parameter.Constant;
        }

        if (part == AssemblyPart.Code && method.HasBody)
            method.Body.SimplifyMacros();
    }

    private static void ReadGenerics(IGenericParameterProvider provider)
    {
        foreach (var parameter in provider.GenericParameters)
        {
            foreach (var constraint in parameter.Constraints)
                _ = constraint.ConstraintType;
        }
    }

    private static void Read(ICustomAttributeProvider provider)
    {
        foreach (var attribute in provider.CustomAttributes)
            _ = (attribute.AttributeType, attribute.GetBlob());
    }
}
