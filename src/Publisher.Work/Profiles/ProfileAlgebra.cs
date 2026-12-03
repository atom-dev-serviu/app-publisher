using System.Collections.Immutable;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles.Features;

namespace Publisher.Work.Profiles;

public sealed class ProfileAlgebra(
    Func<Profile, IO<bool>> create,
    Func<ProfileName, IO<Option<Profile>>> find,
    Func<IO<ImmutableArray<Profile>>> list)
    : CreateProfile.Algebra, GetProfile.Algebra, ListProfiles.Algebra
{
    public IO<bool> TryCreate(Profile profile) => create(profile);
    public IO<Option<Profile>> Find(ProfileName name) => find(name);
    public IO<ImmutableArray<Profile>> List() => list();
}
