using System.Collections.Immutable;
using System.Net;
using System.Security.Cryptography;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Read-only evidence for installations already recorded by Publisher. A matching
// journal entry authorizes neither adoption nor mutation of on-disk contents.
public sealed class InstalledApplicationInspector(Func<Uri, bool>? healthProbe = null)
{
    private readonly Func<Uri, bool> probe = healthProbe ?? ProbeHealth;

    public IO<ImmutableArray<ObservedInstalledApplication>> Observe(VersionedComposition objective,
        DeploymentBindingSet bindings, ImmutableArray<PublicationAttempt> history) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Installed IIS application observation requires 64-bit Windows.");
        if (objective is null || bindings is null || objective.Topology != bindings.Topology ||
            history.IsDefault || history.Any(a => a is null))
            throw new InvalidOperationException("Installed-state observation requires a matching objective, bindings and complete journal.");

        var result = ImmutableArray.CreateBuilder<ObservedInstalledApplication>();
        foreach (var application in objective.Topology.Applications)
        {
            var binding = bindings.Bindings.Single(b => b.Resource == application.Resource);
            var identity = Require(InstallationIdentity.Transform(new(objective, application, binding)));
            var matching = new List<(PublicationAttempt Attempt, PreparedApplication Artifact)>();
            foreach (var attempt in history.Where(a => a.Succeeded))
            {
                var prior = attempt.CurrentState.Manifest;
                foreach (var previousBinding in prior.Bindings.Bindings)
                {
                    var previousApplication = prior.Bindings.Topology.Applications.Single(a =>
                        a.Resource == previousBinding.Resource);
                    var previousIdentity = Require(InstallationIdentity.Transform(new(
                        prior.Preparation.Workspace.Composition, previousApplication, previousBinding)));
                    if (previousIdentity != identity) continue;
                    matching.Add((attempt, prior.Preparation.Applications.Single(a =>
                        a.Application.Resource == previousApplication.Resource)));
                }
            }

            // No successful provenance: leave the destination unadopted. The pure
            // planner will Install only if IIS reports an authorized empty target.
            if (matching.Count == 0) continue;
            var selected = matching.OrderByDescending(a => a.Attempt.CurrentState.OpenedAt).First();
            var manifest = selected.Artifact.Manifest;
            var destination = binding.Destination.Value;
            if (!Directory.Exists(destination))
            {
                result.Add(new(application.Resource.Value, [], false, false, true));
                continue;
            }

            VerifiedArtifactMaterializer.RequireUnlinkedDirectory(destination);
            var expected = manifest.Files.ToDictionary(f => f.RelativePath,
                StringComparer.OrdinalIgnoreCase);
            var managed = ImmutableArray.CreateBuilder<ArtifactFileObservation>();
            bool unexpected = false, configurationPresent = false;
            var configName = $"appsettings.{bindings.Environment.Value}.json";
            // Only declared files and declared directory prefixes are traversed.
            // Foreign content is reported, never opened, hashed or adopted.
            void Walk(string directory, string prefix)
            {
                foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Linked entry in installed application; integrity cannot be established.");
                    string relative = prefix + entry.Name;
                    if (entry is DirectoryInfo child)
                    {
                        if (!expected.Keys.Any(name => name.StartsWith(relative + "/", StringComparison.OrdinalIgnoreCase)))
                        {
                            unexpected = true;
                            continue;
                        }
                        Walk(child.FullName, relative + "/");
                        continue;
                    }
                    if (entry is not FileInfo file || (entry.Attributes & FileAttributes.Device) != 0 ||
                        !expected.ContainsKey(relative))
                    {
                        unexpected = true;
                        continue;
                    }

                    if (DifferentialPublicationCandidate.IsOperationalConfiguration(relative))
                    {
                        if (relative.Equals(configName, StringComparison.OrdinalIgnoreCase) &&
                            file.Length > 0)
                            configurationPresent = true;
                        // Owner-managed effective appsettings are neither opened nor hashed.
                        continue;
                    }
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
                    managed.Add(new(relative, Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), stream.Length));
                }
            }

            Walk(destination, "");
            if (!expected.ContainsKey(configName)) configurationPresent = false;
            // Health is actively probed only after file inventory and configuration
            // presence. A positive HTTP response is separate from file integrity.
            bool healthy = configurationPresent && !unexpected &&
                probe(Require(PlannedApplication.Transform(new(application, binding,
                    binding.Destination, binding.Pool))).HealthAddress);
            result.Add(new(application.Resource.Value, managed.ToImmutable(),
                configurationPresent, healthy, unexpected));
        }
        return result.ToImmutable();
    });

    private static T Require<T>(Fin<T> value) =>
        value.Match(Succ: x => x, Fail: _ => throw new InvalidOperationException(
            "Cannot reconstruct a verified installation identity or health address."));

    // No redirects, ambient cookies, proxy credentials or response-body reads.
    // The address is the explicit environment binding and the route is verified source.
    internal static bool ProbeHealth(Uri address)
    {
        if (address.Scheme is not ("http" or "https")) return false;
        try
        {
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(3) };
            using var request = new HttpRequestMessage(HttpMethod.Get, address)
            {
                Version = HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };
            using var response = client.Send(request, HttpCompletionOption.ResponseHeadersRead);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; }
    }
}
