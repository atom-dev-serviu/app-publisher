using Publisher.Spaces.Evidence;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record PreparedApplication : DiscreteSpace<PreparedApplication>, Transformable<PreparedApplication.Input, PreparedApplication>
{
    public readonly record struct Input(PreparationWorkspace Workspace, CompositionApplication Application, DeploymentEnvironment Environment,
        ArtifactObservation Observation);
    private PreparedApplication(Input input, LocalSourceDirectory directory, ArtifactManifest manifest)
    {
        WorkspaceId = input.Workspace.Id;
        Application = input.Application;
        Environment = input.Environment;
        Directory = directory;
        Manifest = manifest;
    }
    public PreparationWorkspaceId WorkspaceId { get; }
    public CompositionApplication Application { get; }
    public DeploymentEnvironment Environment { get; }
    public LocalSourceDirectory Directory { get; }
    public ArtifactManifest Manifest { get; }

    public static Fin<PreparedApplication> Transform(Input input)
    {
        if (input.Workspace is null || input.Application is null || input.Environment is null || input.Observation is null ||
            !input.Workspace.Composition.Topology.Applications.Any(a => a == input.Application) ||
            input.Observation.Resource != input.Application.Resource.Value ||
            input.Observation.Environment != input.Environment.Value)
            return Error.New("Artifact does not correspond to the required application and environment.");
        var expected = Path.Combine(input.Workspace.Directory.Value, "artifacts", input.Application.Resource.Value);
        return from directory in LocalSourceDirectory.Transform(new(input.Observation.Directory))
               from manifest in ArtifactManifest.Transform(new(input.Observation.Files))
               from accepted in directory.Value == expected
                   ? Fin.Succ(new PreparedApplication(input, directory, manifest))
                   : Fin.Fail<PreparedApplication>(Error.New("Artifact directory is outside its expected workspace location."))
               select accepted;
    }
}
