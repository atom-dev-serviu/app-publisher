using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// References an identity owned by GitHub, not by the publisher.
public sealed record RepositoryReference : DiscreteSpace<RepositoryReference>, Transformable<RepositoryReference.Input, RepositoryReference>
{
    public readonly record struct Input(string Value);
    private RepositoryReference(string value) => Value = value;
    public string Value { get; }

    public static Fin<RepositoryReference> Transform(Input input)
    {
        if (input.Value is null) return Error.New("Repository owner/name is required.");
        var parts = input.Value.Split('/');
        if (parts.Length != 2 ||
            parts[0].Length == 0 || parts[1].Length == 0 ||
            !parts[0].All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ||
            !parts[1].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') ||
            parts[1] is "." or ".." || parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            return Error.New("Expected GitHub repository owner/name, without URL, credentials or .git suffix.");
        return new RepositoryReference(input.Value.ToLowerInvariant());
    }

    public override string ToString() => Value;
}
