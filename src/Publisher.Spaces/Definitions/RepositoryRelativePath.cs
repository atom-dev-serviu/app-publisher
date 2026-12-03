using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Supported portable gitlink paths, rooted at the Composition.
public sealed record RepositoryRelativePath : DiscreteSpace<RepositoryRelativePath>,
    Transformable<RepositoryRelativePath.Input, RepositoryRelativePath>
{
    public readonly record struct Input(string Value);
    private RepositoryRelativePath(string value) => Value = value;
    public string Value { get; }
    public static Fin<RepositoryRelativePath> Transform(Input input) =>
        string.IsNullOrEmpty(input.Value) || input.Value.Split('/').Any(p =>
            p.Length == 0 || p is "." or ".." || p.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith('.') || !p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            ? Error.New("Unsupported or unsafe repository-relative gitlink path.")
            : new RepositoryRelativePath(input.Value);
}
