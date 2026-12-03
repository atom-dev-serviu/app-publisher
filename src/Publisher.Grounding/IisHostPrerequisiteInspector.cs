using System.Collections.Immutable;
using System.Security.Principal;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

public sealed class IisHostPrerequisiteInspector
{
    public IO<HostPrerequisiteObservation> Observe(InitialInstallationCandidate plan) => IO.lift(() =>
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Host preflight requires 64-bit Windows.");
        using var identity = WindowsIdentity.GetCurrent();
        var elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        var appcmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "inetsrv", "appcmd.exe");
        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        var runtimes = File.Exists(dotnet) ? IisEnvironmentInspector.Lines(IisEnvironmentInspector.Run(dotnet, ["--list-runtimes"])) : [];
        bool HasRuntime(string framework) => runtimes.Any(line =>
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && parts[0] == framework &&
                Version.TryParse(parts[1], out var version) && version.Major == 10;
        });

        if (plan.IisStatusAbsolved)
        {
            var physical = plan.Applications.Select(a => new HostTargetPrerequisiteObservation(a.Application.Resource.Value,
                false, false, false, WindowsDirectoryAccess.CanMaterialize(a.Destination.Value))).ToImmutableArray();
            return new HostPrerequisiteObservation(elevated, HasRuntime("Microsoft.NETCore.App"),
                HasRuntime("Microsoft.AspNetCore.App"), false, physical, true);
        }

        // Only the global module section, never the full IIS configuration or app settings.
        var modules = IisEnvironmentInspector.Run(appcmd, ["list", "config", "/section:system.webServer/globalModules"]);
        using var reader = XmlReader.Create(new StringReader(modules), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var xml = XDocument.Load(reader);
        var images = xml.Descendants("add").Where(e => (string?)e.Attribute("name") == "AspNetCoreModuleV2")
            .Select(e => Environment.ExpandEnvironmentVariables((string?)e.Attribute("image") ?? "")).ToArray();
        var module = images.Length == 1 && Path.IsPathFullyQualified(images[0]) &&
            Path.GetFileName(images[0]).Equals("aspnetcorev2.dll", StringComparison.OrdinalIgnoreCase) && File.Exists(images[0]);

        string Pool(PlannedApplication app, string property) =>
            IisEnvironmentInspector.Run(appcmd, ["list", "apppool", app.Pool.Value, "/text:" + property]).Trim();
        var targets = ImmutableArray.CreateBuilder<HostTargetPrerequisiteObservation>();
        foreach (var app in plan.Applications)
        {
            targets.Add(new HostTargetPrerequisiteObservation(app.Application.Resource.Value,
                Pool(app, "enable32BitAppOnWin64").Equals("false", StringComparison.OrdinalIgnoreCase),
                Pool(app, "managedPipelineMode").Equals("Integrated", StringComparison.OrdinalIgnoreCase),
                Pool(app, "managedRuntimeVersion") == "",
                WindowsDirectoryAccess.CanMaterialize(app.Destination.Value)));
        }
        return new HostPrerequisiteObservation(elevated, HasRuntime("Microsoft.NETCore.App"),
            HasRuntime("Microsoft.AspNetCore.App"), module, targets.ToImmutable());
    });
}
