using System.Collections.Immutable;
using System.Text.Json;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Publications;
using static Publisher.Grounding.FileProfileRegistry;

namespace Publisher.Grounding;

// Separate bounded format. The old journal assumes complete-Composition
// publication and must never decode a differential subset as a full install.
public sealed class FileDifferentialPublicationJournal(string root)
{
    private readonly string directory = Path.GetFullPath(root);

    public DifferentialJournalAlgebra CreateAlgebra() => new(
        () => IO.lift(Guid.NewGuid), () => IO.lift(() => DateTimeOffset.UtcNow),
        Create, Find, Advance, List);

    public IO<ImmutableArray<DifferentialPublicationAttempt>> List() => IO.lift(() =>
    {
        PrivateJournalDirectory.Ensure(directory, create: false);
        return Directory.Exists(directory) ? ReadHistory() : ImmutableArray<DifferentialPublicationAttempt>.Empty;
    });

    private string PathFor(PublicationAttemptId id) =>
        Path.Combine(directory, "diff-attempt-" + id.Value.ToString("N") + ".json");

    private static FileStream Lock(string path)
    {
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked differential journal lock is unsupported.");
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private ImmutableArray<DifferentialPublicationAttempt> ReadHistory()
    {
        var entries = ImmutableArray.CreateBuilder<DifferentialPublicationAttempt>();
        foreach (var path in Directory.EnumerateFiles(directory, "diff-attempt-*.json"))
        {
            var file = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(file["diff-attempt-".Length..], "N", out var guid))
                throw new InvalidDataException("Unrecognized differential journal identity.");
            entries.Add(Read(Require(PublicationAttemptId.Transform(new(guid)))));
        }
        return entries.ToImmutable();
    }

    private IO<bool> Create(DifferentialPublicationAttempt attempt) => IO.lift(() =>
    {
        if (attempt.CurrentState.Events.Any())
            throw new InvalidOperationException("Differential attempt creation requires an event-free manifest.");
        PrivateJournalDirectory.Ensure(directory, create: true);
        // SAME lock as FilePublicationJournal.Create. A process cannot open a
        // first-cut attempt between our old-history read and admission.
        using var gate = Lock(Path.Combine(directory, ".open.lock"));
        // We already hold the shared .open.lock; read initial snapshots directly.
        // The ordinary initial-only listing deliberately refuses unresolved differential histories.
        var old = new FilePublicationJournal(directory).ReadHistory();
        var differential = ReadHistory();
        _ = Require(DifferentialAttemptAdmission.Transform(new(attempt, old, differential)));
        return Write(attempt, overwrite: false);
    });

    private IO<Option<DifferentialPublicationAttempt>> Find(PublicationAttemptId id) => IO.lift(() =>
    {
        PrivateJournalDirectory.Ensure(directory, create: false);
        var path = PathFor(id);
        return File.Exists(path)
            ? LanguageExt.Prelude.Some(Read(id))
            : Option<DifferentialPublicationAttempt>.None;
    });

    private IO<bool> Advance(DifferentialPublicationAttempt expected, DifferentialPublicationAttempt next) => IO.lift(() =>
    {
        PrivateJournalDirectory.Ensure(directory, create: false);
        if (!DifferentialPublicationAttempt.Evolve(expected.CurrentState, next.CurrentState)
            .Match(Succ: x => x == next, Fail: _ => false))
            return false;
        var destination = PathFor(expected.CurrentState.Id);
        using var gate = Lock(destination + ".lock");
        if (!File.Exists(destination) || Read(expected.CurrentState.Id) != expected) return false;
        return Write(next, overwrite: true);
    });

