using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A new, local, Staging-only IIS layout derived from a verified tagged source.
// It does not authorize deployment or claim that any resource already exists.
public sealed record LaboratoryProfilePlan : DiscreteSpace<LaboratoryProfilePlan>,
    Transformable<LaboratoryProfilePlan.Input, LaboratoryProfilePlan>
{
    public readonly record struct Input(Profile Profile, VersionedComposition Composition,
        WindowsInstallDirectory Root, LaboratoryPort FirstPort, Option<LocalHttpsCertificateReference> HttpsCertificate = default);

    private LaboratoryProfilePlan(Input input, Seq<PlannedApplication> targets, DeploymentBindingSet bindings)
    {
        Profile = input.Profile;
        Composition = input.Composition;
        Root = input.Root;
        FirstPort = input.FirstPort;
        HttpsCertificate = input.HttpsCertificate;
        Targets = targets;
        Bindings = bindings;
    }

    public Profile Profile { get; }
    public VersionedComposition Composition { get; }
    public WindowsInstallDirectory Root { get; }
    public LaboratoryPort FirstPort { get; }
    public Option<LocalHttpsCertificateReference> HttpsCertificate { get; }
    public Seq<PlannedApplication> Targets { get; }
    public DeploymentBindingSet Bindings { get; }

    public static Fin<LaboratoryProfilePlan> Transform(Input input)
    {
        if (input.Profile is null || input.Composition is null || input.Root is null || input.FirstPort is null)
            return Error.New("Laboratory profile, verified Composition, new root and first port are required.");
        if (input.Profile.Environments.Count() != 1 || !input.Profile.Environments.Any(e => e == DeploymentEnvironment.Staging))
            return Error.New("Laboratory bootstrap requires a Staging-only profile.");
        if (input.Profile.Repository != input.Composition.Version.Repository)
            return Error.New("Laboratory profile and verified source refer to different repositories.");
        if (input.Root.Value[3..].Split('\\').Any(p => p.Any(c => c is '[' or ']' or '`')))
            return Error.New("Laboratory root must not use Windows device names, short-path aliases or wildcard syntax.");
        if ((long)input.FirstPort.Value + input.Composition.Topology.Applications.Count() - 1 > 65535)
            return Error.New("The consecutive laboratory ports exceed 65535.");

        var targets = new List<PlannedApplication>();
        var errors = new List<string>();
        // The GitHub owner/name identity is verified by VersionedComposition.
        // Use the repository's short name for the IIS site/pool, not the
        // laboratory profile or the AppHost resource. Reject ambiguous short
        // names rather than treating unrelated deployments as reusable.
        var names = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int port = input.FirstPort.Value;
        foreach (var application in input.Composition.Topology.Applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal))
        {
            var owners = input.Composition.Participants.Where(participant =>
                application.Project.Value.StartsWith(participant.Source.Path.Value + "/", StringComparison.Ordinal)).ToArray();
            if (owners.Length != 1)
            {
                errors.Add(application.Resource.Value + ": application must have exactly one verified repository owner.");
                continue;
            }
            var repository = owners[0].Source.Repository.Value;
            var name = repository[(repository.IndexOf('/') + 1)..];
            if (name.Length > 64 || !name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            {
                errors.Add(application.Resource.Value + ": repository name cannot be used as an IIS site or pool name (allowed: lowercase letters, digits and hyphens; maximum 64 characters).");
                continue;
            }
            if (!names.Add(name))
            {
                errors.Add(application.Resource.Value + ": duplicate IIS name '" + name +
                    "' derived from repository " + repository + ". Distinct applications or owners must not share one site/pool.");
                continue;
            }
            var path = input.Root.Value + "\\app-" + application.Resource.Value;
            var target =
                from iis in IisApplicationReference.Transform(new(name, "/"))
                from pool in IisApplicationPoolReference.Transform(new(name))
                from address in ApplicationBaseAddress.Transform(new(input.HttpsCertificate.IsSome ? $"https://localhost:{port}/" : $"http://127.0.0.1:{port}/"))
                from directory in WindowsInstallDirectory.Transform(new(path))
                from binding in DeploymentBinding.Transform(new(input.Profile.Name, DeploymentEnvironment.Staging, application.Resource, iis, address, directory, pool))
                from accepted in PlannedApplication.Transform(new(application, binding, directory, pool))
                select accepted;
            target.Match(Succ: v => { targets.Add(v); return true; },
                Fail: e => { errors.Add($"{application.Resource.Value}: {e}"); return false; });
            port++;
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));

        return DeploymentBindingSet.Transform(new(input.Profile.Name, DeploymentEnvironment.Staging, input.Composition.Topology,
            targets.Select(t => t.Binding).ToImmutableArray())).Map(bindings =>
                new LaboratoryProfilePlan(input, LanguageExt.Prelude.Seq<PlannedApplication>(targets.ToArray()), bindings));
    }

}
