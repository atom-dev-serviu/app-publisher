using LanguageExt;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// The Composition determines software identity; the operator supplies only
// operational parameters. No Profile or persisted desired-state registry.
public sealed record StandaloneInstallationPlan : DiscreteSpace<StandaloneInstallationPlan>,
    Transformable<StandaloneInstallationPlan.Input, StandaloneInstallationPlan>
{
    public readonly record struct Input(VersionedComposition Composition, DeploymentEnvironment Environment,
        WindowsInstallDirectory Root, LaboratoryPort FirstPort,
        Option<LocalHttpsCertificateReference> HttpsCertificate = default);

    public sealed record Target(CompositionApplication Application, ParticipantRevision Owner,
        string SiteName, WindowsInstallDirectory Destination, IisApplicationPoolReference Pool,
        ApplicationBaseAddress Address)
    {
        public Uri HealthAddress => new(new Uri(Address.Value), Application.Health.Value.TrimStart('/'));
    }

    private StandaloneInstallationPlan(Input input, Seq<Target> targets)
    {
        Composition = input.Composition;
        Environment = input.Environment;
        Root = input.Root;
        FirstPort = input.FirstPort;
        HttpsCertificate = input.HttpsCertificate;
        Targets = targets;
    }

    public VersionedComposition Composition { get; }
    public DeploymentEnvironment Environment { get; }
    public WindowsInstallDirectory Root { get; }
    public LaboratoryPort FirstPort { get; }
    public Option<LocalHttpsCertificateReference> HttpsCertificate { get; }
    public Seq<Target> Targets { get; }

    public static Fin<StandaloneInstallationPlan> Transform(Input input)
    {
        if (input.Composition is null || input.Environment is null || input.Root is null || input.FirstPort is null)
            return Error.New("Standalone installation requires verified source, environment, root and first port.");
        if ((long)input.FirstPort.Value + input.Composition.Topology.Applications.Count() - 1 > 65535)
            return Error.New("Consecutive standalone ports exceed 65535.");
        var targets = new List<Target>();
        var names = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        int port = input.FirstPort.Value;
        foreach (var app in input.Composition.Topology.Applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal))
        {
            var owners = input.Composition.Participants.Where(p =>
                app.Project.Value.StartsWith(p.Source.Path.Value + "/", StringComparison.Ordinal)).ToArray();
            if (owners.Length != 1)
            {
                errors.Add(app.Resource.Value + ": exactly one verified repository must own this application.");
                continue;
            }
            var owner = owners[0];
            var repository = owner.Source.Repository.Value;
            var name = repository[(repository.IndexOf('/') + 1)..];
            if (name.Length > 64 || !name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                errors.Add(app.Resource.Value + ": repository name is invalid for an IIS site.");
                continue;
            }
            if (!names.Add(name))
            {
                errors.Add(app.Resource.Value + ": duplicate IIS name '" + name + "'.");
                continue;
            }
            var target =
                from destination in WindowsInstallDirectory.Transform(new(input.Root.Value + "\\" + name))
                from pool in IisApplicationPoolReference.Transform(new(name))
                from address in ApplicationBaseAddress.Transform(new(input.HttpsCertificate.IsSome
                    ? $"https://localhost:{port}/" : $"http://127.0.0.1:{port}/"))
                select new Target(app, owner, name, destination, pool, address);
            target.Match(Succ: t => { targets.Add(t); return true; },
                Fail: e => { errors.Add(app.Resource.Value + ": " + e); return false; });
            port++;
        }
        if (errors.Count > 0) return Error.New(string.Join(System.Environment.NewLine, errors));
        return new StandaloneInstallationPlan(input, LanguageExt.Prelude.Seq<Target>(
            input.Composition.Topology.StartupOrder.Select(r =>
                targets.Single(t => t.Application.Resource == r)).ToArray()));
    }
}