    private bool Write(DifferentialPublicationAttempt attempt, bool overwrite)
    {
        var destination = PathFor(attempt.CurrentState.Id);
        if (File.Exists(destination) &&
            (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked differential journal record is unsupported.");
        var temp = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNew(temp, Encode(attempt), PublisherStorageJson.Default.DifferentialAttempt);
            try { File.Move(temp, destination, overwrite); }
            catch (IOException) when (!overwrite && File.Exists(destination)) { return false; }
            return true;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private DifferentialPublicationAttempt Read(PublicationAttemptId id)
    {
        var path = PathFor(id);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked differential journal record is unsupported.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var raw = JsonSerializer.Deserialize(stream, PublisherStorageJson.Strict.DifferentialAttempt)
            ?? throw new InvalidDataException("Empty differential attempt.");
        if (raw.Format != 2 || raw.Id != id.Value || raw.Manifest is null || raw.Events.IsDefault)
            throw new InvalidDataException("Unrecognized differential journal version, identity or event history.");
        var m = raw.Manifest;
        if (m.Workspace is null || m.Workspace.Source is null ||
            m.Bindings.IsDefault || m.Targets.IsDefault)
            throw new InvalidDataException("Incomplete differential source and target evidence.");

        var profile = Require(ProfileName.Transform(new(m.Profile)));
        var environment = Require(DeploymentEnvironment.Transform(new(m.Environment)));
        var repository = Require(RepositoryReference.Transform(new(m.Repository)));
        var tag = Require(PublicationTag.Transform(new(m.Tag)));
        var version = Require(ResolvedPublicationTag.Transform(new(repository, tag,
            [new(m.Tag, m.Workspace.Source.RootTagObject, m.Workspace.Source.RootCommit)])));
        var workspace = Require(PreparationWorkspace.Transform(new(version, m.Workspace)));
        var bindings = m.Bindings.Select(b => Require(DeploymentBinding.Transform(new(profile, environment,
            Require(ApplicationResourceReference.Transform(new(b.Resource))),
            Require(IisApplicationReference.Transform(new(b.Site, b.VirtualPath))),
            Require(ApplicationBaseAddress.Transform(new(b.Address))),
            Require(WindowsInstallDirectory.Transform(new(b.Destination))),
            Require(IisApplicationPoolReference.Transform(new(b.Pool))))))).ToImmutableArray();
        var set = Require(DeploymentBindingSet.Transform(new(profile, environment, workspace.Composition.Topology, bindings)));
        var targets = m.Targets.Select(t =>
        {
            var app = workspace.Composition.Topology.Applications.Single(a => a.Resource.Value == t.Resource);
            var binding = set.Bindings.Single(b => b.Resource == app.Resource);
            var identity = Require(InstallationIdentity.Transform(new(workspace.Composition, app, binding)));
            PublicationAttemptId? previous = t.PriorAttempt is null
                ? null : Require(PublicationAttemptId.Transform(new(t.PriorAttempt.Value)));
            var manifest = t.Files is null ? null : Require(ArtifactManifest.Transform(new(t.Files.Value)));
            return new DifferentialAttemptManifest.Target(app, identity,
                Require(DifferentialOperationKind.Transform(new(t.Operation))), t.RequiredCommit,
                previous, t.PriorCommit, manifest);
        }).ToImmutableArray();
        var accepted = Require(DifferentialAttemptManifest.Transform(new(workspace.Composition, set, workspace, targets)));
        var events = raw.Events.Select(e =>
        {
            var kind = Require(PublicationEventKind.Transform(new(e.Kind)));
            Option<ApplicationResourceReference> resource = e.Resource is null
                ? Option<ApplicationResourceReference>.None
                : LanguageExt.Prelude.Some(Require(ApplicationResourceReference.Transform(new(e.Resource))));
            return Require(PublicationEvent.Transform(new(kind, resource, e.ObservedAt)));
        }).ToImmutableArray();
        return Require(DifferentialPublicationAttempt.Transform(new(id, accepted, raw.OpenedAt, events)));
    }

    private static StoredAttempt Encode(DifferentialPublicationAttempt attempt)
    {
        var state = attempt.CurrentState;
        var m = state.Manifest;
        var source = m.Objective;
        var host = new AppHostObservation(source.Topology.Applications.Select(a =>
            new ApplicationDeclaration(a.Resource.Value, a.Project.Value, a.Health.Value,
                a.ApplicationWaits.Select(r => r.Value).ToImmutableArray(),
                a.InfrastructureWaits.Select(r => r.Value).ToImmutableArray())).ToImmutableArray());
        var observed = new VerifiedCompositionObservation(source.Version.TagObject.Value,
            source.Version.TargetObject.Value, host,
            source.Sources.Select(s => new GitlinkObservation(s.Path.Value, s.Repository.Value,
                s.Commit.Value, s.Commit.Value, s.Direct)).ToImmutableArray(),
            source.Participants.Select(p => new ParticipantTagObservation(p.Source.Path.Value,
                p.Tag.Value, p.TagObject.Value, p.Source.Commit.Value)).ToImmutableArray());
        var workspace = new SourceWorkspaceObservation(m.Workspace.Id.Value, m.Workspace.Directory.Value, observed);
        var stored = new StoredDifferentialManifest(m.Bindings.Profile.Value, m.Bindings.Environment.Value,
            source.Version.Repository.Value, source.Version.Tag.Value, workspace,
            m.Bindings.Bindings.Select(b => new FilePublicationJournal.StoredPublicationBinding(
                b.Resource.Value, b.Application.SiteName, b.Application.VirtualPath, b.Address.Value,
                b.Destination.Value, b.Pool.Value)).ToImmutableArray(),
            m.Targets.Select(t => new StoredDifferentialTarget(t.Application.Resource.Value, t.Operation.Value,
                t.RequiredCommit, t.PriorAttempt?.Value, t.PriorCommit, t.Artifact is null ? null :
                    t.Artifact.Files.Select(f => new ArtifactFileObservation(f.RelativePath, f.Sha256, f.Length))
                        .ToImmutableArray())).ToImmutableArray());
        return new StoredAttempt(2, state.Id.Value, state.OpenedAt, stored,
            state.Events.Select(e => new FilePublicationJournal.StoredEvent(e.Kind.Value,
                e.Resource.Match<string?>(Some: r => r.Value, None: () => null),
                e.ObservedAt)).ToImmutableArray());
    }

    internal sealed record StoredAttempt(int Format, Guid Id, DateTimeOffset OpenedAt,
        StoredDifferentialManifest Manifest, ImmutableArray<FilePublicationJournal.StoredEvent> Events);
    internal sealed record StoredDifferentialManifest(string Profile, string Environment, string Repository,
        string Tag, SourceWorkspaceObservation Workspace,
        ImmutableArray<FilePublicationJournal.StoredPublicationBinding> Bindings,
        ImmutableArray<StoredDifferentialTarget> Targets);
    internal sealed record StoredDifferentialTarget(string Resource, string Operation, string RequiredCommit,
        Guid? PriorAttempt, string? PriorCommit, ImmutableArray<ArtifactFileObservation>? Files);
}
