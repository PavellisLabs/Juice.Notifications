# Licence and registration seams

**Status:** for the session building phase 5, 26 November 2026, from the owner's decisions of that day. It changes neither phase 5's scope
nor its gate.

## 1. Licence (proposed M43b)

The repository is public with no licence, which means all rights are reserved. It becomes **MIT as a whole, providers included**.

1. Add `LICENSE` (MIT, the same holder as Juice.Observability's), set `PackageLicenseExpression` in `Directory.Build.props`, and add a
   licence line to the README.
2. Check whether any package was already published to a public feed. Those versions were published with no licence, so say so in the
   release notes of the first licensed version.

It changes no code. Proposed right after the current milestone.

## 2. Separate registration for five phase 5 parts

Juice.Observability's host will be able to include or leave out some notification features. Build these five parts of phase 5 behind their
own registration, so a host chooses them with its own `Add…()` call. Nothing is inlined in the producer adapter or in the core list of
types:

| Part | Registration |
|---|---|
| Escalation: starting escalations, escalation policies, `alert.escalated` | `AddObservabilityEscalation()` |
| The `observability.action.request.*` types and their route | registered by the action-request code itself |
| Slack and Teams default templates (the chat parts of `ChannelFormatter`) | their own registration; the base registration declares webhook and email templates only |
| Digest windows (`GroupWindowSeconds` → `digestSeconds`) | a separate step of the migration tool |
| The migration tool (I66, I70) | a list of mappers, each registered by the part it belongs to. An endpoint with no mapper installed is reported as needing a mapper and left disabled, never deleted |

Two rules follow from this:
- **The webhooks alias (I69)** answers only for endpoints whose mapper is installed, and lists the others read-only, with the reason.
- **The admin pages (M48)** later follow the host's list of installed modules. Until that list exists, every page shows.

The phase 5 gate is unchanged, and its proof points run with every part registered.
