using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// A conservative compatibility certificate for the first-cut framework-dependent
// x64 .NET 10 artifact shape. It is not proof of startup, native dependencies,
// external configuration or all possible .NET host roll-forward policies.
public sealed record ArtifactRuntimeCompatibility : DiscreteSpace<ArtifactRuntimeCompatibility>,
    Transformable<ArtifactRuntimeCompatibility.Input, ArtifactRuntimeCompatibility>
{
    public readonly record struct Input(PreparedComposition Preparation, ArtifactRuntimeObservation Observation);
    public sealed record FrameworkSelection(ApplicationResourceReference Resource, string Framework,
        Version Required, Version Available, bool ExactVersionOnly);
    private ArtifactRuntimeCompatibility(PreparedComposition preparation, Seq<FrameworkSelection> selections)
    {
        Preparation = preparation;
        Selections = selections;
    }
    public PreparedComposition Preparation { get; }
    public Seq<FrameworkSelection> Selections { get; }

    private static bool SupportedName(string name) => name is "Microsoft.NETCore.App" or "Microsoft.AspNetCore.App";
    private static bool StableVersion(string value, out Version version)
    {
        version = new Version(0, 0, 0);
        if (!Version.TryParse(value, out var parsed) || parsed.Build < 0 || parsed.Revision != -1 ||
            parsed.ToString(3) != value) return false;
        version = parsed;
        return true;
    }

    public static Fin<ArtifactRuntimeCompatibility> Transform(Input input)
    {
        var observation = input.Observation;
        if (input.Preparation is null || observation is null ||
            observation.WorkspaceId != input.Preparation.Workspace.Id.Value || !observation.X64Host ||
            observation.Applications.IsDefault || observation.Installed.IsDefault ||
            observation.Applications.Any(a => a is null) || observation.Installed.Any(f => f is null))
            return Error.New("Runtime evidence must describe the prepared workspace and x64 .NET host.");
        var applications = input.Preparation.Applications;
        if (observation.Applications.Select(a => a.Resource).Distinct(StringComparer.Ordinal).Count() != observation.Applications.Length ||
            !applications.Select(a => a.Application.Resource.Value).ToHashSet(StringComparer.Ordinal)
                .SetEquals(observation.Applications.Select(a => a.Resource)))
            return Error.New("Runtime evidence must cover every prepared application exactly once.");
        var selected = new List<FrameworkSelection>();
        var errors = new List<string>();
        foreach (var artifact in applications)
        {
            var app = observation.Applications.Single(a => a.Resource == artifact.Application.Resource.Value);
            var prefix = app.Resource + ": ";
            if (app.TargetFramework != "net10.0" || string.IsNullOrEmpty(app.EntryAssembly) ||
                !app.EntryAssembly.EndsWith(".dll", StringComparison.Ordinal) || app.EntryAssembly.Contains('/') ||
                !new[] { app.EntryAssembly, app.EntryAssembly[..^4] + ".runtimeconfig.json",
                    app.EntryAssembly[..^4] + ".deps.json" }.All(name =>
                        artifact.Manifest.Files.Any(f => f.RelativePath == name && f.Length > 0)) ||
                app.Frameworks.IsDefault || app.Frameworks.Length != 2 ||
                app.Frameworks.Any(f => f is null || !SupportedName(f.Name)) ||
                app.Frameworks.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != 2)
            {
                errors.Add(prefix + "unsupported framework-dependent .NET 10 Hosting declaration.");
                continue;
            }
            foreach (var framework in app.Frameworks)
            {
                if (!StableVersion(framework.Version, out var required) || required.Major != 10)
                {
                    errors.Add(prefix + "invalid stable .NET 10 framework requirement.");
                    continue;
                }
                var candidates = new List<Version>();
                foreach (var installed in observation.Installed.Where(f => f.Name == framework.Name))
                    if (StableVersion(installed.Version, out var available) && available.Major == required.Major &&
                        available.Minor == required.Minor && (app.ExactVersionOnly ? available == required : available >= required))
                        candidates.Add(available);
                if (candidates.Count == 0)
                {
                    errors.Add(prefix + framework.Name + " requires " + required +
                        (app.ExactVersionOnly ? " exactly." : " or a compatible newer patch of the same major/minor."));
                    continue;
                }
                selected.Add(new FrameworkSelection(artifact.Application.Resource, framework.Name, required,
                    candidates.Max()!, app.ExactVersionOnly));
            }
        }
        return errors.Count == 0
            ? Fin.Succ(new ArtifactRuntimeCompatibility(input.Preparation,
                LanguageExt.Prelude.Seq<FrameworkSelection>(selected.OrderBy(s => s.Resource.Value, StringComparer.Ordinal)
                    .ThenBy(s => s.Framework, StringComparer.Ordinal).ToArray())))
            : Fin.Fail<ArtifactRuntimeCompatibility>(Error.New(string.Join(Environment.NewLine, errors)));
    }
}
