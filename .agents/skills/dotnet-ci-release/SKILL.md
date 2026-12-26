---
name: dotnet-ci-release
description: Update or review Pgnoli's .NET targets, GitHub Actions builds, coverage reports, NuGet packages and trusted publishing. Use for delivery changes to the library.
---

# Build and release Pgnoli

## Decide what needs to change

Compare [Directory.Build.props](../../../Directory.Build.props), the
[library project](../../../Pgnoli/Pgnoli.csproj) and the [CI workflow](../../../.github/workflows/ci.yml).
The shared target list applies to the library and both test projects. Build
with an SDK that supports the newest target and run each test target on its
matching runtime. Verify which SDK and runtimes the runner actually selected.

Pgnoli ships a managed library. Keep one package with an assembly per target.
Add platform-specific jobs only when a dependency or behavior needs separate
validation. Update the [contributor instructions](../../../CONTRIBUTING.md)
when the build prerequisites change.

## Validate the affected stages

- For workflow edits, run `actionlint .github/workflows/ci.yml`. Check the
  events, permissions and job dependencies affected by the change.
- For target changes, run focused tests on the affected framework first.
  Verify that both test projects ran on every supported runtime in CI. Check
  the TRX counts and OpenCover reports in the `reports` artifact and confirm
  Codecov received the expected files.
- For packaging changes, build in Release and pack the tested binaries with
  `dotnet pack Pgnoli -c Release --no-build --include-symbols -o artifacts/packages`.
  Inspect the `.nupkg` for the DLL and XML documentation under each
  `lib/<tfm>/` and the matching `.snupkg` for PDBs. Verify that the CI version
  comes from [GitVersion.yml](../../../GitVersion.yml) with full Git history.

## Verify publication boundaries

Pull requests and manual runs can validate the build without publishing.
For the release path, check that only a push to `main` in the upstream
repository can publish after a successful build. The `nuget` environment uses
the `NUGET_USER` repository variable and NuGet Trusted Publishing. The publish
job consumes the build's `packages` artifact. Keep publishing credentials out
of source, test jobs and logs.

Report the tested targets, artifacts inspected and publication status.
Distinguish a skipped publish job from a verified release.
