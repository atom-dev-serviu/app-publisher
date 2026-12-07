using System.Collections.Immutable;
using System.Xml;
using System.Xml.Linq;
using LanguageExt;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Publisher.Spaces.Definitions;
using Publisher.Spaces.Evidence;

namespace Publisher.Grounding;

// Deliberately restricted static discovery. This does not run, compile or
// evaluate the AppHost or arbitrary MSBuild targets.
public sealed class AppHostInspector
{
    public IO<AppHostObservation> Inspect(LocalSourceDirectory source) => IO.lift(() => InspectTree(source.Value));

    private static AppHostObservation InspectTree(string root)
    {
        if (!Directory.Exists(root)) throw Invalid("Composition source directory does not exist.");
        RequireConfined(root, root);
        var candidates = Directory.EnumerateFiles(root, "*.csproj")
            .Concat(Directory.EnumerateDirectories(root)
                .Where(d => Path.GetFileName(d).StartsWith("AppHost", StringComparison.OrdinalIgnoreCase))
                .SelectMany(d => { RequireConfined(root, d); return Directory.EnumerateFiles(d, "*.csproj"); }))
            .Select(p => { RequireConfined(root, p); return (Path: p, Xml: Load(p)); })
            .Where(p => p.Xml.Root?.Attribute("Sdk")?.Value.StartsWith("Aspire.AppHost.Sdk", StringComparison.Ordinal) == true)
            .ToArray();
        if (candidates.Length != 1) throw Invalid("Exactly one supported Aspire AppHost project is required.");
        var project = candidates[0];
        var directory = Path.GetDirectoryName(project.Path)!;
        var sources = Directory.EnumerateFiles(directory, "*.cs").ToArray();
        if (sources.Length != 1 || Path.GetFileName(sources[0]) is not ("AppHost.cs" or "Program.cs"))
            throw Invalid("Expected a single AppHost.cs or Program.cs in the AppHost directory.");
        RequireConfined(root, sources[0]);

        var references = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in project.Xml.Descendants().Where(x => x.Name.LocalName == "ProjectReference"))
        {
            if (item.AncestorsAndSelf().Any(x => x.Attribute("Condition") is not null))
                throw Invalid("Conditional project references are unsupported.");
            string? Metadata(string key) => item.Attribute(key)?.Value ?? item.Elements().SingleOrDefault(x => x.Name.LocalName == key)?.Value;
            if (string.Equals(Metadata("IsAspireProjectResource"), "false", StringComparison.OrdinalIgnoreCase)) continue;
            if (Metadata("AspireProjectMetadataTypeName") is not null)
                throw Invalid("Custom Aspire project aliases are unsupported.");
            var include = item.Attribute("Include")?.Value ?? throw Invalid("ProjectReference requires Include.");
            if (Path.IsPathRooted(include) || include.Contains('$') || include.Contains('*') || include.Contains('?') || include.Contains(';'))
                throw Invalid("Dynamic or absolute ProjectReference is unsupported.");
            var fullPath = Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
            RequireConfined(root, fullPath);
            if (!File.Exists(fullPath)) throw Invalid("Referenced Hosting project is missing.");
            var relative = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
            var alias = Path.GetFileNameWithoutExtension(fullPath).Replace('.', '_').Replace('-', '_');
            if (!references.TryAdd(alias, relative)) throw Invalid("Ambiguous Aspire project alias.");
        }

