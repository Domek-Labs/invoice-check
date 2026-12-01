# ADR 0014: Quote scope — a quote must support exactly its own field

Status: accepted · Date: 2026-11-30 · Issue: #27

Amended: 2026-12-01 (#41) — an address value is matched part by part near its quote, so an address printed beside the other party's address can pass. See "Amendment of 2026-12-01: address parts" below.

Amended: 2026-12-01 (#43) — rule 4 also accepts numbers on the line directly after the description, unless that line holds another extracted item's description; a quote from the line of an item that was not extracted can then pass. See "Amendment of 2026-12-01: description above its numbers (#43)" below.

Amended: 2026-12-01 (#49) — a line-item value whose quote is found and matches but is not on its item's line is reported as unplaced, not failed. See "Amendment of 2026-12-01: unplaced values (#49)" below.

Amended: 2026-12-01 (#53) — a number, money or date value with a too-long quote gets the rule 1 reason before the value match, and `NumbersIn` joins at most six space-separated groups. See "Amendment of 2026-12-01: length before match (#53)" below.

Amended: 2026-12-01 (#54) — the two limits are constants on `QuoteScope`, no longer on `SourceQuoteRule`; their values and the verdicts are unchanged. See ADR 0019 (`docs/adr/0019-typed-field-path.md`).

Amended: 2026-12-01 (#55) — the parts of the check move out of `SourceQuoteRule` into internal classes; ids, reasons and verdicts are unchanged. See "Amendment of 2026-12-01: where the parts of the check live (#55)" below.

Amended: 2026-12-01 (#61) — rule 3 compares two addresses by their found parts, not by their quotes, so two addresses printed side by side and quoted with the same block can both pass. See "Amendment of 2026-12-01: address parts in rule 3 (#61)" below.

## Context

The source-quote rule (ADR 0007) confirms a value when its quote occurs somewhere in the invoice text and the value follows from it. The review of #9 showed what that still lets through. Its falsification examples, by number:

- **4:** the recipient's name given as `Supplier.Name`, quoted from the recipient's line;
- **5:** the value `Ltd` with the whole document as its quote — the report was `Valid`;
- **15:** the supplier's IBAN given as `Recipient.Iban`, quoted from the supplier's line — the report was `Valid`;
- **16:** `LineItems[1].Quantity` quoted from the line of item 2 — the value itself was `Pass`. Rule 4 below closes this for a quote that lies on item 2's line only, as long as item 2's description is extracted and passes the checks of ADR 0007 (amendment of 2026-12-01, description above its numbers); it does not close every way of taking a value from another item (see "What still passes").

A quote that may be the whole document, or that two fields may share, is too weak a check for "the model never has the last word". This ADR narrows what counts as a supporting quote, with rules a script can decide.

## Decision

### Raw source lines (`SourceLines`)

`src/InvoiceCheck/Validation/SourceLines.cs` splits the **raw** source text into lines at `\r\n`, `\n`, `\r` and `\f` (the page break of ADR 0008). Every piece between two line ends is a line, blank and whitespace-only lines included, numbered from 1 by position; an empty text is one blank line. `\r\n` is one line end, `\n\r` two.

Each line is normalised on its own with `TextNormalizer` (unchanged). The lines that are not empty after normalisation are joined with **exactly one space**; a blank line keeps its number but adds nothing to the text. The joined text therefore equals `TextNormalizer.Normalize(sourceText)`, the text the `quote not found in document` check searches. An **occurrence** of a quote is a match of the normalised quote in that text (ordinal, overlapping matches included), mapped back to the raw line of its first and of its last character. A normalised quote is trimmed, so neither character falls on a joining space. The window searched is the whole text; the line span of each occurrence is what the rules below restrict. Joining with nothing, with `\n`, or with one space per blank line would let a quote pass `quote not found` but have no occurrence here.

The **line span** of an occurrence is `last line − first line + 1`, blank lines included. An occurrence is **admissible** when its span is at most 3 lines.

### Check order per value

The checks of ADR 0007 run first and are unchanged: `quote missing` → `quote not found in document` → `value does not match its quote`. Only a value that passes them goes through the new rules, in this order; the **first** failing check gives the value's one reason:

1. **Quote length.** A normalised quote longer than 160 characters fails: `quote too long (<n> characters, at most 160)`, `<n>` being the normalised length.
2. **Quote span.** At least one occurrence must be admissible; otherwise `quote spans more than 3 lines`.
3. **No shared occurrence between fields of the same kind.** Kinds: party name (`Supplier.Name`, `Recipient.Name`), address, VAT ID, IBAN. Two values of the same kind fail when there is **no pair of non-overlapping admissible occurrences**, one for each quote; ranges are compared as character ranges in the normalised text, which preserves the order of the raw text. The value's reason is `quote shared with <other path>`. The rule is pairwise; with more than one partner the reason names the first in walk order (today only two parties exist).
4. **Line items stay on their line.** For each line item whose `Description` passed, each of `Quantity`, `UnitPrice` and `NetAmount` must have an admissible occurrence that **shares at least one raw source line** with an admissible occurrence of the `Description` quote; otherwise `quote not on the line of item <i>` (1-based). A wrapped description counts with every line it spans; no further lines are added.

### Operator decisions on the open points

- **Which occurrences rules 3 and 4 use:** only the admissible ones — those that rule 2 accepts (within 3 lines). An occurrence the span rule rejects can neither prove a separate printing (rule 3) nor put a value on its item's line (rule 4).
- **A value that already failed rule 1 or 2 still counts as a partner in rule 3.** It keeps its own first reason, so `Fields` has no duplicates, and the partner can fail with `quote shared with <path>`. Example: `Supplier.Name` quoted with a 170-character line that holds the recipient's name fails rule 1; `Recipient.Name`, quoted from inside that line, fails rule 3.
  - Consequence of combining this with the first decision: a partner that failed rule 2 has **no** admissible occurrence, so no pair exists to compare and it makes no value fail. Treating the empty set as "nothing separate" would fail every same-kind value next to any quote spread over four lines, shared or not.
- **"Description passed" in rule 4** means it passed the checks of ADR 0007 and rules 1 and 2 (rule 3 does not apply to descriptions). If the `Description` is missing or failed any of them, rule 4 does not apply to that item; its other values are judged by rules 1–3 only. The mandatory-fields rule (ADR 0006) already reports a missing description.

### One result, one reason per value

Rules 3 and 4 need every value before they can decide, so the rule collects one reason per path and emits the offending paths in walk order at the end (ADR 0007). The outcome of rule 3 is decided on the state after rules 1 and 2 for every value, so it does not depend on the order pairs are visited in. `Fields` keeps the walk order and has no duplicates. The reasons use invariant culture and never contain a value or a quote, only paths, counts and item numbers (ADR 0005 convention).

The per-value status order of ADR 0011 is unchanged: the new reasons reach a value's verdict through `Fields` like every other source-quote reason, and `CheckReport` needs no change.

### Thresholds

- **160 characters.** Longer than any single printed field line on an ordinary invoice (a full line-item row of the sample is under 45 characters) and short enough that a quote cannot be a paragraph or a page.
- **3 lines.** An address block (street, postcode and town, perhaps a building) or a wrapped description fits; a whole party block with name, address, VAT ID and IBAN usually does not.

Both are constants on `QuoteScope` (`MaxQuoteLength`, `MaxQuoteLines`; on `SourceQuoteRule` before #54, see ADR 0019); they are not configurable, so the same invoice gives the same verdict on every machine.

## What still passes

These rules are textual; they make the quote small, local and owned by one field, but they cannot know what a field means:

- **A value from the right line but the wrong column**, such as the unit price given as the net amount when both are on the item's line. Telling them apart needs layout or column positions (issue OoS).
- **A truncated value** (review example 3 of #9): `Sample` taken from `Sample Supplier Ltd` is contained in its quote and passes.
- **Semantically wrong but textually present values** in general: a value quoted from a short passage that belongs to a different field of another kind (the recipient's postcode as the invoice number), a total taken from the wrong total line, or two fields of the same kind swapped (supplier and recipient IBAN each from the other's line — each quote is its own occurrence, so nothing is shared).
- **Two printings of the same text** count as separate: an IBAN printed twice may confirm both parties. That is correct when the invoice really names the account twice and a gap when it does not.
- **An address part from the other party's column** (amendment of 2026-12-01): when the two addresses are printed side by side, a part of one address that also occurs in the other party's column within the window is accepted; text matching cannot tell the columns apart.

- **Values taken from another line item** in three ways that rule 4 accepts, because it asks only for one shared source line between *any* admissible occurrence of the value's quote and *any* admissible occurrence of the Description quote:
  - a 2- or 3-line quote that spans the item's own line and the line of another item; the occurrence shares the item's own line with the description, so the value of the other item passes;
  - a short numeric quote, such as `1`, that matches inside another number on the item's own line (the `1` in `100,00`); occurrences are not bound to token boundaries;
  - a Description quote that occurs on several item lines, such as `20 %`; every one of those lines then counts as the item's line.
- **A value from the line of an item that was not extracted** (amendment of 2026-12-01, description above its numbers): when the next item's description is missing from the answer, fails the checks of ADR 0007 or has no admissible occurrence, its line directly below the item's description counts as the item's numbers line, so item 1's quantity quoted from item 2's line passes. With item 2 left out, `net-total` (ADR 0004) compares the printed net total with a sum that lacks item 2's net amount and fails, as long as the net total and every extracted line's net amount are present (otherwise it is not applicable) and item 2's net amount is not zero.
- **A same-kind value whose partner is absent or rejected.** Rule 3 decides only when the partner value of the same kind passed the checks of ADR 0007 and has at least one admissible occurrence (within 3 lines): the recipient's IBAN given as `Supplier.Iban`, with no `Recipient.Iban` extracted, or with one whose quote is not found, passes.
- **A truncated partner that also occurs elsewhere.** If the partner value is cut short (`Ltd` as `Recipient.Name`) and its text also occurs at another place, a non-overlapping pair exists and rule 3 no longer fails the misassigned value (the recipient's name as `Supplier.Name`, review example 4).

All of these pass the source-quote rule. In the demonstrated cases other rules often still make the report `NotValid` — the line-item arithmetic for a quantity or price from another item, the mandatory-fields rule for a missing value — but not always: the last two cases can end in a `Valid` report.

Closing these needs knowledge of what a field means on the page — labels, columns, blocks — which a deterministic check over the text layer does not have. The arithmetic, identifier and mandatory-fields rules (ADR 0004–0006) catch part of it.

## Limits of the approach

Textual quote matching cannot bind a value to its field with certainty. Deterministic rules over the text layer can narrow the gap — make a quote short, local and not shared — but not close it: knowing that a number is the quantity of item 1, or that a name belongs to the supplier, needs layout (columns, blocks, positions) or semantics (labels and their meaning), which are out of scope here. The next lever is the extraction prompt: asking the model for short quotes that cover one field only, from the field's own line, is expected to reduce the bypasses above at their source. Issue #32 makes that change, with the limits of rules 1 and 2 filled into the prompt from `MaxQuoteLength` and `MaxQuoteLines` (ADR 0011, amendment); the effect is expected, not measured — the live repeatability test of #14 (ADR 0018) is where it can be measured.

**Amendment (#14): prompt wording.** The review of #32 found three places where the prompt (`src/InvoiceCheck/Extraction/Prompts/extract-invoice.md`) asked for something the rules above do not, or did not ask for something they allow. The wording now says:

- A quote contains the value **as printed**; amounts, quantities, rates and dates are converted only in `value` (prompt rules 7 to 9), never in the quote. The checks of ADR 0007 read the printed form, so a reformatted quote is `quote not found in document`.
- A quote must not be a **longer** passage that also holds other fields' values. Fields of **different** kinds may share the same printed text: on an invoice with a single line item whose net amount is printed once, on that item's line, the item's net amount and the net total may both quote that line (rule 4 keeps the net amount on its item's line, and nothing forbids the net total from quoting it). Two values of the **same** kind — the supplier's and the recipient's name, address, VAT ID or IBAN — never share one printing (rule 3).
- Prompt rule 5 is changed, not added to: each party's values are quoted from where they are printed for that party — the supplier's block or the supplier's footer, the recipient's block — never from the other party's block; a VAT ID or IBAN often stands in the footer rather than in the address block. The old wording ("from the supplier's block") pushed the model to quote a footer identifier from somewhere it is not printed.

No rule, threshold, schema or report changes. `ExtractionPromptTests` pins the new sentences and that the old rule 5 sentence is gone. Whether a real model follows the wording is measured by the live repeatability test (ADR 0018), not by unit tests.

## Amendment of 2026-12-01: address parts (#41)

**Context.** Many invoices print the supplier's and the recipient's address side by side. PDF text extraction joins the two columns line by line, so each address is spread over several raw lines with the other party's text in between (`1 Sample Street 2 Example Road` / `1010 Sampletown 1020 Exampleville` / `Sampleland Exampleland`). No contiguous passage then holds `1 Sample Street, 1010 Sampletown, Sampleland`, the model quotes one line, and the value failed with `value does not match its quote` on a correct invoice. The same happened when the printed separator differs from the one in the value (`1 Sample Street • 1010 Sampletown` against `1 Sample Street, 1010 Sampletown`).

**Decision.** `Supplier.Address` and `Recipient.Address` are matched part by part; every other path is unchanged.

1. **Parts.** The raw value is split at `\r\n`, `\n`, `\r` and `,`, then each piece is normalised with `TextNormalizer` (which trims) and empty pieces are dropped. The split comes first because normalising turns line breaks into spaces. A value with one part behaves exactly as before.
2. **Quote.** The quote must still occur in the source text (`quote not found in document`) and must contain the **first part** (otherwise `value does not match its quote`). For the two address paths this replaces the ADR 0007 check "value derivable from the quote"; rules 1 and 2 then apply to the quote unchanged.
3. **Anchors and window.** Every admissible occurrence of the quote (rule 2) is an anchor. For an anchor whose first raw line is `f`, the window is raw lines `f` to `f + MaxQuoteLines − 1` (3 lines, the same constant). A part after the first is found when it has an occurrence in the normalised source text whose first **and** last raw line lie inside the window; it may itself span lines inside the window. The value passes when at least one anchor finds every part.
4. **Reason.** When no anchor works, the value fails with `address part <n> not found near its quote`. `<n>` is the 1-based position in the value of the **first failing part of the first admissible anchor in text order**: anchors on lines 1 and 6, the first lacking part 3 and the second lacking part 2, give `address part 3`. The reason names a position, never the part's text (ADR 0005 convention, above).
5. **Order.** The part check runs after the ADR 0007 checks and after rules 1 and 2, only when those passed. A value that fails it keeps that reason and, like a value that failed rule 1 or 2, still counts as a partner in rule 3 with its admissible occurrences. *Revised by #61:* in rule 3, a pair in which either address already has a reason is compared through these quote occurrences; a pair of two addresses without a reason is compared by their found parts (see "Amendment of 2026-12-01: address parts in rule 3 (#61)").

**Why a window.** It keeps a part from being taken from an unrelated block further down the page — the other party's town in the footer, a branch address — while still covering an address block of three lines whose parts are interleaved with the other column. Using the same constant as rule 2 means a part is accepted only where a 3-line quote of the whole block would have been.

**Remaining limit.** A part that also occurs in the other party's column inside the window is accepted (see "What still passes"); telling the columns apart needs layout positions, which this check does not have.

**Alternatives.** Searching the parts anywhere in the document (no locality at all; any town on the page would confirm). Requiring each part on consecutive lines after the quote (breaks addresses whose lines hold other text in between, the case this amendment exists for). Asking the model for a multi-line quote of the joined columns (the passage holds the other party's address and would fail rule 1 when longer than 160 characters; it failed rule 3 as well until #61, which compares two addresses by their found parts, so a block within the limits now passes for both). Reporting the first part missing from every window (with anchors lacking different parts no such part exists, so the reason would have no position).

**Consequences.** An address printed beside the other party's address passes when each of its parts lies within 3 lines of the quoted first line; a part printed further away fails with its position. `SourceQuoteRule` and the README describe the step.

## Alternatives

- **One source line per quote.** Breaks addresses and wrapped descriptions, which are commonly printed over two or three lines. Rejected in favour of a 3-line span.
- **Share by start position** (two quotes are shared when they start at the same place). A different prefix around the same text sidesteps it (`IBAN QZ00 …` versus `QZ00 …`). Rejected; overlap of character ranges is used.
- **Rule 4 within a 3-line window around the description.** Adjacent items lie within that window, so review example 16 would pass. Rejected; a shared line is required.
- **Compare a partner that failed rule 2 through all of its occurrences** in rule 3, instead of only the admissible ones. It would fail a value whose only occurrence lies inside the partner's rejected long quote, and it would not fail same-kind values that merely sit next to a long quote. Not chosen: the operator decided that rules 3 and 4 use admissible occurrences only, the impact is low, and the report is `NotValid` in that case anyway, because the partner itself fails rule 2.
- **Lines in `TextNormalizer`.** Would change a public helper every caller relies on and the text the `quote not found` check searches. Rejected; `SourceLines` normalises per line and proves its joined text equal to `TextNormalizer.Normalize`.
- **Configurable thresholds.** Would make the verdict depend on settings. Rejected for now.

## Consequences

- Extraction must quote each value from its own line or block: a quote of more than 160 characters, or one that spans more than three lines, fails.
- Two parties cannot both be confirmed by one printing of a name, address, VAT ID or IBAN.
- When an item's description is confirmed, a line-item quantity, unit price or net amount needs at least one admissible occurrence that shares a source line with at least one admissible occurrence of the Description quote. A quote of another item's line alone fails when that item's description is extracted and passed; otherwise the line directly after the description counts (amendment of 2026-12-01, description above its numbers). A wider quote that also covers the item's own line, a digit fragment on that line, or an ambiguous description still passes (see "What still passes").
- The shared sample invoice still yields `Valid`: every quote is one line, under 160 characters, and party values come from different lines.
- `SourceQuoteRule` and `SourceLines` link this ADR; ADR 0007 points here.

## Amendment of 2026-12-01: description above its numbers (#43)

**Context.** Some invoices print an item's description on one line and its numbers on the next:

```
Handling surcharge
2  %  25  12,00  3,00
```

Rule 4 required quantity, unit price and net amount to share a raw line with the description, so all three failed with `quote not on the line of item 2` on a correct invoice.

**Decision.** Rule 4 gets one more way to be on the item's line. An admissible occurrence of `Quantity`, `UnitPrice` or `NetAmount` also counts when:

1. it lies wholly on the raw line **directly after** the last line of an admissible occurrence of the item's `Description` quote, and
2. that following line holds no admissible occurrence of **another** item's `Description` quote. Every other item's description that passed the checks of ADR 0007 counts here, whatever its own later reason, so a doubtful description still blocks the line below it.

One line only. Numbers two lines down still fail, and a blank line in between counts as that line (blank lines keep their number, see "Raw source lines"). Numbers on the line above the description still fail. "Description passed" keeps its meaning (operator decisions above).

**Why one following line differs from the rejected 3-line window.** The window was rejected because adjacent items lie inside it: item 1's quantity quoted from item 2's line would pass (review example 16). The following line is accepted only when no other item's description is on it, which is exactly the line of example 16: there item 2's description stands on the line after item 1, so a quote from it still fails. And it is one line in one direction, so the numbers of the next item, which come after that item's own description, are never reached.

**Unit.** `LineItems[i].Unit` (ADR 0003, amendment of 2026-12-01, unit) is not a rule-4 field; its quote is checked by ADR 0007 and rules 1 and 2 only.

**What still passes.** A number quoted from the line directly after an item's description when the item printed on that line was not extracted, or its description failed the checks of ADR 0007 or has no admissible occurrence: that line then holds no admissible occurrence of another item's description, so it counts for the item above, whether or not that item has numbers on its own line. Review example 16 with item 2 left out passes this rule (`SourceQuoteRuleTests`). What catches it is `net-total` (ADR 0004): it compares the printed net total with the sum of the extracted lines' net amounts, which lacks the left-out item's amount, so it fails as long as the net total and every extracted line's net amount are present (otherwise it is not applicable) and the left-out item's net amount is not zero. The line-item arithmetic often fails as well. Text matching cannot close it (see "What still passes" above).

**Alternatives.** Any following line up to the next description (reaches arbitrarily far down, into totals or footers). A 3-line window (rejected above). Asking the model to quote description and numbers as one 2-line passage (the quote would also hold the other values of the line and pass anyway under the existing shared-line test; it is still accepted, but cannot be relied on).

**Consequences.** `SourceQuoteRule` rule 4 and the README describe the step. Review example 16 still fails, both in `SourceQuoteRuleTests` (with item 2 extracted) and in the pipeline test with the shared sample.


## Amendment of 2026-12-01: unplaced values (#49)

**Context.** Rule 4 failed a line item's quantity, unit price or net amount whose quote is found in the document and matches the value, but is not printed on the line of the item's description (or the line directly below it). Some layouts put these numbers further away: a short code line between the description and its numbers, or a single-item invoice where the model quotes the net amount from the totals block because the same figure is printed there. The value is correct, the quote is real, and the arithmetic rules (`line-item-amount`, `net-total`) still check the number; failing the whole invoice treats an unconfirmed placement like a contradiction. Widening the rule line by line has been tried twice (one line below, the amendment above); a third widening would not end the series.

**Decision.** Rule 4 no longer fails. A value whose only source-quote offence is rule 4 is **unplaced**: the quote was found, the value matches it, but code could not confirm that it belongs to its item's line.

- `SourceQuoteRule` puts rule-4 paths into `RuleResult.Unplaced` (ADR 0003, amendment of 2026-12-01, unplaced), in walk order, never into `Field` / `Fields`. Every other offence is unchanged.
- Other offences present → `Fail`; `Fields` names only the other paths; the reason lists them as before, followed by `; unplaced: <path> (quote not on the line of item <i>)` per unplaced path.
- Only unplaced paths → `Pass`; the reason is `<n> values checked; every quote found in the document and matching its value; unplaced: <path> (quote not on the line of item <i>); …` and ends with a period.
- No offence → unchanged.
- The report gives such a value the status `Unplaced` (ADR 0011, amendment of 2026-12-01), shown as `Line not confirmed` (ADR 0012, amendment of 2026-12-01). A value that another rule fails stays `Fail`.
- What rule 4 checks is unchanged: which descriptions count, the line below, and the blocking of that line by another item's description (a description that passed ADR 0007 still blocks it).

**Why this still meets "the model never has the last word".** An unplaced value has passed every deterministic check that can decide it: its quote occurs in the document, the value is derived from that quote (ADR 0007), the quote is short and local (rules 1 and 2), and the arithmetic rules check the number against the other numbers of the invoice. What code could not confirm is its position, and the report says exactly that: the value is never shown as `Pass`, it carries its own status, label and reason. A report can therefore be `Valid` with unplaced values; nothing about such a value is presented as more certain than it is.

**Limit.** An unplaced value is confirmed by its quote and by the arithmetic rules, not by its position. On a multi-item invoice where an unplaced number happens to equal a number of another item, the placement can be wrong without any rule noticing. The status makes every such case visible to the user; it does not close it.

**Alternatives.** A third widening of rule 4 (two lines, or up to the next description): the series would continue with the next layout, and every widening lets more misassigned numbers pass silently as `Pass`. A layout heuristic (columns, positions): needs layout data the text layer does not have. Keeping the `Fail`: a correct invoice is shown as not valid, so users learn to ignore the verdict.

**Consequences.** `SourceQuoteRule`, `RuleResult`, `CheckReport`, `StatusPresentation`, the start-page legend, the JSON and CSV export and the README describe the change. The tests that expected `quote not on the line of item <i>` as a failure now expect the unplaced outcome; review example 16 is still `NotValid`, through `line-item-amount`.

## Amendment of 2026-12-01: length before match (#53)

**Context.** The value match of ADR 0007 ran before rule 1. For a number or money value it calls `NumbersIn`, which tried every contiguous sequence of space-separated digit groups of a run, so its cost grew faster than quadratically with the run length. A long quote of space-separated digits therefore cost time before it was rejected as too long.

**Decision.**

- **Order.** `quote missing` and `quote not found in document` stay first. Then, for a number, money or date value (a `decimal` or `DateOnly`), a quote longer than `MaxQuoteLength` gets `quote too long (<n> characters, at most 160)` at once: `NumbersIn` and `DatesIn` never run on it, and the value is not a candidate for rules 3 and 4. A text or identifier value (name, address, VAT ID, IBAN, currency, description, number) keeps the order above: the cheap containment match runs first, and a matching value stays a candidate with its rule 1 reason, so it still counts as a partner in rule 3 and as a blocking description in rule 4.
- **The one changed reason.** A number, money or date value whose too-long quote does not contain the value now gets the too-long reason instead of `value does not match its quote`. Every other reason, their order and the candidate set of text values are unchanged. Dropping number and date values with a too-long quote from the candidates changes nothing in rules 3 and 4: rule 3 compares party values, which are all text, and in rule 4 only descriptions block a line, and a line-item number with a reason is skipped there.
- **Group bound.** `NumbersIn` joins at most `MaxJoinedGroups` = **6** (now `QuoteReading.MaxJoinedGroups`, see the amendment of #55) space-separated parts into one reading. A space-grouped amount has a first group of 1–3 digits and further groups of exactly 3; its decimal group is attached to the last part by `,` or `.` (a space is never a decimal point), so it adds no part: `12 345 678,90` is 4 digit groups in 3 parts. Six parts cover every amount below 10^18 with its decimals. Joined readings of neighbouring numbers such as `2 10,00` are unchanged. With the bound, a run within the length limit costs at most six readings per part.

**Proof.** `tests/InvoiceCheck.Tests/Validation/SourceQuoteRuleTests.cs`: a gross total of 99,00 with a 161-character quote holding only 120,00 gets the too-long reason, and so does a date; `quote missing` and `quote not found` keep their place; a quote of 5,000 space-separated groups placed in the source text is rejected as too long in well under one second; `NumbersIn` of seven groups returns every reading of up to six parts and not the one joining all seven, and still reads `1 234,56` as 1234.56 and `12 345 678,90` as 12345678.90. `APartnerThatFailedTheLengthRuleStillCountsInTheSharingRule` and `A160CharacterQuotePassesAndA161CharacterQuoteFails` pass unchanged.

**Alternatives.** Rule 1 first for every value: a text value with a too-long quote would stop counting as a partner in rule 3, so other values' reasons would change. Keeping the old order and only bounding `NumbersIn`: a long quote would still be read for numbers and dates before it is rejected. A bound in characters instead of groups: it would depend on the separators and could cut an amount with dot-grouped thousands.

## Amendment of 2026-12-01: where the parts of the check live (#55)

**Context.** `SourceQuoteRule.cs` held five checks plus the number, date and currency readers in one file of more than 600 lines; its header comment had drifted from the walk order (it omitted `TaxExemptionNote` and `Unit`).

**Decision.** The rule keeps its id, its one `RuleResult` (with `Unplaced`), its reasons and their order. Only the code moves, into internal classes in `src/InvoiceCheck/Validation/Rules/`:

| Part | Class |
|---|---|
| Walk, one reason per path, the result | `SourceQuoteRule` (orchestration only) |
| Reading numbers, dates and currencies from a quote; `MaxJoinedGroups`; the printed currency forms (`€`, `$`, `£`, `Fr.` and the codes; names stay in `CurrencyNames`) | `QuoteReading` |
| Quote missing, not found, value match (ADR 0007), length before match for numbers and dates | `QuoteMatchCheck` |
| Rule 1 (length) and rule 2 (line span), the admissible occurrences | `QuoteSpanCheck` |
| Address parts | `AddressPartsCheck` |
| Rule 3 (sharing) | `QuoteSharingCheck` |
| Rule 4 (line item locality, unplaced) | `LineItemLocalityCheck` |
| A value that passed ADR 0007, with its admissible occurrences | `QuoteCandidate` |

The public reason constants (`QuoteMissing`, `QuoteNotFound`, `ValueMismatch`, `QuoteSpansTooManyLines`) stay on `SourceQuoteRule`. The header comment of `SourceQuoteRule` lists the walk order of `InvoiceValues.Walk`, including `TaxExemptionNote` and `Unit`.

**Alternatives.** Separate rules with their own ids per check: changes the report output and the rule list, which this cleanup does not. Leaving one file: every change to one check meant reading all five.

**Consequences.** Each helper has its own test class; `SourceQuoteRuleTests` keeps every expected value and calls `QuoteReading.NumbersIn` where it called `SourceQuoteRule.NumbersIn`. The test project sees the internal helpers through `InternalsVisibleTo`.

## Amendment of 2026-12-01: address parts in rule 3 (#61)

**Context.** Manual testing with a common layout found a false `NotValid`. The supplier's and the recipient's address are printed in two columns, and the text layer is read line by line (ADR 0008), so each line holds one line of both addresses (`Elm Road 4 Harbour Street 17` / `4020 Northtown 80331 Southcity` / `Sampleland Exampleland`). The model quotes this three-line block for both `Supplier.Address` and `Recipient.Address`, because no passage holds only one address. The part check (#41) confirms each address: every part is found near its quote. But rule 3 compared the two quote ranges, which overlap, so both addresses failed with `quote shared with …`, although six different, non-overlapping pieces of text confirm them.

**Decision.** For `Supplier.Address` and `Recipient.Address`, rule 3 compares the found parts instead of the quotes. Names, VAT IDs and IBANs are unchanged.

1. **Placement.** A placement of an address is one admissible quote occurrence (the anchor, as in the part check) together with one occurrence of every part: the first part takes an occurrence that lies inside the anchor's character range (any of them, when it occurs more than once there); every further part takes an occurrence inside the anchor's window (raw lines `f` to `f + MaxQuoteLines − 1`), exactly as the part check searches it. Only anchors that find every part have placements.
2. **Rule 3 for two addresses.** The two are **not shared** when one placement of each exists such that no part occurrence of the one overlaps a part occurrence of the other (character ranges in the normalised text, as before). Otherwise both fail with the existing reason `quote shared with <other path>`. The part occurrences of one address may overlap each other; only the two addresses are compared.
3. **One-part addresses.** An address with one part has one placement per admissible occurrence, whose one range is that occurrence (the whole quote, not the part inside it): it takes part in item 2 with its whole quote occurrence as its one range. The comparison equals the previous quote comparison only when both addresses have one part. In a mixed pair — one address with one part, the other with several — the one-part range is compared against the other address's found parts, not against its quote: the pair can be separate although the two quotes overlap (a side-by-side block quoted for the other address), and shared although they do not (the one-part quote is the only occurrence of one of the other address's parts).
4. **Addresses with a reason.** An address that already has a reason — the part check (`address part <n> not found near its quote`), rule 1 or rule 2 — has no placements: for rule 1 or 2 the part check never ran, and a failed part check has no complete placement. When **either** address of a pair has no placements, the pair is compared by quote occurrences, as before. The address keeps its own reason; its partner is judged as before (item 5 of the address-parts amendment, revised).
5. **Symmetry and order.** The pair test is symmetric, and rule 3 is still decided on the state after rules 1, 2 and the part check, before any `quote shared with` reason is recorded; both addresses of a pair that is not separate fail, independent of walk order.
6. **Search.** The placements are searched with backtracking over the parts of the one address; after each choice, every part of the other address must still have an occurrence that overlaps none chosen so far, else the branch is dropped. The cross product of all choices is never built; addresses have few parts, but a short part (a country name) can occur many times.

**Why the found parts.** Rule 3 exists so that one printing cannot confirm two values. For an address, the parts that were actually found are a better test of that than the quote: the quote of a side-by-side layout necessarily covers both columns, while the parts lie in one column each. One printed address used for both values still fails, because every placement of either address uses the same ranges.

**Remaining limit.** A part that both addresses share in their text (the same country in both columns) is accepted only when it is printed twice; when it is printed once inside both windows, the pair fails as shared, although the other parts are separate. Telling the columns apart needs layout positions.

**Alternatives.** Comparing only the first parts (the street lines): a pair whose other parts are all one printing (one town, one country) would pass. Comparing the windows (raw lines) of the two anchors: side-by-side columns share every line, so the case would still fail. Reading the text layer column by column (layout analysis): out of scope (ADR 0008). Changing the extraction prompt to quote each column separately: the joined text holds no passage of one column only, so the model cannot comply. Using placements also for a pair in which one address failed the part check: that address has no complete placement, and a partial one would decide its partner on an incomplete check.

**Consequences.** `AddressPartsCheck.Placements` builds the placements of an address that passed every earlier check; `QuoteCandidate` carries them; `QuoteSharingCheck` compares two addresses with placements by their parts and every other pair as before. Rule ids, reasons and the `Unplaced` lists are unchanged; every existing test keeps its expected values. `SourceQuoteRule` and check 6 in the README describe the address case.
