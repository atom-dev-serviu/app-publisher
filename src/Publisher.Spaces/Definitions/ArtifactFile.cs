using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A relative file, content digest and observed length form one artifact evidence value.
public sealed record ArtifactFile : DiscreteSpace<ArtifactFile>, Transformable<ArtifactFile.Input, ArtifactFile>
{
    public readonly record struct Input(string RelativePath, string Sha256, long Length);
    private ArtifactFile(Input input)
    {
        RelativePath = input.RelativePath;
        Sha256 = input.Sha256.ToLowerInvariant();
        Length = input.Length;
    }
    public string RelativePath { get; }
    public string Sha256 { get; }
    public long Length { get; }
    public static Fin<ArtifactFile> Transform(Input input)
    {
        if (string.IsNullOrWhiteSpace(input.RelativePath) ||
            input.RelativePath.Split('/').Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.') ||
                p.Any(c => char.IsControl(c) || c is '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')) ||
            input.Sha256 is not { Length: 64 } || !input.Sha256.All(char.IsAsciiHexDigit) || input.Length < 0)
            return Error.New("Invalid artifact file evidence.");
        return new ArtifactFile(input);
    }
}
