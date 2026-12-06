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
public sealed class SingleServiceInitialization(bool useGitCredentialManager = false)
{
    private static T Require<T>(Fin<T> result) =>
        result.Match(Succ: value => value, Fail: failure =>
            throw new InvalidOperationException(failure.ToString()));

    public SingleServiceInitPlan Inspect(ResolvedPublicationTag version,
        WindowsInstallDirectory root, LaboratoryPort firstPort)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("Service init requires Windows x64 and IIS.");
        var repo = version.Repository.Value.Split('/');
        if (repo.Length != 2 || repo[1].Length is < 1 or > 64 ||
            !repo[1].All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new InvalidDataException("Repository name cannot identify an IIS site.");
        var payload = JsonSerializer.Serialize(new
        {
            Root = root.Value,
            Name = repo[1],
            FirstPort = firstPort.Value
        });
        var output = StandalonePowerShell.Run(
            "Publisher.Grounding.SelectStandaloneServicePort.ps1", payload, 30_000,
            "Single-service IIS inspection rejected this target; no changes were made.");
        if (!int.TryParse(output, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var port))
            throw new InvalidDataException("IIS port inspection returned invalid evidence.");
        return Require(SingleServiceInitPlan.Transform(new(version, root, firstPort, port)));
    }

    public Guid Apply(SingleServiceInitPlan accepted, Func<IReadOnlyList<string>, bool> confirmConfiguration)
    {
        if (accepted is null || confirmConfiguration is null)
            throw new ArgumentNullException(nameof(accepted));
        Revalidate(accepted);
        using var journal = SingleServiceAttemptJournal.Open(accepted);
        var workspace = OwnedWorkspace.Create("app-publisher-single-service-");
        try
        {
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
            RunDotnet(source, "restore", project, "-p:Configuration=Release");
            journal.Record("ArtifactPublishStarted");
            RunDotnet(source, "publish", project, "-c", "Release", "--no-restore",
                "-p:EnvironmentName=Staging", "-o", artifactDirectory);
            var initialWebConfig = PrepareOperationalTemplate(accepted, artifactDirectory);
            var observation = ObserveArtifact(artifactDirectory);
            var manifest = Require(ArtifactManifest.Transform(new(observation)));
            journal.Record("Prepared");

            // No IIS mutation until source and all file digests are prepared.
            Revalidate(accepted);
            journal.Record("ProvisioningStarted");
            var provision = JsonSerializer.Serialize(new
            {
                Root = accepted.Root.Value,
                CertificateThumbprint = (string?)null,
                Sites = new[] { new {
                    Name = accepted.Name, Pool = accepted.Name,
                    Path = accepted.Destination, Port = accepted.Port } }
            });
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
            if (!confirmConfiguration([editable]))
                throw new OperationCanceledException("Owner did not confirm gateway configuration.");
            materializer.VerifyAfterConfiguration(
                Require(DeploymentEnvironment.Transform(new("Staging"))),
                allowWebConfigHandoff: true);
            VerifyConfiguredWebConfig(initialWebConfig, editable, accepted);
            journal.Record("ConfigurationConfirmed");

            journal.Record("StartRequested");
            StartIis("apppool", "apppool.name", accepted.Name);
            StartIis("site", "site.name", accepted.Name);
            RequireHealth(accepted);
            journal.Record("HealthVerified");

            journal.Record("AutoStartFinalizationStarted");
            var finalization = JsonSerializer.Serialize(new
            {
                Root = accepted.Root.Value,
                Targets = new[] { new {
                    SiteName = accepted.Name, Path = accepted.Destination,
                    Port = accepted.Port, Scheme = "http",
                    CertificateThumbprint = (string?)null } }
            });
            if (StandalonePowerShell.Run("Publisher.Grounding.FinalizeStandaloneIis.ps1",
                    finalization, 120_000, "Single-service IIS startup finalization failed.") !=
                "STANDALONE_IIS_AUTOSTART_ENABLED")
                throw new IOException("IIS finalization returned no success evidence.");
            journal.Record("AutoStartFinalized");
            RequireHealth(accepted);
            journal.Record("ManifestWriting");
            WriteServiceManifest(accepted, journal.Id);
            journal.Record("WorkspaceCleanupStarted");
            OwnedWorkspace.Delete(workspace);
            journal.Record("WorkspaceCleanupVerified");
            journal.Record("Succeeded");
            return journal.Id;
        }
        catch (Exception error)
        {
            try { journal.Record("InterventionRequired"); } catch { }
            // Do not leak secrets through underlying process errors.
            throw new IOException(
                $"Standalone service init attempt {journal.Id:D} requires inspection. " +
                $"Failure category: {error.GetType().Name}. Do not retry or delete IIS state automatically.");
        }
        finally
        {
            if (Directory.Exists(workspace.FullName)) OwnedWorkspace.Delete(workspace);
        }
    }

