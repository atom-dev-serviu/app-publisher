using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Publisher.Grounding;

// Ephemeral process-bound credential input; never part of a publication model or journal.
public sealed class NuGetBuildCredentials : IDisposable
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    private bool disposed;

    public static bool ValidSource(string? source) => source is not null &&
        Regex.IsMatch(source, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z");

    public static bool ValidValue([NotNullWhen(true)] string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == ';');

    public bool TryAdd(string source, string? username, string? password)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!ValidSource(source) || !ValidValue(username) || !ValidValue(password)) return false;
        return values.TryAdd("NuGetPackageSourceCredentials_" + source,
            $"Username={username};Password={password};ValidAuthenticationTypes=Basic");
    }

    // Reuse one explicitly supplied token for an equivalent, owner-declared feed name.
    // The alias is process-bound and discarded with this credential holder.
    public bool TryAddAlias(string existingSource, string alias)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!ValidSource(existingSource) || !ValidSource(alias)) return false;
        return values.TryGetValue("NuGetPackageSourceCredentials_" + existingSource, out var value) &&
            values.TryAdd("NuGetPackageSourceCredentials_" + alias, value);
    }

    internal void Configure(ProcessStartInfo start, string operation)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (values.Count == 0) return;
        // Preserve existing implicit credentials for unrelated feeds, but do not
        // pass explicit-source credentials (including an inherited equivalent)
        // to build or publish. Do not mutate the parent process environment.
        foreach (var (name, value) in values)
        {
            foreach (var existing in start.Environment.Keys.Where(k =>
                StringComparer.OrdinalIgnoreCase.Equals(k, name)).ToArray())
                start.Environment.Remove(existing);
            if (operation == "restore") start.Environment[name] = value;
        }
        if (operation == "restore")
        {
            start.ArgumentList.Add("--disable-build-servers");
            start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        }
    }

    public void Dispose()
    {
        values.Clear();
        disposed = true;
    }
}
