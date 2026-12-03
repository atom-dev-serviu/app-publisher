using System.Text;
using System.Text.Json;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Source-owner declaration of the required environment file shapes.
// No effective setting values, credential references or environment validation.
public sealed record OperationalConfigurationContract : DiscreteSpace<OperationalConfigurationContract>,
    Transformable<OperationalConfigurationContract.Input, OperationalConfigurationContract>
{
    public readonly record struct Input(VersionedComposition Composition, OperationalConfigurationDeclaration Declaration);
    public sealed record ApplicationTemplate(ApplicationResourceReference Resource, string Json);
    private OperationalConfigurationContract(VersionedComposition composition, Seq<ApplicationTemplate> applications)
    {
        Composition = composition;
        Applications = applications;
    }
    public VersionedComposition Composition { get; }
    public Seq<ApplicationTemplate> Applications { get; }

    public static Fin<OperationalConfigurationContract> Transform(Input input)
    {
        if (input.Composition is null || input.Declaration is null || input.Declaration.Format != 2 ||
            input.Declaration.Applications.IsDefault)
            return Error.New("A format-2 null-only operational configuration declaration is required.");
        var topology = input.Composition.Topology;
        var resources = topology.Applications.Select(a => a.Resource.Value).ToHashSet(StringComparer.Ordinal);
        var declarations = input.Declaration.Applications;
        if (declarations.Any(a => a is null) ||
            declarations.Select(a => a.Resource).Distinct(StringComparer.Ordinal).Count() != declarations.Length ||
            !resources.SetEquals(declarations.Select(a => a.Resource)))
            return Error.New("Configuration templates must cover exactly the discovered application resources.");

        var applications = new List<ApplicationTemplate>();
        foreach (var app in topology.Applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal))
        {
            var settings = declarations.Single(a => a.Resource == app.Resource.Value).Settings;
            if (settings.ValueKind != JsonValueKind.Object)
                return Error.New("Each application must declare a JSON object for its environment settings.");
            using var buffer = new MemoryStream();
            using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true });
            int count = 0;
            if (!WriteShape(settings, writer, 0, ref count))
                return Error.New("Configuration declarations accept only bounded JSON objects, arrays and null leaves; literal values and ambiguous keys are forbidden.");
            writer.Flush();
            applications.Add(new(app.Resource, Encoding.UTF8.GetString(buffer.ToArray()) + "\n"));
        }
        return new OperationalConfigurationContract(input.Composition,
            LanguageExt.Prelude.Seq<ApplicationTemplate>(applications.ToArray()));
    }

    // Object order is immaterial; array order is preserved. Canonical JSON
    // provides structural value equality without retaining mutable JsonElement.
    private static bool WriteShape(JsonElement element, Utf8JsonWriter writer, int depth, ref int count)
    {
        if (depth > 24 || ++count > 4096) return false;
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
                writer.WriteNullValue();
                return true;
            case JsonValueKind.Object:
                var properties = element.EnumerateObject().ToArray();
                if (properties.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != properties.Length ||
                    properties.Any(p => p.Name.Length is 0 or > 180 ||
                        p.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.'))))
                    return false;
                writer.WriteStartObject();
                foreach (var property in properties.OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    if (!WriteShape(property.Value, writer, depth + 1, ref count)) return false;
                }
                writer.WriteEndObject();
                return true;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                    if (!WriteShape(item, writer, depth + 1, ref count)) return false;
                writer.WriteEndArray();
                return true;
            default:
                return false;
        }
    }
}
