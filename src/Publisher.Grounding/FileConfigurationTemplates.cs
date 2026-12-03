using System.Text;
using LanguageExt;
using Publisher.Spaces.Definitions;

namespace Publisher.Grounding;

// Create-only local null templates. Never opens an existing settings file,
// never copies actual configuration into Git, builds, journals or profiles.
public sealed class FileConfigurationTemplates(string profileRoot)
{
    public IO<string> Create(Profile profile, DeploymentEnvironment environment, OperationalConfigurationContract contract) =>
        IO.lift(() =>
        {
            if (profile.Repository != contract.Composition.Version.Repository ||
                profile.RequireEnvironment(environment).IsFail)
                throw new InvalidOperationException("Configuration template source or environment differs from the profile.");
            var directory = FileProfileRegistry.DirectoryFor(profileRoot, profile.Name);
            VerifiedArtifactMaterializer.RequireUnlinkedDirectory(directory);
            // An explicit protected local tree, distinct from source and IIS destinations.
            var root = Path.Combine(directory, "configuration-templates");
            PrivateJournalDirectory.Ensure(root, create: true);
            var env = Path.Combine(root, environment.Value);
            PrivateJournalDirectory.Ensure(env, create: true);
            var destination = Path.Combine(env, contract.Composition.Version.Tag.Value);
            if (Path.Exists(destination))
                throw new IOException("Configuration template directory already exists; it will not be read or overwritten.");
            var temporary = Path.Combine(env, ".templates-" + Guid.NewGuid().ToString("N"));
            PrivateJournalDirectory.Ensure(temporary, create: true);
            try
            {
                foreach (var template in contract.Applications)
                {
                    // A prefix avoids Windows reserved basenames for resource names.
                    var application = Directory.CreateDirectory(Path.Combine(temporary, "app-" + template.Resource.Value));
                    var file = Path.Combine(application.FullName, $"appsettings.{environment.Value}.json");
                    using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    stream.Write(Encoding.UTF8.GetBytes(template.Json));
                    stream.Flush(flushToDisk: true);
                }
                Directory.Move(temporary, destination);
                return destination;
            }
            finally
            {
                if (Directory.Exists(temporary)) OwnedWorkspace.Delete(new DirectoryInfo(temporary));
            }
        });
}
