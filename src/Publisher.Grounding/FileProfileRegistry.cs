using System.Collections.Immutable;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles;

namespace Publisher.Grounding;

// A registration is stored as an immutable file. Create is non-overwriting.
// Only semantic registration data are serialized, not environment variables or credentials.
public sealed class FileProfileRegistry
{
    private readonly string root;
    public FileProfileRegistry(string directory) => root = Path.GetFullPath(directory);
    public ProfileAlgebra CreateAlgebra() => new(TryCreate, Find, List);

    private string PathFor(ProfileName name) => Path.Combine(root, $"profile-{name.Value}.json");

    private IO<bool> TryCreate(Profile profile) => IO.lift(() =>
    {
        Directory.CreateDirectory(root);
        var destination = PathFor(profile.Name);
        var temp = Path.Combine(root, $".profile-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new StoredProfile(profile.Name.Value, profile.Repository.Value));
                stream.Flush(flushToDisk: true);
            }
            try { File.Move(temp, destination); }
            catch (IOException) when (File.Exists(destination)) { return false; }
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    });

    private IO<Option<Profile>> Find(ProfileName name) => IO.lift(() =>
        File.Exists(PathFor(name))
            ? LanguageExt.Prelude.Some(Read(PathFor(name), name))
            : Option<Profile>.None);

    private IO<ImmutableArray<Profile>> List() => IO.lift(() =>
    {
        if (!Directory.Exists(root)) return ImmutableArray<Profile>.Empty;
        var result = ImmutableArray.CreateBuilder<Profile>();
        foreach (var path in Directory.EnumerateFiles(root, "profile-*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            var file = Path.GetFileNameWithoutExtension(path);
            var name = Require(ProfileName.Transform(new(file["profile-".Length..])));
            result.Add(Read(path, name));
        }
        return result.ToImmutable();
    });

    private static Profile Read(string path, ProfileName expected)
    {
        using var stream = File.OpenRead(path);
        var raw = JsonSerializer.Deserialize<StoredProfile>(stream)
            ?? throw new InvalidDataException("Empty profile registration.");
        var name = Require(ProfileName.Transform(new(raw.Name)));
        var repository = Require(RepositoryReference.Transform(new(raw.Repository)));
        if (name != expected) throw new InvalidDataException("Profile name does not match its storage key.");
        return Require(Profile.Transform(new(name, repository)));
    }

    private static T Require<T>(Fin<T> value) => value.Match(
        Succ: v => v, Fail: e => throw new InvalidDataException(e.ToString()));

    private sealed record StoredProfile(string Name, string Repository);
}
