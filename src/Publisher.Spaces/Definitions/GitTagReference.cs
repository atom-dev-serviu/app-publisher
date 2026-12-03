using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// An exact participant tag reference; not the policy for selecting a Composition's latest version.
public sealed record GitTagReference : DiscreteSpace<GitTagReference>, Transformable<GitTagReference.Input, GitTagReference>
{
    public readonly record struct Input(string Value);
    private GitTagReference(string value) => Value = value;
    public string Value { get; }
    public static Fin<GitTagReference> Transform(Input input)
    {
        var v = input.Value;
        if (string.IsNullOrWhiteSpace(v) || v.StartsWith('-') || v.Contains("..", StringComparison.Ordinal) ||
            v.Contains("@{", StringComparison.Ordinal) || v.EndsWith('.') ||
            v.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '~' or '^' or ':' or '?' or '*' or '[' or '\\') ||
            v.Split('/').Any(p => p.Length == 0 || p.StartsWith('.') || p.EndsWith(".lock", StringComparison.Ordinal)))
            return Error.New("Invalid or unsupported Git tag reference.");
        return new GitTagReference(v);
    }
}
