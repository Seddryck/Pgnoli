# Pgnoli compatibility archive, format 1

Install the build dependency with `python -m pip install --require-hashes -r build/requirements.txt`
before reading NuGet metadata or test results locally.

Library CI writes `pgnoli-compatibility.zip` and a SHA-256 sidecar in
`sha256sum` format. The ZIP contains five root UTF-8 JSON files, with no
directory entries. Object keys are sorted, line endings are LF and archive
timestamps are fixed. A breaking change requires a new integer format.

* `manifest.json` contains `format`, NuGet `version`, full source `commit`,
  `packageSha256` for the matching nupkg asset, and `files` mapping each of
  the other four filenames to its lower-case SHA-256.
* `messages.json` lists name, public CLR symbol, direction, code (tag,
  R/subcode or untagged four-byte hex), full example hex, parse visibility
  (public, internal or unregistered), write visibility and evidence. A wire
  fixture checks serialization and dispatch or expected rejection.
* `authentication.json` projects the method, direction, code, parse, write
  and evidence of each authentication variant. These are message operations.
  The host implements credential verification.
* `types.json` records oid, PostgreSQL name, clr, size, modifier, isDefault,
  limitation and text/binary objects with boolean read/write and evidence.
  A round trip covers one sample. Rejection means no factory for that format.
  A limitation narrows the domain even if both operations are implemented.
* `frameworks.json` lists each package target, observed unit runtime major
  (null without evidence) and unit/consumer TRX results. Only a nonempty,
  entirely passing suite is passed. Other states are failed, incomplete or missing.

The four inventories are arrays. The probe compares all measured targets and
requires matching capabilities. Evidence describes these tests only. A passing
probe does not guarantee conformance for every value or client.
