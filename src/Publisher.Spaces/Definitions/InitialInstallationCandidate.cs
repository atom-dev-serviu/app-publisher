using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Read-only initial-installation plan candidate. It is not deployment
// authorization; DB, configuration, permissions and artifact capacity remain
// separate checks at the corresponding execution boundary.
public sealed record InitialInstallationCandidate : DiscreteSpace<InitialInstallationCandidate>,
    Transformable<InitialInstallationCandidate.Input, InitialInstallationCandidate>
{
    public readonly record struct Input(VersionedComposition Composition, DeploymentBindingSet Bindings,
        IisEnvironmentObservation Observation, bool AbsolveIisStatus = false);

    private InitialInstallationCandidate(VersionedComposition composition, DeploymentBindingSet bindings,
        Seq<PlannedApplication> applications, bool iisStatusAbsolved = false)
    {
        Composition = composition;
        Bindings = bindings;
        Applications = applications;
        IisStatusAbsolved = iisStatusAbsolved;
    }
    public VersionedComposition Composition { get; }
    public DeploymentBindingSet Bindings { get; }
    public Seq<PlannedApplication> Applications { get; }
    public bool IisStatusAbsolved { get; }

    public static Fin<InitialInstallationCandidate> Transform(Input input)
    {
        if (input.Composition is null || input.Bindings is null || input.Observation is null ||
            input.Composition.Topology != input.Bindings.Topology ||
            input.Observation.Targets.IsDefault || input.Observation.VirtualDirectories.IsDefault)
            return Error.New("Plan inputs do not describe the same observed Composition.");
        if (!input.Observation.DotnetSdkAvailable) return Error.New("No .NET SDK was observed.");
        if (input.AbsolveIisStatus) return WithoutIis(input);
        if (!input.Observation.ManualDestinations.IsDefault)
            return Error.New("Manual physical evidence cannot substitute for IIS verification without explicit absolution.");
        var targets = input.Observation.Targets;
        var resources = input.Bindings.Bindings.Select(b => b.Resource.Value).ToHashSet(StringComparer.Ordinal);
        if (targets.Select(x => x.Resource).Distinct(StringComparer.Ordinal).Count() != targets.Length ||
            !resources.SetEquals(targets.Select(x => x.Resource)))
            return Error.New("IIS observation must cover the entire target set.");
        if (input.Observation.VirtualDirectories.Select(v => v.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != input.Observation.VirtualDirectories.Length)
            return Error.New("Ambiguous IIS virtual-directory observation.");

        var applications = new List<PlannedApplication>();
        var errors = new List<string>();
        foreach (var resource in input.Composition.Topology.StartupOrder)
        {
            var app = input.Composition.Topology.Applications.Single(a => a.Resource == resource);
            var binding = input.Bindings.Bindings.Single(b => b.Resource == resource);
            var target = targets.Single(t => t.Resource == resource.Value);
            var expectedName = binding.Application.SiteName + binding.Application.VirtualPath;
            var expectedVdir = expectedName.EndsWith('/') ? expectedName : expectedName + "/";
            if (!target.AppName.Equals(expectedName, StringComparison.OrdinalIgnoreCase) ||
                !target.RootVdirName.Equals(expectedVdir, StringComparison.OrdinalIgnoreCase))
            { errors.Add(resource.Value + ": observed IIS identity differs from the binding."); continue; }
            if (!target.DirectoryExists || !target.DirectoryEmpty || target.Linked || target.FreeBytes <= 0)
            { errors.Add(resource.Value + ": initial destination must be prepared, empty, unlinked and on a volume with free space."); continue; }
            if (target.PoolMembers.IsDefault || target.PoolMembers.Length != 1 ||
                !target.PoolMembers[0].Equals(expectedName, StringComparison.OrdinalIgnoreCase))
            { errors.Add(resource.Value + ": first cut requires a dedicated existing application pool."); continue; }
            var roots = input.Observation.VirtualDirectories.Where(v => v.Name.Equals(expectedVdir, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (roots.Length != 1 || !roots[0].PhysicalPath.Equals(target.PhysicalPath, StringComparison.OrdinalIgnoreCase))
            { errors.Add(resource.Value + ": root virtual directory evidence is inconsistent."); continue; }
            if (!binding.Destination.Value.Equals(target.PhysicalPath, StringComparison.OrdinalIgnoreCase) ||
                !binding.Pool.Value.Equals(target.ApplicationPool, StringComparison.OrdinalIgnoreCase))
            { errors.Add(resource.Value + ": observed physical directory or pool differs from the authorized profile."); continue; }
            var planned = PlannedApplication.Transform(new(app, binding, binding.Destination, binding.Pool));
            planned.Match(Succ: p => { applications.Add(p); return true; },
                Fail: e => { errors.Add($"{resource.Value}: {e}"); return false; });
        }
        if (errors.Count != 0) return Error.New(string.Join(Environment.NewLine, errors));

        for (int i = 0; i < applications.Count; i++)
        {
            var a = applications[i];
            for (int j = i + 1; j < applications.Count; j++)
                if (a.Destination.ContainsOrEquals(applications[j].Destination.Value) ||
                    applications[j].Destination.ContainsOrEquals(a.Destination.Value))
                    return Error.New("Installation destinations overlap.");
            var name = a.Binding.Application.SiteName + a.Binding.Application.VirtualPath;
            var vdir = name.EndsWith('/') ? name : name + "/";
            if (input.Observation.VirtualDirectories.Any(v =>
                    !v.Name.Equals(vdir, StringComparison.OrdinalIgnoreCase) && a.Destination.ContainsOrEquals(v.PhysicalPath)))
                return Error.New("Installation destination contains or equals another IIS virtual directory.");
        }

        if (applications.Select(a => a.Pool.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() != applications.Count)
            return Error.New("Installation applications share an application pool.");

        return new InitialInstallationCandidate(input.Composition, input.Bindings,
            LanguageExt.Prelude.Seq<PlannedApplication>(applications.ToArray()));
    }

    private static Fin<InitialInstallationCandidate> WithoutIis(Input input)
    {
        var observed = input.Observation.ManualDestinations;
        if (observed.IsDefault || !input.Observation.Targets.IsEmpty || !input.Observation.VirtualDirectories.IsEmpty ||
            observed.Any(t => t is null) ||
            observed.Select(t => t.Resource).Distinct(StringComparer.Ordinal).Count() != observed.Length ||
            !input.Bindings.Bindings.Select(b => b.Resource.Value).ToHashSet(StringComparer.Ordinal)
                .SetEquals(observed.Select(t => t.Resource)))
            return Error.New("Manual mode requires complete physical evidence, not substituted IIS observations.");
        var applications = new List<PlannedApplication>();
        var errors = new List<string>();
        foreach (var resource in input.Composition.Topology.StartupOrder)
        {
            var binding = input.Bindings.Bindings.Single(b => b.Resource == resource);
            var target = observed.Single(t => t.Resource == resource.Value);
            if (!binding.Destination.Value.Equals(target.PhysicalPath, StringComparison.OrdinalIgnoreCase) ||
                !target.DirectoryExists || !target.DirectoryEmpty || target.Linked || target.FreeBytes <= 0)
            {
                errors.Add(resource.Value + ": authorized destination must exist, be empty, unlinked and have free space.");
                continue;
            }
            PlannedApplication.Transform(new(input.Composition.Topology.Applications.Single(a => a.Resource == resource),
                binding, binding.Destination, binding.Pool)).Match(
                    Succ: p => { applications.Add(p); return true; },
                    Fail: e => { errors.Add(resource.Value + ": " + e); return false; });
        }
        return errors.Count == 0
            ? Fin.Succ(new InitialInstallationCandidate(input.Composition, input.Bindings,
                LanguageExt.Prelude.Seq<PlannedApplication>(applications.ToArray()), true))
            : Fin.Fail<InitialInstallationCandidate>(Error.New(string.Join(Environment.NewLine, errors)));
    }
}