        var syntax = CSharpSyntaxTree.ParseText(File.ReadAllText(sources[0]), new CSharpParseOptions(LanguageVersion.Preview));
        if (syntax.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
            throw Invalid("AppHost source contains syntax errors.");
        var unit = syntax.GetCompilationUnitRoot();
        if (unit.DescendantTrivia(descendIntoTrivia: true).Any(t => t.IsKind(SyntaxKind.IfDirectiveTrivia) || t.IsKind(SyntaxKind.ElifDirectiveTrivia)))
            throw Invalid("Conditional compilation is unsupported for static AppHost discovery.");
        var variables = unit.Members.OfType<GlobalStatementSyntax>()
            .Select(x => x.Statement).OfType<LocalDeclarationStatementSyntax>()
            .SelectMany(x => x.Declaration.Variables).ToArray();
        var builders = variables.Where(v => v.Initializer?.Value is InvocationExpressionSyntax i &&
            i.Expression is MemberAccessExpressionSyntax m &&
            m.Expression.ToString() == "DistributedApplication" && m.Name.Identifier.ValueText == "CreateBuilder").ToArray();
        if (builders.Length != 1) throw Invalid("Expected one top-level DistributedApplication.CreateBuilder declaration.");
        var builder = builders[0].Identifier.ValueText;
        var allowedBuilder = new System.Collections.Generic.HashSet<string>(["AddProject", "AddSqlServer", "Environment", "Configuration", "Build"], StringComparer.Ordinal);
        foreach (var id in unit.DescendantNodes().OfType<IdentifierNameSyntax>().Where(x => x.Identifier.ValueText == builder))
            if (id.Parent is not MemberAccessExpressionSyntax member || member.Expression.Span != id.Span ||
                !allowedBuilder.Contains(member.Name.Identifier.ValueText))
                throw Invalid("AppHost builder escapes the supported discovery convention.");

        var invocations = unit.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
        var infrastructure = new Dictionary<string, string>(StringComparer.Ordinal);

        // Some Compositions select between persistent and disposable SQL
        // configurations at runtime. The static topology is unambiguous only
        // when BOTH branches declare the same constant infrastructure name.
        // Do not evaluate the runtime condition, configuration or AppHost.
        var conditionalSqlCalls = new System.Collections.Generic.HashSet<int>();
        foreach (var variable in variables)
        {
            if (variable.Initializer?.Value is not ConditionalExpressionSyntax choice) continue;
            var sqlBranches = new[] { choice.WhenTrue, choice.WhenFalse };
            if (!sqlBranches.All(branch => branch.DescendantNodesAndSelf()
                    .OfType<InvocationExpressionSyntax>().Any(call => Method(call) == "AddSqlServer")))
                continue;
            var names = new List<string>();
            foreach (var branch in sqlBranches)
            {
                var calls = branch.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Where(call => Method(call) == "AddSqlServer").ToArray();
                if (calls.Length != 1 ||
                    RequireMember(calls[0]).Expression is not IdentifierNameSyntax receiver ||
                    receiver.Identifier.ValueText != builder ||
                    Chain(calls[0]).Last().Span != branch.Span ||
                    Chain(calls[0]).Skip(1).Any(call => Method(call) is not
                        ("WithImageTag" or "WithDataVolume" or "WithLifetime")))
                    throw Invalid("Conditional SQL branches must declare one supported constant-name SQL server each.");
                names.Add(Literal(calls[0]));
                conditionalSqlCalls.Add(calls[0].SpanStart);
            }
            if (names[0] != names[1] ||
                !infrastructure.TryAdd(variable.Identifier.ValueText, names[0]))
                throw Invalid("Conditional SQL branches disagree on the infrastructure identity.");
        }
        foreach (var i in invocations.Where(i => Method(i) is "AddSqlServer" or "AddDatabase").OrderBy(i => i.SpanStart))
        {
            var member = RequireMember(i);
            var receiver = member.Expression as IdentifierNameSyntax ?? throw Invalid("Dynamic infrastructure receiver.");
            if (Method(i) == "AddSqlServer" ? receiver.Identifier.ValueText != builder : !infrastructure.ContainsKey(receiver.Identifier.ValueText))
                throw Invalid("Unknown infrastructure resource receiver.");
            if (Method(i) == "AddSqlServer" && conditionalSqlCalls.Contains(i.SpanStart))
                continue; // Already accepted as a pair with the same constant identity.
            var outer = Chain(i).Last();
            var variable = TopLevelVariable(outer) ?? throw Invalid("Infrastructure must have a top-level variable.");
            if (!infrastructure.TryAdd(variable, Literal(i))) throw Invalid("Duplicate infrastructure variable.");
        }

        var aliases = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var declared = new List<(string Resource, string Project, string Health, string? Variable, string[] Waits)>();
        var handled = new System.Collections.Generic.HashSet<int>();
        var supportedMethods = new System.Collections.Generic.HashSet<string>(["WithHttpEndpoint", "WithHttpsEndpoint", "WithReference",
            "WithEnvironment", "WaitFor", "WithHttpHealthCheck"], StringComparer.Ordinal);
        foreach (var i in invocations.Where(i => Method(i) == "AddProject"))
        {
            var member = RequireMember(i);
            if (member.Expression is not IdentifierNameSyntax receiver || receiver.Identifier.ValueText != builder ||
                member.Name is not GenericNameSyntax generic || generic.TypeArgumentList.Arguments.Count != 1 ||
                i.ArgumentList.Arguments.Count != 1)
                throw Invalid("Expected builder.AddProject<T>(constant-name).");
            var alias = generic.TypeArgumentList.Arguments[0].ToString();
            if (alias.StartsWith("Projects.", StringComparison.Ordinal)) alias = alias["Projects.".Length..];
            if (!references.TryGetValue(alias, out var path) || !aliases.Add(alias))
                throw Invalid("Unknown or repeated AddProject type alias.");
            var chain = Chain(i).ToArray();
            var variable = TopLevelVariable(chain[^1]);
            var direct = chain[^1].Parent is ExpressionStatementSyntax { Parent: GlobalStatementSyntax };
            if (variable is null && !direct) throw Invalid("AddProject must be a top-level declaration or expression.");
            var waits = new List<string>();
            string? health = null;
            foreach (var call in chain.Skip(1))
            {
                var name = Method(call);
                if (!supportedMethods.Contains(name)) throw Invalid("Unsupported AddProject fluent operation: " + name);
                if (name == "WaitFor")
                {
                    if (call.ArgumentList.Arguments.Count != 1 || call.ArgumentList.Arguments[0].Expression is not IdentifierNameSyntax dep)
                        throw Invalid("WaitFor must reference a known resource variable.");
                    waits.Add(dep.Identifier.ValueText);
                    handled.Add(call.SpanStart);
                }
                else if (name == "WithHttpHealthCheck")
                {
                    if (health is not null || call.ArgumentList.Arguments.Count != 1)
                        throw Invalid("Expected one literal health check per application.");
                    health = Literal(call);
                    handled.Add(call.SpanStart);
                }
            }
            if (health is null) throw Invalid("Application health check is missing.");
            declared.Add((Literal(i), path, health, variable, waits.ToArray()));
        }
        if (aliases.Count != references.Count || declared.Count == 0)
            throw Invalid("AppHost project references and AddProject declarations do not match.");
        if (invocations.Any(i => (Method(i) is "WaitFor" or "WithHttpHealthCheck") && !handled.Contains(i.SpanStart)))
            throw Invalid("A dependency or health check is declared outside a supported AddProject chain.");

        var applications = declared.Where(a => a.Variable is not null).ToDictionary(a => a.Variable!, a => a.Resource, StringComparer.Ordinal);
        var result = ImmutableArray.CreateBuilder<ApplicationDeclaration>();
        foreach (var app in declared)
        {
            var appWaits = ImmutableArray.CreateBuilder<string>();
            var infraWaits = ImmutableArray.CreateBuilder<string>();
            foreach (var dep in app.Waits)
                if (applications.TryGetValue(dep, out var application)) appWaits.Add(application);
                else if (infrastructure.TryGetValue(dep, out var external)) infraWaits.Add(external);
                else throw Invalid("Unknown WaitFor target: " + dep);
            result.Add(new ApplicationDeclaration(app.Resource, app.Project, app.Health, appWaits.ToImmutable(), infraWaits.ToImmutable()));
        }
        return new AppHostObservation(result.ToImmutable());
    }

