# Contributing

This is an experimental, unofficial project. Issues and pull requests are welcome.

## Prerequisites

- Windows (the Telemetry Explorer sample, which the tests reference, is a Windows app).
- The .NET 10 and .NET 11 SDKs (the compatibility smoke tests target both).
- Star Citizen with local telemetry enabled, only for updating the schema or action catalog
  and for manual testing. The tests don't need the game.

## Build, test and format

```powershell
dotnet build .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release --filter-method "*SchemaMismatchesAreReportedOnceAndLogged"
dotnet format .\ROBdk97.ScLocalTelemetry.slnx --verify-no-changes
```

CI runs the build, format check, tests, compatibility smoke tests and pack for
every pull request.
The library builds with warnings as errors where they matter: every public member
needs XML documentation, and the public API must match the API files below.

## Rules for tests

- Tests must never trigger a gameplay action in the real game, and must not change
  the game's `user.cfg` or environment variables. Use the fake call invoker in
  `StarCitizenTelemetryClientTests` or the in-process gRPC service in
  `GrpcIntegrationTests`.
- Add tests for behaviour you add or fix, preferably in the existing test files.

## Public API

`src\ROBdk97.ScLocalTelemetry\PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`
list the public API, checked by `Microsoft.CodeAnalysis.PublicApiAnalyzers`. After
adding, removing or changing a public member, update the files with:

```powershell
dotnet format analyzers .\src\ROBdk97.ScLocalTelemetry\ROBdk97.ScLocalTelemetry.csproj --diagnostics RS0016 RS0017 --severity info
```

Run it again if the build still reports RS0016 or RS0017. Removing or changing a
shipped member is a breaking change; mention it in `CHANGELOG.md`. On release, move
new `Unshipped` entries to `Shipped`. For each `*REMOVED*` entry, remove the
corresponding old entry from `Shipped` and omit the marker from the new baseline.

To try an unreleased package locally:

```powershell
dotnet pack .\src\ROBdk97.ScLocalTelemetry -c Release -o .\artifacts
dotnet nuget add source C:\path\to\artifacts --name local-telemetry
```

Replace `C:\path\to\artifacts` with the absolute path to the generated folder.
Add `ROBdk97.ScLocalTelemetry` to your project at the exact version shown in the
generated `.nupkg` filename. Keep NuGet.org enabled for its dependencies.

## Game updates

After a game patch:

1. `.\tools\Update-Proto.ps1` refreshes the protobuf schema and `TelemetrySchema.BundledGameVersion`.
2. `.\tools\Update-Actions.ps1` refreshes `GameActions.cs` and the API files.
3. Map new fields in the appropriate `Models\` files and `Protocol\TelemetryMapper.cs`,
   update schema-version references in `README.md` and `docs\`, and add a `CHANGELOG.md` entry.

See [tools/README.md](tools/README.md).

## Versioning and releases

Versions come from git tags via MinVer; see [README.md](README.md#versioning) for
the policy. To release:

1. Rename `## [Unreleased]` in `CHANGELOG.md` to the new version and date.
2. Move the `PublicAPI.Unshipped.txt` entries to `PublicAPI.Shipped.txt`.
3. Commit, then tag and push: `git tag v0.1.0-preview.1` and `git push origin v0.1.0-preview.1`.

The release workflow runs CI, publishes the package to NuGet.org using
[Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing),
and creates a GitHub release with the packages attached; tags containing `-` are
marked as prereleases. Release notes include the matching changelog section when present, a
link to the complete changelog at the release commit, and GitHub-generated notes
with a comparison to the previous release (or commit history for the first release).
When uploading assets, `gh release create` creates a draft first and publishes it
only after the uploads succeed, so the workflow supports immutable releases.
