using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles;

namespace Publisher.Grounding;

// The profile manifest and its selected environment files are created together.
// An old registration without explicit authorized destinations cannot be adopted implicitly.
public sealed class FileProfileRegistry
{
    private readonly string root;
    public FileProfileRegistry(string directory) => root = Path.GetFullPath(directory);
    public ProfileAlgebra CreateAlgebra() => new(TryCreate, Find, List);

    internal static string DirectoryFor(string root, ProfileName name) => Path.Combine(Path.GetFullPath(root), "profile-" + name.Value);
    private string LegacyPath(ProfileName name) => Path.Combine(root, $"profile-{name.Value}.json");
    private void RejectLegacy(ProfileName name)
    {
        if (File.Exists(LegacyPath(name))) throw new InvalidDataException("Legacy profile requires explicit recreation or migration with authorized environments and destinations.");
    }

    public GeneratedProfileRegistryAlgebra CreateGenerationAlgebra() =>
        new(generated => IO.lift(() => Create(generated.Profile, generated)));

    private IO<bool> TryCreate(Profile profile) => IO.lift(() => Create(profile, null));

    private bool Create(Profile profile, GeneratedProfile? generated)
    {
        RejectLegacy(profile.Name);
        Directory.CreateDirectory(root);
        var destination = DirectoryFor(root, profile.Name);
        if (Directory.Exists(destination) || File.Exists(destination)) return false;
        var temp = Path.Combine(root, ".profile-" + Guid.NewGuid().ToString("N") + ".tmp");
        Directory.CreateDirectory(temp);
        try
        {
            WriteNew(Path.Combine(temp, "profile.json"), new StoredProfile(profile.Name.Value, profile.Repository.Value,
                profile.Environments.Select(e => e.Value).ToArray()), PublisherStorageJson.Default.Profile);
            foreach (var env in profile.Environments)
            {
                if (generated is null) FileBindingRegistry.Initialize(temp, env);
                else FileBindingRegistry.Initialize(temp, env, generated.Environments.Single(s => s.Environment == env).Bindings);
            }
            try { Directory.Move(temp, destination); }
            catch (IOException) when (Directory.Exists(destination) || File.Exists(destination)) { return false; }
            return true;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    // Retire an active profile without touching IIS or publication history.
    // The backup is a sibling in the same store, preserving owner-edited templates.
    public string Retire(ProfileName name)
    {
        RejectLegacy(name);
        var destination = DirectoryFor(root, name);
        if (!Directory.Exists(destination) || File.Exists(destination))
            throw new InvalidDataException("Active profile is missing.");
        if ((File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked profile directory cannot be retired.");
        _ = Read(destination, name);
        // Inspect each directory entry before traversal: recursive enumeration
        // can itself follow a junction before the link is detected.
        var pending = new Stack<string>();
        pending.Push(destination);
        while (pending.Count > 0)
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked entries in a profile cannot be retired.");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
            }
        }
        var backup = Path.Combine(root, ".retired-profile-" + name.Value + "-" + Guid.NewGuid().ToString("N"));
        Directory.Move(destination, backup);
        if (Directory.Exists(destination) || !Directory.Exists(backup))
            throw new IOException("Profile retirement could not be verified.");
        return backup;
    }

    private IO<Option<Profile>> Find(ProfileName name) => IO.lift(() =>
    {
        RejectLegacy(name);
        var directory = DirectoryFor(root, name);
        return Directory.Exists(directory) ? LanguageExt.Prelude.Some(Read(directory, name)) : Option<Profile>.None;
    });

    private IO<ImmutableArray<Profile>> List() => IO.lift(() =>
    {
        if (!Directory.Exists(root)) return ImmutableArray<Profile>.Empty;
        if (Directory.EnumerateFiles(root, "profile-*.json").Any())
            throw new InvalidDataException("Legacy profiles require explicit migration or recreation.");
        var result = ImmutableArray.CreateBuilder<Profile>();
        foreach (var directory in Directory.EnumerateDirectories(root, "profile-*").OrderBy(p => p, StringComparer.Ordinal))
        {
            var name = Require(ProfileName.Transform(new(Path.GetFileName(directory)["profile-".Length..])));
            result.Add(Read(directory, name));
        }
        return result.ToImmutable();
    });

    private static Profile Read(string directory, ProfileName expected)
    {
        using var stream = File.OpenRead(Path.Combine(directory, "profile.json"));
        var raw = JsonSerializer.Deserialize(stream, PublisherStorageJson.Default.Profile) ?? throw new InvalidDataException("Empty profile manifest.");
        var name = Require(ProfileName.Transform(new(raw.Name)));
        var repository = Require(RepositoryReference.Transform(new(raw.Repository)));
        if (name != expected || raw.Environments is null) throw new InvalidDataException("Invalid profile manifest or storage key.");
        var profile = Require(Profile.Transform(new(name, repository,
            raw.Environments.Select(e => Require(DeploymentEnvironment.Transform(new(e)))).ToImmutableArray())));
        foreach (var env in DeploymentEnvironment.All)
        {
            bool declared = profile.Environments.Any(e => e == env);
            if (File.Exists(FileBindingRegistry.PathFor(directory, env)) != declared)
                throw new InvalidDataException("Declared environments do not match the profile's environment files.");
        }
        return profile;
    }

    internal static void WriteNew<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, value, typeInfo);
        stream.Flush(flushToDisk: true);
    }

    internal static T Require<T>(Fin<T> value) => value.Match(
        Succ: v => v, Fail: e => throw new InvalidDataException(e.ToString()));

    internal sealed record StoredProfile(string Name, string Repository, string[] Environments);
}
