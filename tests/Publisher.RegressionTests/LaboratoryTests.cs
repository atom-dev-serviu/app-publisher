using System.Collections.Immutable;
using LanguageExt;
using Publisher.Grounding;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;
using Publisher.Work.Compositions;
using Publisher.Work.Laboratory;
using Publisher.Work.Laboratory.Features;
using Publisher.Work.Profiles;

namespace Publisher.RegressionTests;

public sealed class LaboratoryTests
{
    private static T Success<T>(Fin<T> result) => result.Match(Succ: v => v, Fail: e => throw new InvalidOperationException(e.ToString()));
    private static Profile Profile => Success(Profile.Transform(new(Success(ProfileName.Transform(new("demo"))),
        Success(RepositoryReference.Transform(new("example/composition"))))));
    private static AppHostObservation Observation => new([
        new("product-b", "products/b/B.Hosting.csproj", "/healthz", ["service-a"], []),
        new("service-a", "services/a/A.Hosting.csproj", "/readyz", [], [])]);
    private static CompositionTopology Topology => Success(CompositionTopology.Transform(new(Observation)));
    private static WindowsInstallDirectory Root => Success(WindowsInstallDirectory.Transform(new(@"C:\inetpub\app-publisher-demo")));
    private static LaboratoryProfilePlan Plan => Success(LaboratoryProfilePlan.Transform(new(Profile, Topology, Root,
        Success(LaboratoryPort.Transform(new(5100))))));

    [Fact]
    public void Layout_derives_complete_distinct_loopback_bindings_in_stable_order()
    {
        var plan = Plan;
        Assert.Equal(2, plan.Targets.Count());
        Assert.Equal("product-b", plan.Targets.First().Application.Resource.Value);
        Assert.Equal("http://127.0.0.1:5100/", plan.Targets.First().Binding.Address.Value);
        Assert.Equal("http://127.0.0.1:5101/readyz", plan.Targets.Last().HealthAddress.AbsoluteUri);
        Assert.Equal(@"C:\inetpub\app-publisher-demo\app-service-a", plan.Targets.Last().Destination.Value);
        Assert.All(plan.Targets, t =>
        {
            Assert.Equal(DeploymentEnvironment.Staging, t.Binding.Environment);
            Assert.Equal(t.Binding.Application.SiteName, t.Pool.Value);
        });
        Assert.Equal(plan, Plan);
        Assert.Equal(plan.GetHashCode(), Plan.GetHashCode());
    }

    [Fact]
    public void Rejects_port_overflow_and_reserved_root()
    {
        Assert.True(LaboratoryPort.Transform(new(80)).Match(Succ: _ => false, Fail: _ => true));
        Assert.True(LaboratoryProfilePlan.Transform(new(Profile, Topology, Root,
            Success(LaboratoryPort.Transform(new(65535))))).Match(Succ: _ => false, Fail: _ => true));
        var reserved = Success(WindowsInstallDirectory.Transform(new(@"C:\inetpub\NUL")));
        Assert.True(LaboratoryProfilePlan.Transform(new(Profile, Topology, reserved,
            Success(LaboratoryPort.Transform(new(5100))))).Match(Succ: _ => false, Fail: _ => true));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Bootstrap_checks_conflicts_and_never_registers_after_provision_failure(bool existing, bool failProvision)
    {
        var root = Path.Combine(Path.GetTempPath(), "lab-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var profiles = new FileProfileRegistry(root).CreateAlgebra();
            var bindings = new FileBindingRegistry(root).CreateAlgebra(profiles);
            if (existing) Assert.True(profiles.TryCreate(Profile).Run());
            int calls = 0;
            var composition = new CompositionAlgebra(_ => IO.lift(() => Observation));
            var runtime = new LaboratoryAlgebra(composition, profiles, bindings, bindings,
                _ => IO.lift(() =>
                {
                    calls++;
                    if (failProvision) throw new InvalidOperationException("synthetic provision failure");
                    return LanguageExt.Prelude.unit;
                }));
            var preview = PlanLaboratoryProfile.Get(new(Profile,
                Success(LocalSourceDirectory.Transform(new(Path.GetFullPath(root)))), Root,
                Success(LaboratoryPort.Transform(new(5100))))).Run(runtime);
            Assert.Equal(Plan, Success(preview).Plan);
            Assert.Equal(0, calls);
            var effect = BootstrapLaboratoryProfile.Get(new(Plan));
            Assert.Equal(0, calls);
            var result = effect.Run(runtime);
            Assert.Equal(!existing && !failProvision, result.Match(Succ: _ => true, Fail: _ => false));
            Assert.Equal(existing ? 0 : 1, calls);
            var registered = bindings.List(Profile.Name, DeploymentEnvironment.Staging).Run();
            Assert.Equal(!existing && !failProvision ? 2 : 0, registered.Length);
            Assert.Equal(existing || !failProvision, profiles.Find(Profile.Name).Run().IsSome);
            if (!existing && !failProvision)
            {
                Assert.True(effect.Run(runtime).Match(Succ: _ => false, Fail: _ => true));
                Assert.Equal(1, calls);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
