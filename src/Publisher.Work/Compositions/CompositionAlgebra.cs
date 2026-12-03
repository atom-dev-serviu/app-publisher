using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Compositions.Features;

namespace Publisher.Work.Compositions;

public sealed class CompositionAlgebra(Func<LocalSourceDirectory, IO<AppHostObservation>> inspect)
    : DiscoverComposition.Algebra
{
    public IO<AppHostObservation> Inspect(LocalSourceDirectory source) => inspect(source);
}
