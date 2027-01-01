using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Diffodil.Builds;
using Diffodil.Results;

namespace Diffodil;

/// <summary>Reads and writes the tool's JSON files. The code is generated, because a native binary can't use reflection.</summary>
[JsonSerializable(typeof(BuildInfo))]
[JsonSerializable(typeof(Result))]
[JsonSerializable(typeof(DoneFile))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class DiffodilJson : JsonSerializerContext
{
    public static DiffodilJson Files { get; } =
        new(
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                NewLine = "\n",
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }
        );
}

/// <summary>Writes an enum value as a text such as "namedInString".</summary>
internal sealed class CamelCaseConverter<T>()
    : JsonStringEnumConverter<T>(JsonNamingPolicy.CamelCase)
    where T : struct, Enum;
