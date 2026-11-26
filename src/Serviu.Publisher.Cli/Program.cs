// Bootstrap entry point only. No publication effects are implemented here.
if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h" or "help"))
{
    Console.WriteLine("""
        SERVIU Publisher — bootstrap
        Usage: serviu-publisher [--help | scope]

        scope   Show the current delivery boundary.
        """);
    return 0;
}

if (args.Length == 1 && args[0] == "scope")
{
    Console.WriteLine("""
        Cut 01: initial installation of Landing Composition.
        Target: local Windows/IIS laboratory with prepared sites and paths,
        .NET SDK and an empty Serviu SQL Server database.
        Acceptance: all participating Hosting health checks.
        Status: bootstrap only; publication is not implemented.
        """);
    return 0;
}

Console.Error.WriteLine("Unsupported command. No publication was performed. Use --help.");
return 2;
