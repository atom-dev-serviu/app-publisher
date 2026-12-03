using System.Text.RegularExpressions;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Cut 01 candidate policy: stable numeric vMAJOR.MINOR[.PATCH].
public sealed record PublicationTag : DiscreteSpace<PublicationTag>, Transformable<PublicationTag.Input, PublicationTag>
{
    public readonly record struct Input(string Value);
    private PublicationTag(string value, Version version)
    {
        Value = value;
        NumericVersion = version;
    }

    public string Value { get; }
    public Version NumericVersion { get; }

    public static Fin<PublicationTag> Transform(Input input)
    {
        if (input.Value is null ||
            !Regex.IsMatch(input.Value, @"\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*))?\z") ||
            !Version.TryParse(input.Value[1..], out var version))
            return Error.New("Expected a stable publication tag vMAJOR.MINOR[.PATCH].");
        return new PublicationTag(input.Value, new Version(version.Major, version.Minor, Math.Max(0, version.Build)));
    }
}
