using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

public sealed record SourceRevision : DiscreteSpace<SourceRevision>, Transformable<SourceRevision.Input, SourceRevision>
{
    public readonly record struct Input(RepositoryReference Repository, RepositoryRelativePath Path,
        GitObjectReference ExpectedCommit, GitObjectReference CheckedOutCommit, bool Direct);
    private SourceRevision(Input input)
    {
        Repository = input.Repository;
        Path = input.Path;
        Commit = input.CheckedOutCommit;
        Direct = input.Direct;
    }
    public RepositoryReference Repository { get; }
    public RepositoryRelativePath Path { get; }
    public GitObjectReference Commit { get; }
    public bool Direct { get; }

    public static Fin<SourceRevision> Transform(Input input) =>
        input.Repository is null || input.Path is null || input.ExpectedCommit is null ||
        input.CheckedOutCommit is null || input.ExpectedCommit != input.CheckedOutCommit
            ? Error.New("Checked-out gitlink commit differs from the pinned source revision.")
            : new SourceRevision(input);
}
