# App Publisher

Public application publication tool, developed in C# using VSlices. The first use case is initial installation of a Composition on prepared Windows/IIS infrastructure. No deployment functionality is implemented yet.

## Build and execute

```sh
dotnet restore Publisher.sln --configfile NuGet.Config
dotnet build Publisher.sln -c Release --no-restore
dotnet run --project tests/Publisher.RegressionTests -c Release --no-build
dotnet run --project src/Publisher.Hosting -c Release -- scope
```

Requires .NET 10 SDK. All build dependencies resolve from NuGet.org; no organizational feed or credentials are required to build the publisher. Publishing private target applications may require operator-provided credentials independently.

## Scope and decisions

- [Scope elicitation](docs/behavior-matrix-review.md)
- [Technology decision](docs/decisions/001-powershell-to-vslices-csharp.md)
- [First cut](docs/scope/cut-01-landing-initial-installation.md)
- [History](docs/history/README.md)

The CLI is a Hosting realization, not a separate domain or project. Spaces, Work, Grounding and Hosting preserve the template's dependency direction. Desktop UI is a possible future realization. The example CRUD, web host, private Authentication packages, SQL test fixtures and service deployment workflows have been removed from the active build.
