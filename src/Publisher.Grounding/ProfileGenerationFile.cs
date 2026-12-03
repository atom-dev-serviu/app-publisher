using System.Text.Json;
using System.Text.Json.Serialization;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

public static class ProfileGenerationFile
{
    public static ProfileGenerationInput Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Profile generation input exceeds 1 MiB.");
        using var document = JsonDocument.Parse(stream);
        RejectDuplicates(document.RootElement);
        return document.RootElement.Deserialize<ProfileGenerationInput>(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Profile generation input is empty.");
    }

    internal static void RejectDuplicates(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var keys = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                if (!keys.Add(property.Name)) throw new InvalidDataException("Duplicate profile generation property.");
                RejectDuplicates(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicates(item);
    }
}