    private static XDocument Load(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }
    private static InvalidDataException Invalid(string message) => new(message);
    private static MemberAccessExpressionSyntax RequireMember(InvocationExpressionSyntax i) =>
        i.Expression as MemberAccessExpressionSyntax ?? throw Invalid("Unsupported invocation syntax.");
    private static string Method(InvocationExpressionSyntax i) => i.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        SimpleNameSyntax n => n.Identifier.ValueText,
        _ => ""
    };
    private static string Literal(InvocationExpressionSyntax i) =>
        i.ArgumentList.Arguments.Count > 0 && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax l &&
        l.IsKind(SyntaxKind.StringLiteralExpression) ? l.Token.ValueText : throw Invalid("Expected literal resource or health name.");

    private static IEnumerable<InvocationExpressionSyntax> Chain(InvocationExpressionSyntax start)
    {
        var current = start;
        yield return current;
        while (current.Parent is MemberAccessExpressionSyntax member && member.Expression.Span == current.Span &&
               member.Parent is InvocationExpressionSyntax next)
        { current = next; yield return current; }
    }

    private static string? TopLevelVariable(InvocationExpressionSyntax outer) =>
        outer.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax v } &&
        v.Parent is VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax { Parent: GlobalStatementSyntax } }
            ? v.Identifier.ValueText : null;

    private static void RequireConfined(string root, string candidate)
    {
        var relative = Path.GetRelativePath(root, candidate);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw Invalid("Source reference escapes Composition root.");
        var current = root;
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw Invalid("Linked source roots are unsupported.");
        if (relative == ".") return;
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if ((File.Exists(current) || Directory.Exists(current)) &&
                (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw Invalid("Linked source paths are unsupported.");
        }
    }
}
