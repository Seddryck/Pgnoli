# Working on Pgnoli

Pgnoli is a .NET library for the PostgreSQL wire protocol. Read the relevant
section of [Protocol design](docs/design.md) before changing an existing wire
format or public API.

## Repository skills

Read the matching skill before implementing a change. Choose it by the contract
being changed.

| Skill | When to use it |
| --- | --- |
| [`/implement-message`](.agents/skills/implement-message/SKILL.md) | Add or change a frontend or backend message. Test the complete frame, parser dispatch, payload and public construction API. |
| [`/implement-typehandler`](.agents/skills/implement-typehandler/SKILL.md) | Add or change a PostgreSQL type mapping. Test OID selection, text or binary field encoding and row integration. |
| [`/dotnet-ci-release`](.agents/skills/dotnet-ci-release/SKILL.md) | Change target frameworks, GitHub Actions, NuGet packaging or publishing. |

For a change spanning both a field and its containing message, test the field
in isolation first, then verify the complete frame. For example, a new value
encoding belongs in a type handler. Changes to column counts or NULL framing
belong in the row serializer.

## Protocol and testing

- Keep message framing in `MessageSerializer`. A message length includes the
  four length bytes and excludes the optional tag. A non-null field length
  counts only its payload bytes.
- Use independently specified wire bytes for encoding and decoding tests.
  A round trip alone can hide matching mistakes in the reader and writer.
- Put implementation tests in [Pgnoli.Testing](Pgnoli.Testing). Exercise public
  usage in [Pgnoli.ConsumerTests](Pgnoli.ConsumerTests) without internal access.
- Use the .NET 11 SDK. Run the smallest relevant fixture first on an installed
  target runtime. The skills include example filters. Expand coverage when a
  shared contract changes. Report the tests and target frameworks run, any
  skipped checks and any runtime roll-forward.

## Documentation checks

For changes to protocol behavior, update the corresponding reference and
[compatibility tests](Pgnoli.Testing/CompatibilityTest.cs). Follow the
[local archive and site checks](CONTRIBUTING.md#verify-protocol-documentation)
and review [the extension examples](docs/extensions.md). Keep tested samples
in the consumer project. Leave generated tables, JSON, YAML and HTML in
`artifacts`. If a change has no documentation impact, say why in the PR.

## Issues and pull requests

- Use `gh` to manage issues and pull requests. Give issues descriptive titles
  and choose the appropriate Pgnoli label, such as `bug`, `enhancement` or
  `documentation`.
- Start new tasks in a dedicated worktree from the latest `origin/main`,
  unless the task targets an existing branch. Name branches for the change,
  such as `fix/bind-length`, `feature/flush-message` or `docs/protocol-skills`.
- Keep changes for each issue together. When revising a single-commit PR,
  fold review fixes into that commit and protect intervening changes with
  an explicit lease when updating the remote branch.
- Describe the behavior change, compatibility impact and validation in the PR.
  Link issues it completes with `Closes #<number>`. Check the
  [CI workflow](.github/workflows/ci.yml) before merging.
