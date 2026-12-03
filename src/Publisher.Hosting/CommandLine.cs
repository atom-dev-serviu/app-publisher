using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Work.Profiles.Features;

namespace Publisher.Hosting;

public static class CommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error, string? profileDirectory = null)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h" or "help"))
        {
            output.WriteLine("App Publisher");
            output.WriteLine("Usage: app-publisher [--help | scope | profile create NAME OWNER/REPO | profile get NAME | profile list]");
            return 0;
        }

        if (args.Length == 1 && args[0] == "scope")
        {
            output.WriteLine("Cut 01: initial installation of a Composition on prepared Windows/IIS infrastructure.");
            output.WriteLine("Acceptance: all participating Hosting health checks.");
            output.WriteLine("Status: profile registration only; publication is not implemented.");
            return 0;
        }

        int Fail(string message) { error.WriteLine(message); return 2; }
        int Print(Profile p) { output.WriteLine($"{p.Name.Value}\t{p.Repository.Value}"); return 0; }
        if (args.Length >= 2 && args[0] == "profile")
        {
            try
            {
                var root = profileDirectory ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppPublisher", "profiles");
                var algebra = new FileProfileRegistry(root).CreateAlgebra();

                if (args is ["profile", "create", var rawName, var rawRepo])
                {
                    // Parse independently so both input errors are visible.
                    var name = ProfileName.Transform(new(rawName));
                    var repo = RepositoryReference.Transform(new(rawRepo));
                    var errors = new List<string>();
                    name.Match(Succ: _ => 0, Fail: e => { errors.Add(e.ToString()); return 0; });
                    repo.Match(Succ: _ => 0, Fail: e => { errors.Add(e.ToString()); return 0; });
                    if (errors.Count != 0) return Fail(string.Join(Environment.NewLine, errors));
                    var profile = from n in name from r in repo from p in Profile.Transform(new(n, r)) select p;
                    return profile.Match(
                        Succ: p => CreateProfile.Get(new(p)).Run(algebra).Match(Succ: r => Print(r.Profile), Fail: e => Fail(e.ToString())),
                        Fail: e => Fail(e.ToString()));
                }

                if (args is ["profile", "get", var key])
                    return ProfileName.Transform(new(key)).Match(
                        Succ: n => GetProfile.Get(new(n)).Run(algebra).Match(Succ: r => Print(r.Profile), Fail: e => Fail(e.ToString())),
                        Fail: e => Fail(e.ToString()));

                if (args is ["profile", "list"])
                    return ListProfiles.Get(new()).Run(algebra).Match(
                        Succ: r => { foreach (var p in r.Profiles) Print(p); return 0; },
                        Fail: e => Fail(e.ToString()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { return Fail($"Profile storage failure: {ex.Message}"); }
        }

        return Fail("Unsupported command. No publication was performed. Use --help.");
    }
}