    private void Revalidate(SingleServiceInitPlan accepted)
    {
        var latest = new GitTagReader(useGitCredentialManager: useGitCredentialManager)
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
            GitCommand.Run(source, null, false, useGitCredentialManager, arguments);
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
            throw new InvalidDataException("Service init requires exactly one ASP.NET Core Web SDK project.");
        var relative = Path.GetRelativePath(source, candidates[0]);
        if (relative.StartsWith("..", StringComparison.Ordinal) ||
            new FileInfo(candidates[0]).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Web project is not an unlinked source file.");
        return candidates[0];
    }

    private static void RunDotnet(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ??
            throw new IOException("The .NET SDK could not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(300_000))
        {
            try { process.Kill(entireProcessTree: true); process.WaitForExit(); } catch { }
            throw new TimeoutException(".NET preparation did not complete.");
        }
        _ = stdout.GetAwaiter().GetResult();
        _ = stderr.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
            throw new IOException("The tagged standalone Web project failed .NET preparation.");
    }

    private static string PrepareOperationalTemplate(SingleServiceInitPlan plan, string directory)
    {
        var path = Path.Combine(directory, "web.config");
        if (!File.Exists(path)) throw new IOException("Published ASP.NET Core service lacks web.config.");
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
        if (plan.Version.Repository.Value == "atom-dev-serviu/api-gateway-segurity")
        {
            Set("GATEWAY_MASTER_SECRET", "CONFIGURE_BASE64_MASTER_SECRET");
            Set("GATEWAY_UPSTREAM_URL", "CONFIGURE_HTTP_UPSTREAM_URL");
        }
        xml.Save(path);
        var settings = Path.Combine(directory, "appsettings.Staging.json");
        if (!File.Exists(settings)) File.WriteAllText(settings, "{}");
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    private static XDocument ReadWebConfig(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    private static void VerifyConfiguredWebConfig(string initial,
        string file, SingleServiceInitPlan plan)
    {
        var before = XDocument.Parse(initial);
        var after = ReadWebConfig(file);
        var keys = new HashSet<string>(StringComparer.Ordinal)
            { "GATEWAY_MASTER_SECRET", "GATEWAY_UPSTREAM_URL" };
        string? Value(string key) => after.Descendants("environmentVariable")
            .Where(x => (string?)x.Attribute("name") == key)
            .Select(x => (string?)x.Attribute("value")).SingleOrDefault();
        if (plan.Version.Repository.Value == "atom-dev-serviu/api-gateway-segurity")
        {
            var master = Value("GATEWAY_MASTER_SECRET");
            var upstream = Value("GATEWAY_UPSTREAM_URL");
            byte[] secret;
            try { secret = Convert.FromBase64String(master ?? ""); }
            catch (FormatException) { throw new InvalidDataException("Gateway secret is not valid Base64."); }
            if (secret.Length < 32 ||
                !Uri.TryCreate(upstream, UriKind.Absolute, out var uri) ||
                uri.Scheme != "http" || uri.Host != "127.0.0.1" ||
                uri.Port is < 1024 or > 65535 || uri.Port == plan.Port ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment))
                throw new InvalidDataException("Gateway requires a private loopback HTTP upstream and a 32-byte secret.");
        }
        foreach (var doc in new[] { before, after })
            foreach (var entry in doc.Descendants("environmentVariable"))
                if (keys.Contains((string?)entry.Attribute("name") ?? ""))
                    entry.SetAttributeValue("value", "__OPERATOR_MANAGED__");
        if (!XNode.DeepEquals(before, after))
            throw new InvalidDataException("Gateway web.config changed outside the authorized secret/upstream values.");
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
        while (watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            try
            {
                using var response = client.GetAsync(plan.HealthAddress).GetAwaiter().GetResult();
                if (response.StatusCode == HttpStatusCode.OK) return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }
            Thread.Sleep(500);
        }
        throw new IOException("Standalone service did not reach HTTP 200 at /healthz.");
    }

    private static void WriteServiceManifest(SingleServiceInitPlan plan, Guid attempt)
    {
        var file = Path.Combine(plan.Destination, "publisher.service-manifest.json");
        if (File.Exists(file)) throw new IOException("Service manifest already exists.");
        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            kind = "StandaloneServiceInit",
            repository = plan.Version.Repository.Value,
            tag = plan.Version.Tag.Value,
            commit = plan.Version.TargetObject.Value,
            site = plan.Name, port = plan.Port,
            attemptId = attempt.ToString("N")
        }, new JsonSerializerOptions { WriteIndented = true });
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        output.Write(bytes);
        output.Flush(flushToDisk: true);
    }
}
