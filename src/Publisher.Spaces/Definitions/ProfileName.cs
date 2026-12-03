using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record ProfileName : DiscreteSpace<ProfileName>, Transformable<ProfileName.Input, ProfileName>
{
    public readonly record struct Input(string Value);
    private ProfileName(string value) => Value = value;
    public string Value { get; }

    public static Fin<ProfileName> Transform(Input input) =>
        input.Value is { Length: > 0 and <= 80 } value &&
        char.IsAsciiLetterLower(value[0]) &&
        value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')
            ? new ProfileName(value)
            : Error.New("Profile name must begin with a lowercase ASCII letter and contain at most 80 lowercase letters, digits or hyphens.");

    public override string ToString() => Value;
}
