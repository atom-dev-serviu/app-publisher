using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Identity of one physical/operational installation, independent of the
// Composition and profile which happened to require it.
public sealed record InstallationIdentity : DiscreteSpace<InstallationIdentity>,
    Transformable<InstallationIdentity.Input, InstallationIdentity>
{
    public readonly record struct Input(VersionedComposition Composition,
        CompositionApplication Application, DeploymentBinding Binding);

    private InstallationIdentity(string ownerRepository, string ownerProject,
        string environment, string site, string virtualPath, string destination,
        string pool, string address)
    {
        OwnerRepository = ownerRepository;
        OwnerProject = ownerProject;
        Environment = environment;
        Site = site;
        VirtualPath = virtualPath;
        Destination = destination;
        Pool = pool;
        Address = address;
    }

    public string OwnerRepository { get; }
    public string OwnerProject { get; }
    public string Environment { get; }
    public string Site { get; }
    public string VirtualPath { get; }
    public string Destination { get; }
    public string Pool { get; }
    public string Address { get; }

    public bool SharesOperationalTarget(InstallationIdentity other) =>
        Environment == other.Environment &&
        (Destination == other.Destination ||
         (Site == other.Site && VirtualPath == other.VirtualPath) ||
         Pool == other.Pool);

    public static Fin<InstallationIdentity> Transform(Input input)
    {
        if (input.Composition is null || input.Application is null || input.Binding is null ||
            input.Application.Resource != input.Binding.Resource ||
            !input.Composition.Topology.Applications.Any(a => a == input.Application))
            return Error.New("An installation identity needs a versioned application and its exact authorized binding.");

        var sources = input.Composition.Participants
            .Where(p => input.Application.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal))
            .ToArray();
        if (sources.Length != 1)
            return Error.New("The published project must have exactly one direct owning participant.");

        var owner = sources[0];
        var relativeProject = input.Application.Project.Value[(owner.Source.Path.Value.Length + 1)..];
        if (string.IsNullOrWhiteSpace(relativeProject))
            return Error.New("The owning project path cannot be empty.");

        // Physical IIS identities are case-insensitive on the supported Windows target.
        // Tag, commit, profile and AppHost alias are intentionally NOT identity.
        return new InstallationIdentity(owner.Source.Repository.Value.ToUpperInvariant(),
            relativeProject.ToUpperInvariant(), input.Binding.Environment.Value.ToUpperInvariant(),
            input.Binding.Application.SiteName.ToUpperInvariant(),
            input.Binding.Application.VirtualPath.ToUpperInvariant(),
            input.Binding.Destination.Value.ToUpperInvariant(),
            input.Binding.Pool.Value.ToUpperInvariant(),
            input.Binding.Address.Value.ToUpperInvariant());
    }
}
