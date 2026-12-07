using System.Text.Json;
using System.Text.Json.Serialization;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Explicit metadata keeps the existing persisted formats usable with or without
// reflection. Storage uses PascalCase, input contracts use strict camelCase.
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata, WriteIndented = true)]
[JsonSerializable(typeof(FileProfileRegistry.StoredProfile), TypeInfoPropertyName = "Profile")]
[JsonSerializable(typeof(FileBindingRegistry.StoredEnvironment), TypeInfoPropertyName = "Environment")]
[JsonSerializable(typeof(FilePublicationJournal.StoredAttempt), TypeInfoPropertyName = "Attempt")]
[JsonSerializable(typeof(FileDifferentialPublicationJournal.StoredAttempt), TypeInfoPropertyName = "DifferentialAttempt")]
internal partial class PublisherStorageJson : JsonSerializerContext
{
    internal static PublisherStorageJson Strict { get; } = new(new JsonSerializerOptions
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    });
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(ProfileGenerationInput))]
[JsonSerializable(typeof(OperationalConfigurationDeclaration))]
internal partial class PublisherInputJson : JsonSerializerContext
{
}

internal sealed record LaboratoryIisSite(string Name, string Pool, string Path, int Port);
internal sealed record LaboratoryIisInput(string Root, string? CertificateThumbprint, LaboratoryIisSite[] Sites);
internal sealed record IsolatedIisInput(string Site, string Pool, string Path, int Port, string Scheme,
    bool Stopped, bool RequireWorker);

// Dedicated, source-generated contracts for init. The shipped CLI disables
// reflection-based JSON serialization, including anonymous object metadata.
internal sealed record SingleServicePortSelectionInput(string Root, string Name, int FirstPort);
internal sealed record SingleServiceProvisionSite(string Name, string Pool, string Path, int Port);
internal sealed record SingleServiceProvisionInput(string Root, string? CertificateThumbprint,
    SingleServiceProvisionSite[] Sites);
internal sealed record SingleServiceFinalizeTarget(string SiteName, string Path, int Port,
    string Scheme, string? CertificateThumbprint);
internal sealed record SingleServiceFinalizeInput(string Root, SingleServiceFinalizeTarget[] Targets);

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(SingleServicePortSelectionInput))]
[JsonSerializable(typeof(SingleServiceProvisionInput))]
[JsonSerializable(typeof(SingleServiceFinalizeInput))]
[JsonSerializable(typeof(LaboratoryIisInput))]
[JsonSerializable(typeof(IsolatedIisInput))]
[JsonSerializable(typeof(StandaloneIisInput))]
[JsonSerializable(typeof(StandaloneProvisionInput))]
[JsonSerializable(typeof(StandaloneIisObservation))]
internal partial class PublisherIisJson : JsonSerializerContext
{
}
