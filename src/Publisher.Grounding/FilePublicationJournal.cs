using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Publications;
using Publisher.Work.Publications.Features;
using static Publisher.Grounding.FileProfileRegistry;

namespace Publisher.Grounding;

// The store holds a full immutable snapshot and advances it by compare-and-replace.
// A successful return follows Flush(true) and same-volume rename. It is not a
// database transaction, a tamper-proof audit log or a power-loss guarantee.
public sealed class FilePublicationJournal(string root)
{
    private readonly string directory = Path.GetFullPath(root);
    public PublicationJournalAlgebra CreateAlgebra() => new(
        () => IO.lift(Guid.NewGuid), () => IO.lift(() => DateTimeOffset.UtcNow), Create, Find, Advance);

    public ListPublicationAttempts.Algebra CreateListingAlgebra() => new ListingAlgebra(this);

    private sealed class ListingAlgebra(FilePublicationJournal journal) : ListPublicationAttempts.Algebra
    {
        public IO<ImmutableArray<PublicationAttempt>> List() => IO.lift(() =>
        {
            journal.CheckRoot(false);
            if (!Directory.Exists(journal.directory)) return ImmutableArray<PublicationAttempt>.Empty;
            // Until the existing planner can reconstruct successful differential
            // installations, never silently treat that history as absent.
            var differential = new FileDifferentialPublicationJournal(journal.directory).List().Run();
            if (differential.Any(a => !a.RecoveryVerified))
                throw new InvalidOperationException("An unresolved or successful differential journal exists; reconcile it before initial-only planning.");
            return journal.ReadHistory();
        });
    }

    private string PathFor(PublicationAttemptId id) => Path.Combine(directory, "attempt-" + id.Value.ToString("N") + ".json");

    private void CheckRoot(bool create) => PrivateJournalDirectory.Ensure(directory, create);

