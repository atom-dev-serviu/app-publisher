using LanguageExt;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Standalone single-owner initialization. No Composition or AppHost is implied.
// A name, path and port are proposed identities, not evidence of ownership.
public sealed record SingleServiceInitPlan : DiscreteSpace<SingleServiceInitPlan>,
    Transformable<SingleServiceInitPlan.Input, SingleServiceInitPlan>
{
    public readonly record struct Input(ResolvedPublicationTag Version,
        WindowsInstallDirectory Root, LaboratoryPort FirstPort, int SelectedPort);

    private SingleServiceInitPlan(ResolvedPublicationTag version,
        WindowsInstallDirectory root, LaboratoryPort firstPort, int selectedPort, string name)
    {
        Version = version;
        Root = root;
        FirstPort = firstPort;
        Port = selectedPort;
        Name = name;
    }

    public ResolvedPublicationTag Version { get; }
    public WindowsInstallDirectory Root { get; }
    public LaboratoryPort FirstPort { get; }
    public int Port { get; }
    public string Name { get; }
    public string Destination => Root.Value + "\\" + Name;
    public string Address => $"http://127.0.0.1:{Port}/";
    public string HealthAddress => Address + "healthz";

    public static Fin<SingleServiceInitPlan> Transform(Input input)
    {
        if (input.Version is null || input.Root is null || input.FirstPort is null)
            return Error.New("Verified tag, existing root and initial port are required.");
        var repository = input.Version.Repository.Value.Split('/');
        if (repository.Length != 2)
            return Error.New("A canonical owner/repository pair is required.");
        var name = repository[1];
        if (name.Length is < 1 or > 64 ||
            !name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            return Error.New("The repository cannot name a dedicated IIS site.");
        if (input.SelectedPort < input.FirstPort.Value || input.SelectedPort > 65535)
            return Error.New("Selected port is outside the permitted incremental range.");
        return new SingleServiceInitPlan(input.Version, input.Root,
            input.FirstPort, input.SelectedPort, name);
    }
}
