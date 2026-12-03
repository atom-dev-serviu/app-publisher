namespace Publisher.Hosting;

// Hosting-only bootstrap. No domain operation or deployment effect is implemented.
public static class CommandLine
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h" or "help"))
        {
            output.WriteLine("App Publisher — bootstrap");
            output.WriteLine("Usage: app-publisher [--help | scope]");
            return 0;
        }

        if (args.Length == 1 && args[0] == "scope")
        {
            output.WriteLine("Cut 01: initial installation of a Composition on prepared Windows/IIS infrastructure.");
            output.WriteLine("Acceptance: all participating Hosting health checks.");
            output.WriteLine("Status: bootstrap only; publication is not implemented.");
            return 0;
        }

        error.WriteLine("Unsupported command. No publication was performed. Use --help.");
        return 2;
    }
}
