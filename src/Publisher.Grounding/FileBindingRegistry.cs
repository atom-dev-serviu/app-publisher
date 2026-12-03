using System.Collections.Immutable;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles;
using Publisher.Work.Profiles.Features;
using static Publisher.Grounding.FileProfileRegistry;

namespace Publisher.Grounding;

public sealed class FileBindingRegistry(string root)
{
    public BindingAlgebra CreateAlgebra(GetProfile.Algebra profiles) => new(profiles, TryBind, List);
    internal static string PathFor(string directory, DeploymentEnvironment environment) =>
        Path.Combine(directory, environment.Value.ToLowerInvariant() + ".json");

    internal static void Initialize(string directory, DeploymentEnvironment environment) =>
        WriteNew(PathFor(directory, environment), new StoredEnvironment(environment.Value, []), PublisherStorageJson.Default.Environment);

    internal static void Initialize(string directory, DeploymentEnvironment environment, IEnumerable<DeploymentBinding> bindings) =>
        WriteNew(PathFor(directory, environment), new StoredEnvironment(environment.Value, bindings.Select(ToStored).ToArray()), PublisherStorageJson.Default.Environment);

    private static StoredEnvironmentBinding ToStored(DeploymentBinding b) =>
        new(b.Resource.Value, b.Application.SiteName, b.Application.VirtualPath,
            b.Address.Value, b.Destination.Value, b.Pool.Value);

    private IO<bool> TryBind(DeploymentBinding binding) => IO.lift(() =>
    {
        var directory = DirectoryFor(root, binding.Profile);
        var destination = PathFor(directory, binding.Environment);
        if (!File.Exists(destination)) throw new InvalidDataException("Requested environment configuration does not exist.");
        // Serialize cooperating writers; do not silently lose an update.
        using var gate = new FileStream(destination + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var existing = Read(destination, binding.Profile, binding.Environment);
        if (existing.Bindings.Any(b => b.Resource == binding.Resource)) return false;
        var next = Require(EnvironmentConfiguration.Transform(new(binding.Profile, binding.Environment,
            existing.Bindings.Append(binding).ToImmutableArray())));
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNew(temp, new StoredEnvironment(next.Environment.Value, next.Bindings.Select(ToStored).ToArray()), PublisherStorageJson.Default.Environment);
            File.Move(temp, destination, overwrite: true);
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    });

    private IO<ImmutableArray<DeploymentBinding>> List(ProfileName profile, DeploymentEnvironment environment) => IO.lift(() =>
    {
        var path = PathFor(DirectoryFor(root, profile), environment);
        // Raw absence is used only for the bootstrap conflict check. ListBindings
        // first verifies profile membership; publication never falls back.
        if (!File.Exists(path)) return ImmutableArray<DeploymentBinding>.Empty;
        return Read(path, profile, environment).Bindings.ToImmutableArray();
    });

    private static EnvironmentConfiguration Read(string path, ProfileName profile, DeploymentEnvironment environment)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var data = JsonSerializer.Deserialize(stream, PublisherStorageJson.Default.Environment)
            ?? throw new InvalidDataException("Empty environment configuration.");
        if (data.Environment != environment.Value || data.Applications is null)
            throw new InvalidDataException("Environment configuration does not match its storage key.");
        var bindings = data.Applications.Select(b => Require(DeploymentBinding.Transform(new(profile, environment,
            Require(ApplicationResourceReference.Transform(new(b.Resource))),
            Require(IisApplicationReference.Transform(new(b.Site, b.VirtualPath))),
            Require(ApplicationBaseAddress.Transform(new(b.BaseAddress))),
            Require(WindowsInstallDirectory.Transform(new(b.PhysicalPath))),
            Require(IisApplicationPoolReference.Transform(new(b.ApplicationPool))))))).ToImmutableArray();
        return Require(EnvironmentConfiguration.Transform(new(profile, environment, bindings)));
    }

    internal sealed record StoredEnvironment(string Environment, StoredEnvironmentBinding[] Applications);
    internal sealed record StoredEnvironmentBinding(string Resource, string Site, string VirtualPath, string BaseAddress,
        string PhysicalPath, string ApplicationPool);
}
