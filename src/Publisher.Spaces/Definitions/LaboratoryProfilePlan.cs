using System.Collections.Immutable;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A new, local, Staging-only IIS layout derived from a verified tagged source.
// It does not authorize deployment or claim that any resource already exists.
public sealed record LaboratoryProfilePlan : DiscreteSpace<LaboratoryProfilePlan>,
    Transformable<LaboratoryProfilePlan.Input, LaboratoryProfilePlan>
{
    public readonly record struct Input(Profile Profile, VersionedComposition Composition,
        WindowsInstallDirectory Root, LaboratoryPort FirstPort);

    private LaboratoryProfilePlan(Input input, Seq<PlannedApplication> targets, DeploymentBindingSet bindings)
    {
        Profile = input.Profile;
        Composition = input.Composition;
        Root = input.Root;
        FirstPort = input.FirstPort;
        Targets = targets;
        Bindings = bindings;
    }

    public Profile Profile { get; }
    public VersionedComposition Composition { get; }
    public WindowsInstallDirectory Root { get; }
    public LaboratoryPort FirstPort { get; }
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
        if (input.Root.Value[3..].Split('\\').Any(p => p.Any(c => c is '~' or '[' or ']' or '`') || IsDeviceName(p)))
            return Error.New("Laboratory root must not use Windows device names, short-path aliases or wildcard syntax.");
        if ((long)input.FirstPort.Value + input.Composition.Topology.Applications.Count() - 1 > 65535)
            return Error.New("The consecutive laboratory ports exceed 65535.");

        var targets = new List<PlannedApplication>();
        var errors = new List<string>();
        int port = input.FirstPort.Value;
        foreach (var application in input.Composition.Topology.Applications.OrderBy(a => a.Resource.Value, StringComparer.Ordinal))
        {
            string name = $"AppPublisher-Lab-{input.Profile.Name.Value}-{application.Resource.Value}";
            if (name.Length > 64)
            {
                errors.Add(application.Resource.Value + ": generated IIS name exceeds the laboratory limit of 64 characters.");
                continue;
            }
            var path = input.Root.Value + "\\app-" + application.Resource.Value;
            var target =
                from iis in IisApplicationReference.Transform(new(name, "/"))
                from pool in IisApplicationPoolReference.Transform(new(name))
                from address in ApplicationBaseAddress.Transform(new($"http://127.0.0.1:{port}/"))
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

    private static bool IsDeviceName(string segment)
    {
        var name = segment.Split('.')[0].ToUpperInvariant();
        return name is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal)) &&
             (name[3] is >= '0' and <= '9' or '¹' or '²' or '³'));
    }
}
