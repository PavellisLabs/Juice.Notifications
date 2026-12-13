# JsonSchema.Net, JsonPointer.Net and Json.More.Net (vendored source)

Source of [json-everything](https://github.com/json-everything/json-everything) at commit
`b821aea246a5e0c9ad9337aaac354aa25cce1449` (25 Oct 2026, the JsonSchema.Net 9.5.0 release, with JsonPointer.Net 7.0.3 and
Json.More.Net 3.0.1), under the MIT License in [LICENSE](LICENSE) (Copyright (c) .NET Foundation and Contributors).

Why it is here: from 9.0.0 the binaries on nuget.org ship with an Open Source Maintenance Fee Agreement (OSMFEULA.txt) instead of a
plain MIT license; that agreement covers the published binaries only, not the source or binaries built from it. Juice.Notifications
(from 0.5.1) builds the same source into its own assembly, so neither it nor the products that use it depend on those binaries.

| Folder | Upstream |
|---|---|
| `JsonSchema/` | `src/JsonSchema` |
| `JsonPointer/` | `src/JsonPointer` |
| `Json.More/` | `src/Json.More` |
| `Meta-Schemas/` | `Meta-Schemas` (2019-09, 2020-12, draft 6 and 7, v1), embedded as upstream embeds them |

Local changes, and nothing else:

- Every type is `internal` (was `public`): nothing of these libraries is part of Juice.Notifications' public API.
- Left out: `JsonSchema/assembly.cs` (only a commented-out attribute), `JsonSchema/PropertyDependenciesKeyword.cs` and
  `JsonSchema/PropertyDependency.cs` (excluded from upstream's own build), `JsonPointer/PropertyNameResolvers.cs` (unused here, and the
  only user of Humanizer).
- `.editorconfig` suppresses the two warnings upstream's projects suppress (CS1570, CA2255).
- The embedded resources keep upstream's manifest names (`Juice.Notifications.csproj`).

Updating: replace the folders from a newer upstream commit whose source is still MIT, repeat the changes above, and run
`Juice.Notifications.Tests` (DataSchemasTests checks the behaviour that matters here, PatternTimeouts included). Security fixes
upstream are ours to watch and bring in.
