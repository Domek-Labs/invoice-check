# ADR 0014: Quote scope — a quote must support exactly its own field

Status: accepted · Date: 2026-11-30 · Issue: #27

## Context

The source-quote rule (ADR 0007) confirms a value when its quote occurs somewhere in the invoice text and the value follows from it. The review of #9 showed what that still lets through. Its falsification examples, by number:

- **4:** the recipient's name given as `Supplier.Name`, quoted from the recipient's line;
- **5:** the value `Ltd` with the whole document as its quote — the report was `Valid`;
- **15:** the supplier's IBAN given as `Recipient.Iban`, quoted from the supplier's line — the report was `Valid`;
- **16:** `LineItems[1].Quantity` quoted from the line of item 2 — the value itself was `Pass`. Rule 4 below closes this for a quote that lies on item 2's line only; it does not close every way of taking a value from another item (see "What still passes").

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

Both are constants on `SourceQuoteRule` (`MaxQuoteLength`, `MaxQuoteLines`); they are not configurable, so the same invoice gives the same verdict on every machine.

## What still passes

These rules are textual; they make the quote small, local and owned by one field, but they cannot know what a field means:

- **A value from the right line but the wrong column**, such as the unit price given as the net amount when both are on the item's line. Telling them apart needs layout or column positions (issue OoS).
- **A truncated value** (review example 3 of #9): `Sample` taken from `Sample Supplier Ltd` is contained in its quote and passes.
- **Semantically wrong but textually present values** in general: a value quoted from a short passage that belongs to a different field of another kind (the recipient's postcode as the invoice number), a total taken from the wrong total line, or two fields of the same kind swapped (supplier and recipient IBAN each from the other's line — each quote is its own occurrence, so nothing is shared).
- **Two printings of the same text** count as separate: an IBAN printed twice may confirm both parties. That is correct when the invoice really names the account twice and a gap when it does not.

- **Values taken from another line item** in three ways that rule 4 accepts, because it asks only for one shared source line between *any* admissible occurrence of the value's quote and *any* admissible occurrence of the Description quote:
  - a 2- or 3-line quote that spans the item's own line and the line of another item; the occurrence shares the item's own line with the description, so the value of the other item passes;
  - a short numeric quote, such as `1`, that matches inside another number on the item's own line (the `1` in `100,00`); occurrences are not bound to token boundaries;
  - a Description quote that occurs on several item lines, such as `20 %`; every one of those lines then counts as the item's line.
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
- When an item's description is confirmed, a line-item quantity, unit price or net amount needs at least one admissible occurrence that shares a source line with at least one admissible occurrence of the Description quote. A quote of another item's line alone fails; a wider quote that also covers the item's own line, a digit fragment on that line, or an ambiguous description still passes (see "What still passes").
- The shared sample invoice still yields `Valid`: every quote is one line, under 160 characters, and party values come from different lines.
- `SourceQuoteRule` and `SourceLines` link this ADR; ADR 0007 points here.
