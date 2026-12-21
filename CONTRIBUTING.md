# Contributing

This project is unofficial and independent of Cloud Imperium Games and Roberts
Space Industries. Contributions must keep the project free, follow the Star Citizen
developer terms and comply with player-control, privacy and security requirements.

Use [GitHub private vulnerability reporting](https://github.com/ROBdk97/star-citizen-local-telemetry/security/advisories/new)
for suspected compromises; do not disclose an incident or live credential in a public
issue or pull request.

This is an unofficial project. Issues and pull requests are welcome.

## Prerequisites

- Windows (the Telemetry Explorer sample, which the tests reference, is a Windows app).
- The .NET 10 and .NET 11 SDKs. The compatibility smoke also targets .NET 8
  deliberately, using a self-contained executable so no global .NET 8 install is needed.
- Star Citizen with local telemetry enabled, only for updating the schema or action catalog
  and for manual testing. The tests don't need the game.

## Build, test and format

```powershell
dotnet build .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release
dotnet test --solution .\ROBdk97.ScLocalTelemetry.slnx -c Release --filter-method "*SchemaMismatchesAreReportedOnceAndLogged"
dotnet format .\ROBdk97.ScLocalTelemetry.slnx --verify-no-changes
```

CI also checks both updater scripts, .NET Standard 2.1/.NET 8, .NET 10 and .NET 11 consumers and mock
networking, core NuGet package validation, and Native AOT consumers:

```powershell
.\tools\Test-UpdateProto.ps1
.\tools\Test-UpdateActions.ps1
dotnet publish .\tests\CompatibilitySmoke\CompatibilitySmoke.csproj -c Release -f net8.0 -r win-x64 --self-contained true
dotnet run --project .\tests\TestingSmoke\TestingSmoke.csproj -c Release -f net10.0 --no-build --no-restore -- --test-legacy "$PWD\tests\CompatibilitySmoke\bin\Release\net8.0\win-x64\publish\CompatibilitySmoke.exe"
dotnet run --project .\tests\CompatibilitySmoke\CompatibilitySmoke.csproj -c Release -f net10.0 --no-build --no-restore
dotnet run --project .\tests\TestingSmoke\TestingSmoke.csproj -c Release -f net10.0 --no-build --no-restore
dotnet run --project .\tests\TestingSmoke\TestingSmoke.csproj -c Release -f net11.0 --no-build --no-restore
dotnet publish .\tests\CompatibilitySmoke\CompatibilitySmoke.csproj -c Release -f net11.0 -r win-x64 -p:PublishAot=true -p:TargetFrameworks=net11.0
.\tests\CompatibilitySmoke\bin\Release\net11.0\win-x64\publish\CompatibilitySmoke.exe
dotnet publish .\tests\TestingSmoke\TestingSmoke.csproj -c Release -f net11.0 -r win-x64 -p:PublishAot=true -p:TargetFrameworks=net11.0
.\tests\TestingSmoke\bin\Release\net11.0\win-x64\publish\TestingSmoke.exe
```

Native AOT publishing needs the Windows C++ build tools and SDK. The publish
command restores runtime-specific assets; if you subsequently build without
`--no-restore`, the SDK restores the normal multi-target assets again as needed.
The library builds with warnings as errors where they matter: every public member
needs XML documentation, and the public API must match the API files below.

## Rules for tests

- Tests must never trigger a gameplay action in the real game, and must not change
  the game's `user.cfg` or environment variables. Use the fake call invoker in
  `StarCitizenTelemetryClientTests` or the in-process gRPC service in
  `GrpcIntegrationTests`, or the optional `TelemetryMockServer` (see
  [offline testing](docs/testing.md)).
- Add tests for behaviour you add or fix, preferably in the existing test files.

## Public API

The core and source-only testing projects' `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`
list the public API, checked by `Microsoft.CodeAnalysis.PublicApiAnalyzers`. After
adding, removing or changing a public member, update the files with:

```powershell
dotnet format analyzers .\ROBdk97.ScLocalTelemetry.slnx --include-generated --diagnostics RS0016 RS0017 --severity info
```

Inspect the generated API diff rather than treating the fixer as approval to
remove shipped members. Removing or changing a shipped member is a breaking
change; document the migration in `CHANGELOG.md`. On release, move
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

Versions come from git tags via MinVer; see [README.md](README.md#versioning).
The library version and game build number are independent.

### Prepare a candidate without publishing

1. Choose an unused version and date the matching section in `CHANGELOG.md`.
   Include breaking changes and link their migration instructions. Update the
   release-tag URLs in the root `README.md` and the core project's
   `PackageReleaseNotes` to the new `v<version>` tag. Those links become live
   only when the reviewed commit is tagged and pushed.
2. Promote pending API entries to `PublicAPI.Shipped.txt`, applying intentional
   removals as described above. Keep the nullable directive in `PublicAPI.Unshipped.txt`.
3. Run the build, tests, format check, updater checks and compatibility checks.
4. Build a package with the intended version, without creating a tag:

   ```powershell
   $version = "1.0.0"
   dotnet pack .\src\ROBdk97.ScLocalTelemetry\ROBdk97.ScLocalTelemetry.csproj -c Release -p:MinVerVersionOverride=$version -o .\artifacts
   ```

5. Inspect the `.nupkg` and `.snupkg`: confirm matching versions, the README,
   XML documentation and symbols. The package must contain `netstandard2.1`,
   `net10.0` and `net11.0`. Try it from a temporary local feed in a consumer app
   before publishing. The testing project is not packaged.

The override is only for local candidate validation. It does not create a tag,
publish a package or change the project's versioning policy.

### Publish the reviewed commit

When publishing is explicitly intended, commit the reviewed files, then create
and push the matching tag, for example `v1.0.0` for a stable release.
The workflow rebuilds that tagged commit; it does not publish your local
candidate artifacts.

Ensure the publishing account and Trusted Publishing policy permit
`ROBdk97.ScLocalTelemetry`.

The release workflow runs CI, publishes the package to NuGet.org using
[Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing),
and creates a GitHub release with the packages attached; tags containing `-` are
marked as prereleases. Release notes include the matching changelog section when present, a
link to the complete changelog at the release commit, and GitHub-generated notes
with a comparison to the previous release (or commit history for the first release).
When uploading assets, `gh release create` creates a draft first and publishes it
only after the uploads succeed, so the workflow supports immutable releases.
