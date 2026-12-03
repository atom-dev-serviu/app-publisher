using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Historical intended installation and artifact evidence; not current authorization,
// proof of installed files or proof that the retained workspace still exists.
public sealed record PublicationAttemptManifest : DiscreteSpace<PublicationAttemptManifest>,
    Transformable<PublicationAttemptManifest.Input, PublicationAttemptManifest>
{
    public readonly record struct Input(DeploymentBindingSet Bindings, PreparedComposition Preparation, bool IisStatusAbsolved = false, bool ConfigurationHandoffRequired = false);
    private PublicationAttemptManifest(Input input)
    {
        Bindings = input.Bindings;
        Preparation = input.Preparation;
        IisStatusAbsolved = input.IisStatusAbsolved;
        ConfigurationHandoffRequired = input.ConfigurationHandoffRequired;
    }

    public DeploymentBindingSet Bindings { get; }
    public PreparedComposition Preparation { get; }
    public bool IisStatusAbsolved { get; }
    public bool ConfigurationHandoffRequired { get; }

    public static Fin<PublicationAttemptManifest> Transform(Input input) =>
        input.Bindings is null || input.Preparation is null ||
        input.Bindings.Topology != input.Preparation.Workspace.Composition.Topology ||
        input.Bindings.Environment != input.Preparation.Environment ||
        (input.ConfigurationHandoffRequired && (input.IisStatusAbsolved || input.Preparation.Applications.Any(a =>
            !a.Manifest.Files.Any(f => f.RelativePath == $"appsettings.{a.Environment.Value}.json" && f.Length > 0))))
            ? Fin.Fail<PublicationAttemptManifest>(Error.New("Publication manifest must describe the complete matching topology, environment and artifact set."))
            : Fin.Succ(new PublicationAttemptManifest(input));
}
