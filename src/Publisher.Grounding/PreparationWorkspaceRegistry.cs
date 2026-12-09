using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Process-local ownership registry. A caller cannot grant itself write access
// by constructing a path or guessing an arbitrary workspace reference.
public sealed class PreparationWorkspaceRegistry
{
    private readonly Func<ResolvedPublicationTag, TaggedCompositionInspector.OwnedCheckout> acquire;
    private readonly Dictionary<Guid, TaggedCompositionInspector.OwnedCheckout> owned = new();

    public PreparationWorkspaceRegistry(string? token = null, bool useGitCredentialManager = false, PublisherToolchain? tools = null) :
        this(new TaggedCompositionInspector(token, useGitCredentialManager, tools).Acquire) { }
    private PreparationWorkspaceRegistry(Func<ResolvedPublicationTag, TaggedCompositionInspector.OwnedCheckout> acquire) =>
        this.acquire = acquire;

    public static PreparationWorkspaceRegistry ForFixture(IReadOnlyDictionary<string, string> repositories) =>
        new(version => TaggedCompositionInspector.AcquireFixture(version, repositories));

    public IO<SourceWorkspaceObservation> Acquire(ResolvedPublicationTag version) => IO.lift(() =>
    {
        var checkout = acquire(version);
        var id = Guid.NewGuid();
        owned.Add(id, checkout);
        return new SourceWorkspaceObservation(id, checkout.Workspace.FullName, checkout.Observation);
    });

    public IO<OperationalConfigurationDeclaration> ReadOperationalConfiguration(PreparationWorkspace workspace) => IO.lift(() =>
    {
        var checkout = RequireOwned(workspace);
        if (checkout.Observation.RootCommit != workspace.Composition.Version.TargetObject.Value ||
            checkout.ConfigurationJson is null)
            throw new InvalidDataException("The staged version has no captured publication-configuration.json contract.");
        return OperationalConfigurationFile.Parse(checkout.ConfigurationJson);
    });

    internal TaggedCompositionInspector.OwnedCheckout RequireOwned(PreparationWorkspace workspace)
    {
        if (!owned.TryGetValue(workspace.Id.Value, out var checkout) || checkout.Workspace.FullName != workspace.Directory.Value)
            throw new InvalidOperationException("Workspace is not owned by this preparation runtime.");
        checkout.Lease.RequireMapping();
        return checkout;
    }

    // Translate owned virtual paths for presentation after process exit.
    // The physical path is evidence for inspection, not deployment authority.
    public string PhysicalPath(PreparationWorkspace workspace, string virtualPath)
    {
        var checkout = RequireOwned(workspace);
        var relative = Path.GetRelativePath(checkout.Workspace.FullName, virtualPath);
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("Path is not within the owned preparation workspace.");
        return Path.GetFullPath(Path.Combine(checkout.Lease.PhysicalPath, relative));
    }

    // Remove only the workspace identified by the accepted evidence, not all
    // other preparations that happen to belong to this runtime.
    internal void DeleteOwnedWorkspace(PreparationWorkspace workspace)
    {
        var checkout = RequireOwned(workspace);
        checkout.Lease.Delete();
        owned.Remove(workspace.Id.Value);
    }

    internal string[] PhysicalWorkspacePaths() => owned.Values
        .Select(checkout => checkout.Lease.PhysicalPath).ToArray();

    internal void ReleaseOwnedMappings()
    {
        var failed = false;
        foreach (var checkout in owned.Values)
            try { checkout.Lease.ReleaseMapping(); }
            catch { failed = true; }
        if (failed) throw new IOException("One or more owned virtual mappings could not be released.");
    }

    // Explicit cleanup of only the workspaces created by this instance.
    public void DeleteOwnedWorkspaces()
    {
        foreach (var checkout in owned.Values) checkout.Lease.Delete();
        owned.Clear();
    }
}
