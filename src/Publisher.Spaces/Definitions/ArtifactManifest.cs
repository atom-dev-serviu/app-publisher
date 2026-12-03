using System.Collections.Immutable;
using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record ArtifactManifest : DiscreteSpace<ArtifactManifest>, Transformable<ArtifactManifest.Input, ArtifactManifest>
{
    public readonly record struct Input(ImmutableArray<ArtifactFileObservation> Files);
    private ArtifactManifest(Seq<ArtifactFile> files) => Files = files;
    public Seq<ArtifactFile> Files { get; }

    public static Fin<ArtifactManifest> Transform(Input input)
    {
        if (input.Files.IsDefaultOrEmpty) return Error.New("Published artifact contains no files.");
        var files = new List<ArtifactFile>();
        var errors = new List<string>();
        foreach (var raw in input.Files)
            ArtifactFile.Transform(new(raw.RelativePath, raw.Sha256, raw.Length)).Match(
                Succ: f => { files.Add(f); return true; }, Fail: e => { errors.Add(e.ToString()); return false; });
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));
        var paths = files.Select(x => x.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (paths.Count != files.Count) return Error.New("Artifact paths collide on Windows.");
        foreach (var file in files)
        {
            var parent = file.RelativePath;
            while (parent.LastIndexOf('/') is var slash && slash >= 0)
            {
                parent = parent[..slash];
                if (paths.Contains(parent)) return Error.New("Artifact file collides with a directory path.");
            }
        }
        if (!files.Any(x => x.RelativePath.Equals("web.config", StringComparison.OrdinalIgnoreCase) && x.Length > 0))
            return Error.New("IIS publish artifact requires a nonempty root web.config.");
        const string suffix = ".runtimeconfig.json";
        if (!files.Any(x => !x.RelativePath.Contains('/') && x.Length > 0 &&
            x.RelativePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) &&
            files.Any(f => f.RelativePath.Equals(x.RelativePath[..^suffix.Length] + ".dll", StringComparison.OrdinalIgnoreCase) && f.Length > 0) &&
            files.Any(f => f.RelativePath.Equals(x.RelativePath[..^suffix.Length] + ".deps.json", StringComparison.OrdinalIgnoreCase) && f.Length > 0)))
            return Error.New("Publish output lacks a matching runtimeconfig, deps and Hosting assembly.");
        return new ArtifactManifest(LanguageExt.Prelude.Seq<ArtifactFile>(files.OrderBy(x => x.RelativePath, StringComparer.Ordinal).ToArray()));
    }
}
