using System.Collections.Immutable;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles;
using Publisher.Work.Profiles.Features;

namespace Publisher.Grounding;

public sealed class FileBindingRegistry(string root)
{
    public BindingAlgebra CreateAlgebra(GetProfile.Algebra profiles) => new(profiles, TryBind, List);
    private string DirectoryFor(ProfileName profile, DeploymentEnvironment environment) =>
        Path.Combine(Path.GetFullPath(root), "bindings", "profile-" + profile.Value, environment.Value);

    private IO<bool> TryBind(DeploymentBinding binding) => IO.lift(() =>
    {
        var directory = DirectoryFor(binding.Profile, binding.Environment);
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, "resource-" + binding.Resource.Value + ".json");
        var temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new StoredBinding(binding.Resource.Value,
                    binding.Application.SiteName, binding.Application.VirtualPath, binding.Address.Value));
                stream.Flush(flushToDisk: true);
            }
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination)) { return false; }
            return true;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    });

    private IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => IO.lift(() =>
    {
        var directory = DirectoryFor(profile, environment);
        if (!Directory.Exists(directory)) return ImmutableArray<DeploymentBinding>.Empty;
        var result = ImmutableArray.CreateBuilder<DeploymentBinding>();
        foreach (var file in Directory.EnumerateFiles(directory, "resource-*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            using var stream = File.OpenRead(file);
            var data = JsonSerializer.Deserialize<StoredBinding>(stream)
                ?? throw new InvalidDataException("Empty environment binding.");
            var resource = Require(ApplicationResourceReference.Transform(new(data.Resource)));
            if (Path.GetFileName(file) != "resource-" + resource.Value + ".json")
                throw new InvalidDataException("Binding resource does not match its storage key.");
            result.Add(Require(DeploymentBinding.Transform(new(profile, environment, resource,
                Require(IisApplicationReference.Transform(new(data.Site, data.VirtualPath))),
                Require(ApplicationBaseAddress.Transform(new(data.BaseAddress)))))));
        }
        return result.ToImmutable();
    });

    private static T Require<T>(Fin<T> value) => value.Match(
        Succ: v => v, Fail: e => throw new InvalidDataException(e.ToString()));

    private sealed record StoredBinding(string Resource, string Site, string VirtualPath, string BaseAddress);
}