    private FileStream Lock(string path)
    {
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked journal lock is unsupported.");
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal ImmutableArray<PublicationAttempt> ReadHistory()
    {
        var attempts = ImmutableArray.CreateBuilder<PublicationAttempt>();
        foreach (var path in Directory.EnumerateFiles(directory, "attempt-*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(name["attempt-".Length..], "N", out var id))
                throw new InvalidDataException("Unexpected publication journal identity.");
            attempts.Add(Read(Require(PublicationAttemptId.Transform(new(id)))));
        }
        return attempts.ToImmutable();
    }

    private IO<bool> Create(PublicationAttempt attempt) => IO.lift(() =>
    {
        if (attempt.CurrentState.Events.Any()) throw new InvalidOperationException("A new journal must start before any effect.");
        if (!attempt.CurrentState.Manifest.IisStatusAbsolved && !attempt.CurrentState.Manifest.ConfigurationHandoffRequired)
            throw new InvalidOperationException("New coordinated attempts must require owner configuration handoff.");
        CheckRoot(true);
        using var gate = Lock(Path.Combine(directory, ".open.lock"));
        if (new FileDifferentialPublicationJournal(directory).List().Run().Any(a => !a.RecoveryVerified))
            throw new InvalidOperationException("Differential publication history must be reconciled before opening a first-cut attempt.");
        _ = Require(InitialAttemptAdmission.Transform(new(attempt, ReadHistory())));
        return Write(attempt, overwrite: false);
    });

    private IO<Option<PublicationAttempt>> Find(PublicationAttemptId id) => IO.lift(() =>
    {
        CheckRoot(false);
        var path = PathFor(id);
        return File.Exists(path) ? LanguageExt.Prelude.Some(Read(id)) : Option<PublicationAttempt>.None;
    });

    private IO<bool> Advance(PublicationAttempt expected, PublicationAttempt proposed) => IO.lift(() =>
    {
        CheckRoot(false);
        if (!PublicationAttempt.Evolve(expected.CurrentState, proposed.CurrentState)
            .Match(Succ: next => next == proposed, Fail: _ => false)) return false;
        var destination = PathFor(expected.CurrentState.Id);
        var gatePath = destination + ".lock";
        using var gate = Lock(gatePath);
        if (!File.Exists(destination) || Read(expected.CurrentState.Id) != expected) return false;
        return Write(proposed, overwrite: true);
    });

    private bool Write(PublicationAttempt attempt, bool overwrite)
    {
        var destination = PathFor(attempt.CurrentState.Id);
        if (File.Exists(destination) && (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked journal file is unsupported.");
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNew(temp, Encode(attempt), PublisherStorageJson.Default.Attempt);
            try { File.Move(temp, destination, overwrite); }
            catch (IOException) when (!overwrite && File.Exists(destination)) { return false; }
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private PublicationAttempt Read(PublicationAttemptId id)
    {
        var path = PathFor(id);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked journal file is unsupported.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var raw = JsonSerializer.Deserialize(stream, PublisherStorageJson.Strict.Attempt) ?? throw new InvalidDataException("Empty publication journal.");
        if (raw.Format != 1 || raw.Id != id.Value || raw.Manifest is null || raw.Events.IsDefault)
            throw new InvalidDataException("Publication journal identity or format mismatch.");
        var manifest = DecodeManifest(raw.Manifest);
        var events = raw.Events.Select(e =>
        {
            var kind = Require(PublicationEventKind.Transform(new(e.Kind)));
            Option<ApplicationResourceReference> resource = e.Resource is null ? Option<ApplicationResourceReference>.None :
                LanguageExt.Prelude.Some(Require(ApplicationResourceReference.Transform(new(e.Resource))));
            return Require(PublicationEvent.Transform(new(kind, resource, e.ObservedAt)));
        }).ToImmutableArray();
        return Require(PublicationAttempt.Transform(new(id, manifest, raw.OpenedAt, events)));
    }

    private static StoredAttempt Encode(PublicationAttempt attempt)
    {
        var state = attempt.CurrentState;
        var manifest = state.Manifest;
        var preparation = manifest.Preparation;
        var source = preparation.Workspace.Composition;
        var topology = new AppHostObservation(source.Topology.Applications.Select(a =>
            new ApplicationDeclaration(a.Resource.Value, a.Project.Value, a.Health.Value,
                a.ApplicationWaits.Select(r => r.Value).ToImmutableArray(),
                a.InfrastructureWaits.Select(r => r.Value).ToImmutableArray())).ToImmutableArray());
        var sourceObservation = new VerifiedCompositionObservation(source.Version.TagObject.Value, source.Version.TargetObject.Value, topology,
            source.Sources.Select(s => new GitlinkObservation(s.Path.Value, s.Repository.Value, s.Commit.Value, s.Commit.Value, s.Direct)).ToImmutableArray(),
            source.Participants.Select(p => new ParticipantTagObservation(p.Source.Path.Value, p.Tag.Value, p.TagObject.Value, p.Source.Commit.Value)).ToImmutableArray());
        var stored = new StoredManifest(manifest.Bindings.Profile.Value, manifest.Bindings.Environment.Value,
            source.Version.Repository.Value, source.Version.Tag.Value,
            new SourceWorkspaceObservation(preparation.Workspace.Id.Value, preparation.Workspace.Directory.Value, sourceObservation),
            manifest.Bindings.Bindings.Select(b => new StoredPublicationBinding(b.Resource.Value, b.Application.SiteName, b.Application.VirtualPath,
                b.Address.Value, b.Destination.Value, b.Pool.Value)).ToImmutableArray(),
            preparation.Applications.Select(a => new ArtifactObservation(a.Application.Resource.Value, a.Directory.Value, a.Environment.Value,
                a.Manifest.Files.Select(f => new ArtifactFileObservation(f.RelativePath, f.Sha256, f.Length)).ToImmutableArray())).ToImmutableArray(), manifest.IisStatusAbsolved, manifest.ConfigurationHandoffRequired);
        return new StoredAttempt(1, state.Id.Value, state.OpenedAt, stored, state.Events.Select(e =>
            new StoredEvent(e.Kind.Value, e.Resource.Match<string?>(Some: r => r.Value, None: () => null), e.ObservedAt)).ToImmutableArray());
    }

    private static PublicationAttemptManifest DecodeManifest(StoredManifest raw)
    {
        if (raw.Workspace is null || raw.Workspace.Source is null || raw.Bindings.IsDefault || raw.Artifacts.IsDefault)
            throw new InvalidDataException("Incomplete publication manifest evidence.");
        var profile = Require(ProfileName.Transform(new(raw.Profile)));
        var environment = Require(DeploymentEnvironment.Transform(new(raw.Environment)));
        var repository = Require(RepositoryReference.Transform(new(raw.Repository)));
        var tag = Require(PublicationTag.Transform(new(raw.Tag)));
        // Reconstruct recorded source evidence only. This is NOT a new remote latest check.
        var version = Require(ResolvedPublicationTag.Transform(new(repository, tag,
            [new(raw.Tag, raw.Workspace.Source.RootTagObject, raw.Workspace.Source.RootCommit)])));
        var workspace = Require(PreparationWorkspace.Transform(new(version, raw.Workspace)));
        var bindings = raw.Bindings.Select(b => Require(DeploymentBinding.Transform(new(profile, environment,
            Require(ApplicationResourceReference.Transform(new(b.Resource))),
            Require(IisApplicationReference.Transform(new(b.Site, b.VirtualPath))),
            Require(ApplicationBaseAddress.Transform(new(b.Address))),
            Require(WindowsInstallDirectory.Transform(new(b.Destination))),
            Require(IisApplicationPoolReference.Transform(new(b.Pool))))))).ToImmutableArray();
        var set = Require(DeploymentBindingSet.Transform(new(profile, environment, workspace.Composition.Topology, bindings)));
        var prepared = raw.Artifacts.Select(a => Require(PreparedApplication.Transform(new(workspace,
            workspace.Composition.Topology.Applications.Single(app => app.Resource.Value == a.Resource), environment, a)))).ToImmutableArray();
        var preparation = Require(PreparedComposition.Transform(new(workspace, environment, prepared)));
        return Require(PublicationAttemptManifest.Transform(new(set, preparation, raw.IisStatusAbsolved, raw.ConfigurationHandoffRequired)));
    }

    internal sealed record StoredAttempt(int Format, Guid Id, DateTimeOffset OpenedAt, StoredManifest Manifest, ImmutableArray<StoredEvent> Events);
    internal sealed record StoredManifest(string Profile, string Environment, string Repository, string Tag,
        SourceWorkspaceObservation Workspace, ImmutableArray<StoredPublicationBinding> Bindings, ImmutableArray<ArtifactObservation> Artifacts, bool IisStatusAbsolved = false, bool ConfigurationHandoffRequired = false);
    internal sealed record StoredPublicationBinding(string Resource, string Site, string VirtualPath, string Address, string Destination, string Pool);
    internal sealed record StoredEvent(string Kind, string? Resource, DateTimeOffset ObservedAt);
}
