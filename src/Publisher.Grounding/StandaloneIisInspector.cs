using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Read-only IIS, directory, manifest and binding inspection. Never reuses
// an existing resource solely because its short repository name matches.
public sealed class StandaloneIisInspector
{
    public IO<StandaloneIisObservation> Observe(StandaloneInstallationPlan plan) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Standalone IIS inspection requires x64 Windows.");
        var payload = JsonSerializer.Serialize(new StandaloneIisInput(plan.Root.Value,
            plan.Targets.Select(t => new StandaloneIisTargetInput(t.SiteName,
                t.Destination.Value, new Uri(t.Address.Value).Port,
                new Uri(t.Address.Value).Scheme,
                plan.HttpsCertificate.Match<string?>(Some: c => c.Value, None: () => null))).ToArray()),
            PublisherIisJson.Default.StandaloneIisInput);
        var text = StandalonePowerShell.Run("Publisher.Grounding.ObserveStandaloneIis.ps1",
            payload, 30_000, "Standalone IIS observation failed; check IIS permissions.");
        var evidence = JsonSerializer.Deserialize(text, PublisherIisJson.Default.StandaloneIisObservation)
            ?? throw new InvalidDataException("IIS observer produced no evidence.");
        return evidence;
    });
}

internal sealed record StandaloneIisInput(string Root, StandaloneIisTargetInput[] Targets);
internal sealed record StandaloneIisTargetInput(string SiteName, string Path, int Port,
    string Scheme, string? CertificateThumbprint);
