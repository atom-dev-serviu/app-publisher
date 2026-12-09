using Publisher.Grounding;

namespace Publisher.RegressionTests;

public sealed class VerifiedInstallationLedgerTests
{
    private static readonly string Commit = new('a', 40);
    private static VerifiedInstallationEntry Entry(string site, int port) =>
        new(site, "example/" + site, "v0.1", Commit, "/verified/" + site,
            site, port, "http");

    [Fact]
    public void Verified_deltas_reconstruct_without_erasing_previous_participants()
    {
        using var root = new TestDirectory();
        var empty = FileVerifiedInstallationLedger.Read(root.Path);
        Assert.Null(empty.HeadId);
        var initial = FileVerifiedInstallationLedger.Append(root.Path,
            "example/landing", "v0.1", Commit, [Entry("landing", 45100)], baseline: true);
        Assert.Single(initial.Participants);
        var updated = FileVerifiedInstallationLedger.Append(root.Path,
            "example/endorsment", "v0.2", Commit, [Entry("endorsment", 45101)]);
        Assert.Equal(2, updated.Participants.Count);
        Assert.Equal(initial.Participants["landing"], updated.Participants["landing"]);
        Assert.NotEqual(initial.HeadId, updated.HeadId);
        var reloaded = FileVerifiedInstallationLedger.Read(root.Path);
        Assert.Equal(updated.HeadId, reloaded.HeadId);
        Assert.Equal(updated.HeadSha256, reloaded.HeadSha256);
        Assert.Equal(updated.Participants.OrderBy(x => x.Key), reloaded.Participants.OrderBy(x => x.Key));
        Assert.Throws<InvalidDataException>(() => FileVerifiedInstallationLedger.Append(
            root.Path, "example/other", "v0.3", Commit, [Entry("landing", 45102)]));
    }

    [Fact]
    public void Hash_chain_detects_historical_mutation_without_silent_repair()
    {
        using var root = new TestDirectory();
        FileVerifiedInstallationLedger.Append(root.Path, "example/landing", "v0.1", Commit,
            [Entry("landing", 45100)], baseline: true);
        FileVerifiedInstallationLedger.Append(root.Path, "example/endorsment", "v0.2", Commit,
            [Entry("endorsment", 45101)]);
        var files = Directory.GetFiles(System.IO.Path.Combine(root.Path, ".publisher", "states"))
            .OrderBy(System.IO.Path.GetFileName, StringComparer.Ordinal).ToArray();
        Assert.Equal(2, files.Length);
        var bytes = File.ReadAllText(files[0]);
        File.WriteAllText(files[0], bytes.Replace("landing", "landing-mutated"));
        Assert.Throws<InvalidDataException>(() => FileVerifiedInstallationLedger.Read(root.Path));
    }

    [Fact]
    public void Unexpected_files_and_duplicate_baselines_block_state_admission()
    {
        using var root = new TestDirectory();
        FileVerifiedInstallationLedger.Append(root.Path, "example/landing", "v0.1", Commit,
            [Entry("landing", 45100)], baseline: true);
        Assert.Throws<InvalidDataException>(() => FileVerifiedInstallationLedger.Append(
            root.Path, "example/another", "v0.2", Commit,
            [Entry("new", 45101)], baseline: true));
        var unknown = System.IO.Path.Combine(root.Path, ".publisher", "states", ".interrupted.tmp");
        File.WriteAllText(unknown, "incomplete");
        Assert.Throws<InvalidDataException>(() => FileVerifiedInstallationLedger.Read(root.Path));
    }

    [Fact]
    public void Reconciliation_appends_only_missing_observed_entries_and_is_idempotent()
    {
        using var root = new TestDirectory();
        var old = Entry("landing", 45100);
        var added = Entry("endorsment", 45101);
        FileVerifiedInstallationLedger.Append(root.Path, "example/landing", "v0.1", Commit, [old]);
        var first = Directory.GetFiles(System.IO.Path.Combine(root.Path, ".publisher", "states")).Single();
        var original = File.ReadAllBytes(first);
        Assert.Equal(1, FileVerifiedInstallationLedger.ReconcileMissing(root.Path,
            "example/endorsment", "v0.2", Commit, [old, added]));
        var current = FileVerifiedInstallationLedger.Read(root.Path);
        Assert.Equal(2, current.Participants.Count);
        Assert.Equal(original, File.ReadAllBytes(first));
        Assert.Equal(0, FileVerifiedInstallationLedger.ReconcileMissing(root.Path,
            "example/endorsment", "v0.2", Commit, [old, added]));
        Assert.Equal(current.HeadId, FileVerifiedInstallationLedger.Read(root.Path).HeadId);
        Assert.Equal("LED02", Assert.Throws<PublisherOperatorException>(() =>
            FileVerifiedInstallationLedger.ReconcileMissing(root.Path, "example/other", "v0.2", Commit,
                [old with { Port = 45102 }])).Code);
        Assert.Equal("LED02", Assert.Throws<PublisherOperatorException>(() =>
            FileVerifiedInstallationLedger.ReconcileMissing(root.Path, "example/other", "v0.2", Commit,
                [Entry("conflict", 45100)])).Code);
        Assert.Equal(current.HeadId, FileVerifiedInstallationLedger.Read(root.Path).HeadId);
    }

    private sealed class TestDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("verified-ledger-").FullName;
        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Path, true);
        }
    }
}
