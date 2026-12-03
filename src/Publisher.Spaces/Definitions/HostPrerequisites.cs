using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Accepted host-specific preflight facts. SQL and app configuration are not implied.
public sealed record HostPrerequisites : DiscreteSpace<HostPrerequisites>, Transformable<HostPrerequisites.Input, HostPrerequisites>
{
    public readonly record struct Input(InitialInstallationCandidate Plan, HostPrerequisiteObservation Observation);
    private HostPrerequisites(InitialInstallationCandidate plan) => Plan = plan;
    public InitialInstallationCandidate Plan { get; }

    public static Fin<HostPrerequisites> Transform(Input input)
    {
        if (input.Plan is null || input.Observation is null || input.Observation.Targets.IsDefault)
            return Error.New("Host preflight requires a candidate and current host evidence.");
        var errors = new List<string>();
        var observed = input.Observation;
        if (input.Plan.IisStatusAbsolved != observed.IisStatusAbsolved)
            return Error.New("Host evidence does not match the explicitly chosen IIS verification mode.");
        if (!observed.IisStatusAbsolved && !observed.IsElevated) errors.Add("An elevated Windows execution identity is required.");
        if (!observed.NetCoreRuntime10 || !observed.AspNetCoreRuntime10)
            errors.Add("The x64 .NET 10 and ASP.NET Core 10 shared runtimes are required for this cut.");
        if (!observed.IisStatusAbsolved && !observed.AspNetCoreModuleRegistered) errors.Add("The ASP.NET Core Module V2 is not registered with an available module image.");
        var names = input.Plan.Applications.Select(a => a.Application.Resource.Value).ToHashSet(StringComparer.Ordinal);
        if (observed.Targets.Any(t => t is null) ||
            observed.Targets.Select(t => t.Resource).Distinct(StringComparer.Ordinal).Count() != observed.Targets.Length ||
            !names.SetEquals(observed.Targets.Select(t => t.Resource)))
            errors.Add("Host prerequisite evidence must cover exactly the planned applications.");
        else
            foreach (var target in observed.Targets)
            {
                if (!observed.IisStatusAbsolved && (!target.Is64BitPool || !target.IntegratedPipeline || !target.NoManagedClr))
                    errors.Add(target.Resource + ": first cut requires a 64-bit integrated pool with no managed CLR.");
                if (!target.PublisherDirectoryAccess)
                    errors.Add(target.Resource + ": execution identity lacks required directory access.");
            }
        return errors.Count == 0 ? Fin.Succ(new HostPrerequisites(input.Plan))
            : Fin.Fail<HostPrerequisites>(Error.New(string.Join(Environment.NewLine, errors)));
    }
}
