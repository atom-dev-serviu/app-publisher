using System.Collections.Immutable;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Standalone single-owner IIS installation. Does not infer an Aspire Composition.
// This path provisions exactly one HTTP loopback site, without DNS/TLS bindings.
public sealed class SingleServiceInitialization(bool useGitCredentialManager = false,
    string? token = null, NuGetBuildCredentials? nugetCredentials = null, PublisherToolchain? tools = null,
    Action<string>? reportWarning = null)
{
    internal static bool IsGateway(ResolvedPublicationTag version) =>
        version.Repository.Value is "atom-dev-serviu/api-gateway-security" or
            "atom-dev-serviu/api-gateway-segurity";

    private static T Require<T>(Fin<T> result) =>
        result.Match(Succ: value => value, Fail: failure =>
            throw new InvalidOperationException(failure.ToString()));

    public SingleServiceInitPlan Inspect(ResolvedPublicationTag version,
        WindowsInstallDirectory root, LaboratoryPort firstPort, Action<string>? reportStage = null)
    {
        reportStage?.Invoke("IIS preflight");
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Service init requires Windows x64 and IIS.");
        var repo = version.Repository.Value.Split('/');
        if (repo.Length != 2 || repo[1].Length is < 1 or > 64 ||
            !repo[1].All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new InvalidDataException("Repository name cannot identify an IIS site.");
        var payload = JsonSerializer.Serialize(
            new SingleServicePortSelectionInput(root.Value, repo[1], firstPort.Value),
            PublisherIisJson.Default.SingleServicePortSelectionInput);
        reportStage?.Invoke("IIS PowerShell inspection");
        var output = StandalonePowerShell.Run(
            "Publisher.Grounding.SelectStandaloneServicePort.ps1", payload, 30_000,
            "Single-service IIS inspection rejected this target; no changes were made.");
        reportStage?.Invoke("IIS port parse");
        if (!int.TryParse(output, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port))
            throw new InvalidDataException("IIS port inspection returned invalid evidence.");
        reportStage?.Invoke("IIS semantic plan validation");
        return Require(SingleServiceInitPlan.Transform(new(version, root, firstPort, port)));
    }

    public Guid Apply(SingleServiceInitPlan accepted, Func<IReadOnlyList<string>, bool> confirmConfiguration)
    {
        if (accepted is null || confirmConfiguration is null)
            throw new ArgumentNullException(nameof(accepted));
        Revalidate(accepted);
        using var journal = SingleServiceAttemptJournal.Open(accepted);
        SourceWorkspaceDrive? lease = null;
        try
        {
            lease = SourceWorkspaceDrive.Create();
            var workspace = lease.Directory;
            Revalidate(accepted);
            journal.Record("PreparationStarted");
            var source = Path.Combine(workspace.FullName, "source");
            Directory.CreateDirectory(source);
            VerifyCheckout(accepted.Version, source);
            journal.Record("PinnedSourceAcquired");

            var project = DiscoverWebProject(source);
            var artifactDirectory = Path.Combine(workspace.FullName, "published");
            Directory.CreateDirectory(artifactDirectory);
            journal.Record("ArtifactRestoreStarted");
            RunDotnet(source, accepted.Name, lease.PhysicalPath, "restore", project, "-p:Configuration=Release");
            journal.Record("ArtifactPublishStarted");
            RunDotnet(source, accepted.Name, lease.PhysicalPath, "publish", project, "-c", "Release", "--no-restore",
                "-p:EnvironmentName=Staging", "-o", artifactDirectory);
            var initialWebConfig = PrepareOperationalTemplate(accepted, artifactDirectory);
            var observation = ObserveArtifact(artifactDirectory);
            var manifest = Require(ArtifactManifest.Transform(new(observation)));
            journal.Record("Prepared");

            // No IIS mutation until source and all file digests are prepared.
            Revalidate(accepted);
            journal.Record("ProvisioningStarted");
            var provision = JsonSerializer.Serialize(
                new SingleServiceProvisionInput(accepted.Root.Value, null,
                    [new SingleServiceProvisionSite(accepted.Name, accepted.Name,
                        accepted.Destination, accepted.Port)]),
                PublisherIisJson.Default.SingleServiceProvisionInput);
            if (StandalonePowerShell.Run("Publisher.Grounding.ProvisionStandaloneIis.ps1",
                    provision, 120_000, "Single-service IIS provisioning failed.") != "STANDALONE_IIS_CREATED")
                throw new IOException("IIS provisioning returned no success evidence.");
            journal.Record("Provisioned");

            var materializer = new VerifiedArtifactMaterializer(
                artifactDirectory, accepted.Destination, manifest);
            materializer.Preflight();
            journal.Record("CopyStarted");
            materializer.Copy();
            journal.Record("CopyVerified");

            journal.Record("ConfigurationHandoffStarted");
            var editable = Path.Combine(accepted.Destination, "web.config");
            var gateway = IsGateway(accepted.Version);
            if (!gateway && !confirmConfiguration([editable]))
                throw new OperationCanceledException("Owner did not confirm service configuration.");
            journal.Record("ConfigurationArtifactVerificationStarted");
            materializer.VerifyAfterConfiguration(
                Require(DeploymentEnvironment.Transform(new("Staging"))),
                allowWebConfigHandoff: !gateway);
            journal.Record("ConfigurationArtifactVerified");
            journal.Record("ConfigurationWebConfigVerificationStarted");
            VerifyConfiguredWebConfig(initialWebConfig, editable, accepted);
            journal.Record("ConfigurationWebConfigVerified");
            journal.Record("ConfigurationConfirmed");

            journal.Record("StartRequested");
            StartIis("apppool", "apppool.name", accepted.Name);
            StartIis("site", "site.name", accepted.Name);
            RequireHealth(accepted);
            journal.Record("HealthVerified");

            journal.Record("AutoStartFinalizationStarted");
            var finalization = JsonSerializer.Serialize(
                new SingleServiceFinalizeInput(accepted.Root.Value,
                    [new SingleServiceFinalizeTarget(accepted.Name, accepted.Destination,
                        accepted.Port, "http", null)]),
                PublisherIisJson.Default.SingleServiceFinalizeInput);
            if (StandalonePowerShell.Run("Publisher.Grounding.FinalizeStandaloneIis.ps1",
                    finalization, 120_000, "Single-service IIS startup finalization failed.") !=
                "STANDALONE_IIS_AUTOSTART_ENABLED")
                throw new IOException("IIS finalization returned no success evidence.");
            journal.Record("AutoStartFinalized");
            RequireHealth(accepted);
            journal.Record("ManifestWriting");
            WriteServiceManifest(accepted, journal.Id);
            WorkspaceCleanup.Complete(lease.Delete, lease.ReleaseMapping,
                journal.Record, reportWarning, () => [lease.PhysicalPath]);
            RequireHealth(accepted);
            journal.Record("Succeeded");
            return journal.Id;
        }
        catch (Exception error)
        {
            // Retain the physical workspace, but release its mapping now when
            // possible. Cleanup errors must not hide the operation's failure.
            string? cleanupWarning = null;
            if (lease is not null)
                try { lease.ReleaseMapping(); }
                catch { cleanupWarning = " Owned virtual drive release failed; inspect its mapping before removing it."; }
            var failure = StandaloneFailure.FromAttempt(error, journal.Id, journal.LastPhase, accepted.Name,
                journal.ProvisioningRequested, false, journal.JournalPath,
                journal.RecordDiagnostic, () => journal.Record("InterventionRequired"));
            var retained = lease is not null && Directory.Exists(lease.PhysicalPath) &&
                StandaloneFailure.Find<PreparationCommandFailedException>(error) is null
                ? " Retained physical workspace: " + lease.PhysicalPath + "." : "";
            throw new PublisherOperatorException(failure.Message + retained + cleanupWarning, failure.Code, failure.Disposition);
        }
    }

    private void Revalidate(SingleServiceInitPlan accepted)
    {
        var latest = new GitTagReader(token, useGitCredentialManager, tools)
            .Read(accepted.Version.Repository).Run();
        var version = Require(ResolvedPublicationTag.Transform(new(
            accepted.Version.Repository, accepted.Version.Tag, latest)));
        if (version != accepted.Version)
            throw new IOException("Service tag changed after initial inspection.");
        var candidate = Inspect(accepted.Version, accepted.Root, accepted.FirstPort);
        if (candidate.Port != accepted.Port || candidate.Destination != accepted.Destination)
            throw new IOException("Available IIS port or destination changed after initial inspection.");
    }

    private void VerifyCheckout(ResolvedPublicationTag version, string source)
    {
        string Git(params string[] arguments) =>
            GitCommand.Run(source, token, false, useGitCredentialManager, tools, arguments);
        var remote = "https://github.com/" + version.Repository.Value + ".git";
        Git("init", "--quiet");
        Git("fetch", "--quiet", "--depth=1", "--no-tags", "--no-recurse-submodules",
            "--", remote, "refs/tags/" + version.Tag.Value);
        var actualTag = Git("rev-parse", "--verify", "FETCH_HEAD").Trim();
        var actualCommit = Git("rev-parse", "--verify", "FETCH_HEAD^{commit}").Trim();
        if (actualTag != version.TagObject.Value || actualCommit != version.TargetObject.Value)
            throw new IOException("Fetched gateway tag differs from verified source.");
        Git("checkout", "--quiet", "--detach", actualCommit);
        if (Git("rev-parse", "HEAD").Trim() != actualCommit)
            throw new IOException("Gateway checkout did not preserve the tag commit.");
        TaggedCompositionInspector.RequireMaterialized(source, (_, arguments) => Git(arguments));
    }

    private static string DiscoverWebProject(string source)
    {
        var candidates = Directory.EnumerateFiles(source, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(source, path).Split(
                Path.DirectorySeparatorChar).Any(segment => segment is ".git" or "bin" or "obj" or "tests"))
            .Where(path =>
            {
                using var reader = XmlReader.Create(path, new XmlReaderSettings
                    { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                var xml = XDocument.Load(reader);
                return xml.Root?.Attribute("Sdk")?.Value == "Microsoft.NET.Sdk.Web";
            }).ToArray();
        if (candidates.Length != 1)
            throw new PublisherOperatorException($"Service init requires exactly one ASP.NET Core Web SDK project; found {candidates.Length}.", "INI05", OperatorFailureDisposition.FailedWithoutProvisioning);
        var relative = Path.GetRelativePath(source, candidates[0]);
        if (relative.StartsWith("..", StringComparison.Ordinal) ||
            new FileInfo(candidates[0]).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Web project is not an unlinked source file.");
        return candidates[0];
    }

    private void RunDotnet(string directory, string participant, string physicalWorkspace, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        tools?.ConfigureBuild(start);
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        nugetCredentials?.Configure(start, arguments[0]);
        PreparationProcess.Run(start, arguments[0], participant,
            Path.GetRelativePath(directory, arguments[1]), physicalWorkspace, 300_000);
    }

    internal static string PrepareOperationalTemplate(SingleServiceInitPlan plan, string directory)
    {
        var path = Path.Combine(directory, "web.config");
        if (!File.Exists(path)) throw new PublisherOperatorException("Published ASP.NET Core service lacks web.config.", "INI09", OperatorFailureDisposition.FailedWithoutProvisioning);
        var xml = ReadWebConfig(path);
        var host = xml.Descendants("aspNetCore").SingleOrDefault() ??
            throw new IOException("Published web.config lacks aspNetCore handler.");
        var env = host.Element("environmentVariables");
        if (env is null) { env = new XElement("environmentVariables"); host.Add(env); }
        void Set(string name, string value)
        {
            var existing = env.Elements("environmentVariable")
                .SingleOrDefault(e => (string?)e.Attribute("name") == name);
            if (existing is not null)
            {
                if ((string?)existing.Attribute("value") != value)
                    throw new IOException("Published configuration conflicts with the approved environment.");
                return;
            }
            env.Add(new XElement("environmentVariable",
                new XAttribute("name", name), new XAttribute("value", value)));
        }
        Set("ASPNETCORE_ENVIRONMENT", "Staging");
        if (IsGateway(plan.Version))
        {
            Set("GATEWAY_ACCESS_MODE", "passthrough");
        }
        xml.Save(path);
        var settings = Path.Combine(directory, "appsettings.Staging.json");
        if (!File.Exists(settings)) File.WriteAllText(settings, "{}");
        // Keep the exact persisted representation as the comparison baseline.
        // XDocument.ToString does not guarantee the same declaration/format
        // as XDocument.Save, even though the resulting XML is valid.
        return File.ReadAllText(path);
    }

    private static XDocument ReadWebConfig(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    internal static void VerifyConfiguredWebConfig(string initial,
        string file, SingleServiceInitPlan plan)
    {
        // The gateway has no owner handoff: the installed web.config must
        // match the exact persisted publication template. This also avoids
        // false mismatches caused by an intermediate XML ToString round-trip.
        if (IsGateway(plan.Version))
        {
            if (!string.Equals(initial, File.ReadAllText(file), StringComparison.Ordinal))
                throw new InvalidDataException("Gateway web.config differs from the approved publication template.");
            // Exact file identity already proves no post-publication modification.
            // Avoid a redundant XDocument.Parse/XmlReader.Load comparison: differing
            // whitespace/declaration behavior can reject an identical persisted file.
            var after = ReadWebConfig(file);
            var mode = after.Descendants("environmentVariable")
                .Where(x => (string?)x.Attribute("name") == "GATEWAY_ACCESS_MODE")
                .Select(x => (string?)x.Attribute("value")).SingleOrDefault();
            if (mode != "passthrough")
                throw new InvalidDataException("Gateway on IIS must explicitly use passthrough mode.");
            return;
        }
        var before = XDocument.Parse(initial);
        var configured = ReadWebConfig(file);
        if (!XNode.DeepEquals(before, configured))
            throw new InvalidDataException("Service web.config changed outside the approved publication template.");
    }

    private static ImmutableArray<ArtifactFileObservation> ObserveArtifact(string directory)
    {
        var files = ImmutableArray.CreateBuilder<ArtifactFileObservation>();
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("A linked publish artifact is unsupported.");
            using var stream = File.OpenRead(file);
            files.Add(new ArtifactFileObservation(
                Path.GetRelativePath(directory, file).Replace('\\', '/'),
                Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(), stream.Length));
        }
        return files.ToImmutable();
    }

    private static void StartIis(string type, string property, string name)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "System32", "inetsrv", "appcmd.exe");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true
        };
        foreach (var arg in new[] { "start", type, "/" + property + ":" + name })
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("IIS appcmd unavailable.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try { process.Kill(entireProcessTree: true); process.WaitForExit(); } catch { }
            throw new TimeoutException("IIS start outcome unknown.");
        }
        _ = stdout.GetAwaiter().GetResult();
        _ = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new IOException("IIS service start failed.");
    }

    private static void RequireHealth(SingleServiceInitPlan plan)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var watch = Stopwatch.StartNew();
        HttpStatusCode? lastStatus = null;
        while (watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                using var response = client.GetAsync(plan.HealthAddress).GetAwaiter().GetResult();
                lastStatus = response.StatusCode;
                if (lastStatus == HttpStatusCode.OK) return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            Thread.Sleep(500);
        }
        throw new PublisherOperatorException($"Health verification failed for {plan.Name}; endpoint: {plan.HealthAddress}; " +
            (lastStatus is null ? "no HTTP response was obtained" : $"last observed HTTP status: {(int)lastStatus.Value}") +
            $"; elapsed {watch.ElapsedMilliseconds} ms; expected HTTP 200.",
            "INI13", OperatorFailureDisposition.EffectsUncertain);
    }

    private static void WriteServiceManifest(SingleServiceInitPlan plan, Guid attempt)
    {
        var file = Path.Combine(plan.Destination, "publisher.service-manifest.json");
        if (File.Exists(file)) throw new IOException("Service manifest already exists.");
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", 1);
            writer.WriteString("kind", "StandaloneServiceInit");
            writer.WriteString("repository", plan.Version.Repository.Value);
            writer.WriteString("tag", plan.Version.Tag.Value);
            writer.WriteString("commit", plan.Version.TargetObject.Value);
            writer.WriteString("site", plan.Name);
            writer.WriteNumber("port", plan.Port);
            writer.WriteString("attemptId", attempt.ToString("N"));
            writer.WriteEndObject();
            writer.Flush();
        }
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        buffer.WriteTo(output);
        output.Flush(flushToDisk: true);
    }
}
