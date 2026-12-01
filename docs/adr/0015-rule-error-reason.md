# ADR 0015: A failing rule shows a fixed reason, not its exception

Status: accepted · Date: 2026-11-30 · Issue: #29

Amends: `docs/adr/0003-invoice-model-and-rule-contract.md` (the reason of a throwing rule).

## Context

ADR 0003 makes `RuleSet` catch every exception a rule throws and turn it into a `Fail` result, so one faulty rule cannot hide the others. The reason of that result was built from the exception type and its message. Since the result page (ADR 0012) and the JSON/CSV export (ADR 0013) show every reason, that text reached the user. An exception message can carry extracted values or internal detail, and the exception type is an implementation detail nobody acting on a verdict needs. Every other error path in the UI already shows only a fixed text and logs the exception.

## Decision

- `RuleSet` still catches every `Exception` and continues with the next rule (ADR 0003 unchanged in that respect).
- The `Fail` result of a throwing rule carries the rule's id and the fixed reason `The rule could not be completed (internal error).` (`RuleSet.InternalErrorReason`). It contains neither the exception type nor its message.
- The exception is logged once per throw at `Error` level, with the exception object and the rule id as the structured property `RuleId`.
- `RuleSet` takes an `ILogger<RuleSet>`. The constructor without a logger stays and uses `NullLogger<RuleSet>.Instance`, so existing callers keep working. The application registers its singleton rule set with the logger from dependency injection.
- The `Unchecked` path of ADR 0011 is unaffected: it keys on a `source-quote` `Fail` without `Field`, not on the reason text, so a throwing source-quote rule still makes every present value `Unchecked`.

## Alternatives

- **Keep the exception type, drop the message.** Still shows an implementation detail and gives the user nothing to act on. Rejected.
- **Sanitize the message.** No rule can tell which part of an arbitrary message is safe to show. Rejected.
- **A reason per exception type** (for example a separate text for a timeout). No rule throws on purpose; any throw is a defect, and one text is enough. Rejected.
- **Let the exception escape.** Would let one faulty rule hide every other result (rejected in ADR 0003).

## Consequences

- A user sees that a rule could not be completed, not why; the cause is in the application log with the rule id.
- A `RuleSet` built without a logger loses the exception; tests that do not care use that constructor.
- The reason text is part of the export and is fixed; changing it is a contract change.
- `RuleSet.Rules` is now a read-only view of the rule list, not the internal array, because a caller that cast it to an array could otherwise swap rules past the constructor's checks for non-null rules, unique ids and ordinal order.
