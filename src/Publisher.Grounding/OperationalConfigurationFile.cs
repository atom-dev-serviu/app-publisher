using System.Text.Json;
using System.Text.Json.Serialization;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

internal static class OperationalConfigurationFile
{
    internal static OperationalConfigurationDeclaration Parse(string json)
    {
        try
        {
            if (json.Length > 1024 * 1024) throw new InvalidDataException();
            using var document = JsonDocument.Parse(json);
            ProfileGenerationFile.RejectDuplicates(document.RootElement);
            return document.RootElement.Deserialize<OperationalConfigurationDeclaration>(new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            }) ?? throw new InvalidDataException();
        }
        catch (Exception) { throw new InvalidDataException("Invalid operational configuration declaration; verify format and fields."); }
    }
}
