using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Reference to a local source tree, not evidence of a verified revision.
public sealed record LocalSourceDirectory : DiscreteSpace<LocalSourceDirectory>, Transformable<LocalSourceDirectory.Input, LocalSourceDirectory>
{
    public readonly record struct Input(string Value);
    private LocalSourceDirectory(string value) => Value = value;
    public string Value { get; }
    public static Fin<LocalSourceDirectory> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.Value) || !Path.IsPathFullyQualified(input.Value))
            return Error.New("A fully qualified local source directory is required.");
        try { return new LocalSourceDirectory(Path.GetFullPath(input.Value)); }
        catch (ArgumentException) { return Error.New("Invalid source directory."); }
    }
}
