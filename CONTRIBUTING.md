# How to contribute

Third-party patches are essential for keeping **Pgnoli** great. We want to keep it as easy as possible to contribute changes. There are a few guidelines that we need contributors to follow so that we can have a chance of keeping on top of things.

We love pull requests from everyone. By participating in this project, you agree to abide by the thoughtbot [code of conduct].

[code of conduct]: https://thoughtbot.com/open-source-code-of-conduct

## Getting Started

* Make sure you have a [GitHub account](https://github.com/signup/free) (It's free!)
* Read the documentation.
* Search in the issues if your problem hasn't already be submitted.
* Submit an issue (assuming one does not already exist).
  * Clearly describe the issue including steps to reproduce when it is a bug.
  * Specify the version on which this bug has been found.
* Fork the repository on GitHub

## Making Changes

* Create a topic branch from where you want to base your work.
  * This is usually the `main` branch.
  * Only target release branches if you are certain your fix must be on that
    branch.
  * To quickly create a topic branch based on main; `git checkout -b
    feature/my_contribution main`. Please avoid working directly on the
    `main` branch.
* Make commits of logical units.
* Make sure your commit messages are explicit. Until the first stable 1.0.0
  release, CI rejects commit subjects and pull request titles starting with
  `fix!:` or `fix(scope)!:` because GitVersion would bump the major version.
* Make sure you have added the necessary tests for your changes.
* If possible, run _all_ the tests (for _all_ .NET versions supported) to assure nothing else was accidentally broken.
* Check the [CI workflow](https://github.com/Seddryck/Pgnoli/actions/workflows/ci.yml) in GitHub Actions.
* If something is broken, try to fix it.

## Continuous integration

The [CI workflow](.github/workflows/ci.yml) builds in Release and tests the library
and public API on .NET 6 through 11. The run summary shows results by framework.
Download `reports` for the TRX files and OpenCover reports, or `packages` for the
NuGet package and symbols. The unit tests enforce at least 10% line coverage on
each framework. The coverage job sends the reports to Codecov.

To reproduce the test runs locally, install the .NET 11 SDK and each target
runtime, then run `dotnet test Pgnoli.sln -c Release`. Use **Run workflow** in
GitHub Actions to verify a branch without publishing.

The separate [client interoperability suite](Pgnoli.InteropTests/README.md)
checks loopback sessions with Npgsql, psql, pgJDBC and Psycopg. See the matrix
for supported scenarios, client versions and focused commands. Each client
has its own CI job and TRX artifact.

### NuGet publishing for maintainers

CI queues pushes to `main` so each build can see earlier version tags. The build
and all four interop jobs must pass before publishing. CI recalculates GitVersion
at the tested commit with fresh tags and checks it against the package archive.
CI requires both `Pgnoli` and `Pgnoli.Server` packages for that version.
Before NuGet login, it reserves `v<version>` on that commit. If the NuGet push
fails, the tag stays reserved. Rerun the failed job after resolving the error.
CI accepts the same tag on the same commit and refuses to move another commit's tag.
The GitHub Release and site refresh follow a successful NuGet push.

Pull requests, feature branches and manual runs never publish. To enable publishing
for this repository, complete these steps in order.

1. Create a GitHub Actions environment named `nuget` and restrict deployments to the `main` branch.
2. On nuget.org, add a [trusted publishing policy](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
   for owner `Seddryck`, repository `Pgnoli`, workflow `ci.yml` and environment `nuget`.
3. Set the **repository** Actions variable `NUGET_USER` to the nuget.org profile name
   that owns the policy. The workflow exchanges its GitHub identity for a short-lived
   publishing credential. Leaving the variable unset keeps the packages as artifacts only.
4. After the next qualifying push to `main`, check **Publish to NuGet** in the run
   and confirm the GitVersion version appears on [nuget.org](https://www.nuget.org/packages/Pgnoli/).

## Preview and publish the site

Use Python 3.11+ and the .NET 8 SDK or newer with the .NET 8 runtime.
From the repository root run `dotnet tool restore` and
`python -m pip install --require-hashes -r build/requirements.txt`. Then run
`python -m unittest discover -s build` and `python build/site_build.py --serve`.
Open [the project preview](http://localhost:8080/Pgnoli/). Omit `--serve` for CI.
Edit `docs` and its table of contents. The disposable copy and HTML live under
`artifacts/site`. The build treats DocFX warnings and broken project links as failures.

Use `python build/site_build.py --guide-only --serve` to work on the guide
without release assets. This skips the generated Reference pages. The guide
examples and diagrams are independent of the compatibility archive.

The default build resolves the latest stable GitHub Release once via the
authenticated `gh` CLI and downloads the archive and checksum by asset ID.
For offline review, download the **compatibility** and **packages** CI artifacts
from one run into the same directory. Run `python build/site_build.py --archive
path/pgnoli-compatibility.zip --serve`. The adjacent `.sha256` file is required,
or pass `--checksum path/to/file`. Pull requests can use these fixtures. A
production build always requires a real release. See the [archive contract](build/compatibility.md).

Keep the repository variable `PGNOLI_PAGES_ENABLED` unset until the first release.
Run **Pages** manually and inspect the preview artifact under `/Pgnoli/`. Confirm
all four matrices name the same package and link the tag commit. Check the
[stable archive URL](https://github.com/Seddryck/Pgnoli/releases/latest/download/pgnoli-compatibility.zip).
Set `PGNOLI_PAGES_ENABLED=true` only after this smoke test. After a successful main
release, CI calls the reusable Pages workflow to refresh the site.

After a successful preview, select **Settings → Pages → Source → GitHub Actions**
and restrict the `github-pages` environment to main. Run **Pages** on main.
Check search, navigation, a nested reference and the old
[design link](https://seddryck.github.io/Pgnoli/design.html#snapshot-semantics).
A failed build leaves the last deployment intact. To roll back, revert the
site change on main and run Pages again, or restore the original branch
source `main:/docs` during the initial cutover.

### Regenerate the API

Keep the matching `Pgnoli.<version>.nupkg` beside the ZIP for `--archive`.
The preview command checks its hash, nuspec version and target set, reads the
DLL and XML pair for each target, then runs the pinned DocFX metadata generator.
It compares public signatures across targets, publishes shared entries once
and lists differences on the API page. Use `<xref:Pgnoli.Messages.Message>`
to link a type. Treat unresolved UIDs as build errors. Inspect the generated
YAML under `artifacts/site/metadata` locally and leave it out of commits.

### Tested C# examples

Place `// sample:unique-name` and `// end-sample` around executable code in
`Pgnoli.ConsumerTests`. Keep setup that the reader needs inside and assertions,
NUnit attributes and fixture plumbing outside. Use `{{sample:imports unique-name}}`
on its own line in a guide to combine regions into a copyable program. The site links each region to its source.

The Answer server uses C# blocks in the guide itself. `answer_programs` in
`build/snippets.py` applies the edits in reading order. Both the example
downloads and `build/check_examples.py` use those complete programs. The
checker compiles them against a supplied package, starts each on a temporary
loopback port and verifies the replies. Add `--backend` when testing a
package with public `BackendParser` to include the optional inspector.

## Verify protocol documentation

Use the [message checklist](.agents/skills/implement-message/SKILL.md) or
[type-handler checklist](.agents/skills/implement-typehandler/SKILL.md) and
the [extension examples](docs/extensions.md). For example, check a changed Query
in the Frontend Q entry and a changed int4 codec under OID 23. Verify the
corresponding row in the preview, its wire example, rejection behavior and
any affected [session](docs/tutorials.md). Explain any lack of documentation
impact in the PR.

For an unreleased local build, start with fresh `artifacts/tests` and
`artifacts/evidence` directories to avoid mixing runs. Use PowerShell from the
repository root with the SDK and runtimes described above. The version below
is a fixture. CI uses the actual GitVersion value.

```powershell
python -m pip install --require-hashes -r build/requirements.txt
$env:PGNOLI_EVIDENCE = "$PWD/artifacts/evidence"
dotnet build Pgnoli.sln -c Release -p:Version=1.2.3
dotnet test Pgnoli.ConsumerTests -c Release --no-build --logger "trx;LogFilePrefix=consumer" --results-directory artifacts/tests
dotnet test Pgnoli.Testing -c Release --no-build --logger "trx;LogFilePrefix=unit" --results-directory artifacts/tests
dotnet pack Pgnoli -c Release --no-build -p:Version=1.2.3 -o artifacts/packages
python build/check_examples.py artifacts/packages/Pgnoli.1.2.3.nupkg
python build/bundle.py 1.2.3 (git rev-parse HEAD)
Copy-Item artifacts/packages/Pgnoli.1.2.3.nupkg artifacts/compatibility/
dotnet tool restore
python -m unittest discover -s build
python build/site_build.py --archive artifacts/compatibility/pgnoli-compatibility.zip --serve
```

Stop on a failed command. The site validates example references, message
coverage, release inputs and built links before serving. Keep generated JSON,
tables, DocFX metadata and HTML out of source control.

## Making Trivial Changes

### Documentation

For changes of a trivial nature to comments and documentation, it is not necessary to create an issue. In this case, it is
appropriate to start the first line of a commit with '(doc)'.

## Submitting Changes

* Push your changes to a topic branch in your fork of the repository.
* Submit a pull request to [Seddryck/Pgnoli](https://github.com/Seddryck/Pgnoli).
* Update your issue to mark that you have submitted code and are ready for it to be reviewed. Include a link to the pull request in the ticket.
* At this point, you're waiting on us. We like to, at least, comment on pull requests within a few business days. We may suggest some changes or improvements or alternatives.

# Some things that will increase the chance that 

## Your issue will be quickly answered:

* Write a good description of your problem in the issue ticket
  * If you've a problem using Pgnoli, post your test (not a screen capture) and explain what you're trying to achieve. Don't forget to post the error (full stack) that you're receiving!
  * If you'd like to suggest a feature, explain why you think it will be valuable and suggest a syntax.

## Your pull request is accepted:

* Link your pull request to an issue that is well documented.
* Write unit tests.
* Write the user documentation.
