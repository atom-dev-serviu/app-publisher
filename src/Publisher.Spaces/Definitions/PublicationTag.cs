using System.Globalization;
using System.Text.RegularExpressions;
using VSlices.Spaces;

namespace Publisher.Spaces.Definitions;

// Exact Git spelling is identity; precedence is a separate, possibly partial relation.
public sealed record PublicationTag : DiscreteSpace<PublicationTag>, Transformable<PublicationTag.Input, PublicationTag>
{
    public readonly record struct Input(string Value);
    private PublicationTag(string value, Version version, Option<(string Name, int Number)> context)
    {
        Value = value;
        NumericVersion = version;
        Context = context;
    }

    public string Value { get; }
    // System.Version.Build is our Revision; System.Version.Revision is our Patch.
    public Version NumericVersion { get; }
    public Option<(string Name, int Number)> Context { get; }

    public static Fin<PublicationTag> Transform(Input input)
    {
        if (input.Value is null)
            return Error.New("Publication tag is required.");
        var match = Regex.Match(input.Value,
            @"\Av(?<core>(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*))?)?)(?:-(?<context>[a-z][a-z0-9]*(?:-[a-z0-9]+)*)\.(?<number>0|[1-9][0-9]*))?\z");
        if (!match.Success || !Version.TryParse(match.Groups["core"].Value, out var version))
            return Error.New("Expected vMAJOR.MINOR.REVISION.PATCH[-CONTEXT.NUMBER] (legacy two/three-part stable tags also accepted).");

        Option<(string Name, int Number)> context = default;
        if (match.Groups["context"].Success)
        {
            if (version.Revision < 0 ||
                !int.TryParse(match.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                return Error.New("A contextual tag requires four numeric version segments and an Int32 context number.");
            context = LanguageExt.Prelude.Some((Name: match.Groups["context"].Value, Number: number));
        }
        return new PublicationTag(input.Value,
            new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision)),
            context);
    }

    // None means incomparable, not equal. Unknown contexts are not sorted alphabetically.
    public Option<int> ComparePrecedence(PublicationTag other)
    {
        var core = NumericVersion.CompareTo(other.NumericVersion);
        if (core != 0) return LanguageExt.Prelude.Some(core);
        return Context.Match(
            Some: left => other.Context.Match(
                Some: right => CompareContexts(left, right),
                None: () => LanguageExt.Prelude.Some(-1)),
            None: () => LanguageExt.Prelude.Some(other.Context.IsNone ? 0 : 1));
    }

    private static Option<int> CompareContexts((string Name, int Number) left, (string Name, int Number) right)
    {
        if (StringComparer.Ordinal.Equals(left.Name, right.Name))
            return LanguageExt.Prelude.Some(left.Number.CompareTo(right.Number));
        var l = ContextRank(left.Name);
        var r = ContextRank(right.Name);
        return l >= 0 && r >= 0 ? LanguageExt.Prelude.Some(l.CompareTo(r)) : Option<int>.None;
    }

    // Provisional known maturation sequence; other context names remain open.
    private static int ContextRank(string name) => name switch
    {
        "preview" => 0,
        "beta" => 1,
        "rc" => 2,
        _ => -1
    };
}
