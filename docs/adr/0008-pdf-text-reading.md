# ADR 0008: Reading the text of PDF invoices

Status: accepted · Date: 2026-11-30 · Issue: #7

Amended: 2026-12-01 (#55) — `%PDF-` must be at byte 0, checked by `PdfTextReader.StartsWithPdfHeader` for the reader and the upload page; a memory stream exposing its whole buffer is read without a copy. See "Amendment of 2026-12-01: one PDF header check (#55)" below.

## Context

The model and the source-quote rule (ADR 0007) both work on the invoice text. A quote can only be checked against the text if that text is read deterministically and the same way every time: the same bytes must give the same string, on every machine and in every culture. Scanned invoices without a text layer cannot be read this way and must be rejected with a clear message rather than passed to the model as an empty or near-empty text.

## Decision

### Library

PdfPig (`PdfPig` on NuGet, Apache-2.0 licence), referenced with the exact version `0.1.16` in `src/InvoiceCheck/InvoiceCheck.csproj`. It is a managed .NET library with no native dependencies, so the self-contained single-file executable stays a single file. The reader uses its default word extractor (`Page.GetWords()`).

### API

`public sealed class PdfTextReader` in `src/InvoiceCheck/Extraction/` with `string Read(Stream pdf)`. The stream is read to the end and not disposed; it is always copied into memory first, so a non-seekable stream works the same as a seekable one. `null` throws `ArgumentNullException`. No file paths, no I/O besides the stream, no logging of the text.

### Reading order and separators

Per page:

1. Words with whitespace-only text are dropped.
2. Each word's baseline is the y coordinate of the start of its first letter's baseline; its position is the left edge of its bounding box.
3. Words are sorted by baseline, highest first (PDF y grows upwards), then left edge; the sort is stable, so exact ties keep the library's order, which depends only on the bytes.
4. Lines are formed greedily in that order: a line starts at its first (topmost) word, and every following word whose baseline is at most **`BaselineTolerance` = 1.0 PDF point** below that word's baseline belongs to the same line. The tolerance is a fixed `double` constant; no culture or measurement of the font is involved.
5. Within a line, words are ordered left to right and joined by one space; lines are joined by `\n`, top to bottom.

Pages are joined by a single `\f` in page order. There is no `\f` after the last page and no trailing newline. `TextNormalizer` (ADR 0007) folds `\n` and `\f` into one space, so the source-quote rule sees the same text the model sees.

### No text layer

`PdfTextReader.MinimumNonWhitespaceCharacters` = 20. The non-whitespace characters of the returned text (after joining all pages) are counted; fewer than 20 raises `NoTextLayerException`. A PDF whose pages carry only images, or no content at all, therefore raises it.

### Exceptions

`InvoiceReadException : Exception` and `NoTextLayerException : InvoiceReadException` in `src/InvoiceCheck/Extraction/Exceptions.cs`, so a caller catches both with one handler. Messages are fixed, English and user-facing, and contain no stack trace, path or document text:

| Case | Exception | Message |
|---|---|---|
| empty stream; the bytes do not start with `%PDF-` (*amended (#55):* was "no `%PDF-` header in the first 1024 bytes"); any other library or parse failure | `InvoiceReadException` | `This file could not be read as a PDF.` |
| PdfPig raises `PdfDocumentEncryptedException` (password required) | `InvoiceReadException` | `This PDF is password-protected.` |
| fewer than 20 non-whitespace characters | `NoTextLayerException` | `This PDF has no text layer. Scanned invoices are not supported.` |

The library's exception is kept as `InnerException`. The header check runs before the library, because PdfPig parses leniently and should not be asked to make sense of a file that is not a PDF at all; a parse failure is never reported as `NoTextLayerException`. `OutOfMemoryException` is not mapped.

### Fixtures

Test PDFs are generated in `tests/InvoiceCheck.Tests/Fixtures/FixturePdf.cs` with PdfPig's `PdfDocumentBuilder`; the image is a 2×2 PNG built in code, and the password-protected PDF is written by hand with a Standard security handler whose `/U` entry does not match the empty password. No `.pdf` file is committed.

## Alternatives

- **PdfPig's `ContentOrderTextExtractor` or the raw `Page.Text`.** These follow drawing order, which differs from reading order whenever a generator draws out of order. Rejected; the order is defined here and tested.
- **Layout analysis (columns, tables, reading-order detectors).** More robust for complex layouts, but harder to explain and to keep stable across library versions. Out of scope; lines by baseline are enough for the quote check.
- **Exact baseline equality.** Breaks a line apart whenever a generator places words a fraction of a point apart. Rejected in favour of a small fixed tolerance.
- **Other libraries** (bindings to native PDF renderers, managed libraries under a copyleft or commercial licence). Native dependencies break the single-file executable; a copyleft licence would bind the whole application. Rejected.
- **Accept scans and run OCR.** Out of scope for the project.

## Consequences

- Same bytes, same text: the model's quotes can be checked against exactly what it was shown.
- Text with superscripts or subscripts more than 1.0 point off the baseline becomes its own line.
- Multi-column layouts are read line by line across columns.
- Updating PdfPig is a deliberate change: its word extraction decides what a word is, so the tests in `tests/InvoiceCheck.Tests/Extraction/PdfTextReaderTests.cs` must stay green with the new version.

## Amendment of 2026-12-01: one PDF header check (#55)

**Context.** Two places decided whether bytes are a PDF, with different rules: the upload page required `%PDF-` at byte 0 (ADR 0012), the reader accepted it anywhere in the first 1,024 bytes, as ISO 32000-1 tolerates. The reader's leniency was unreachable from the UI, because the page rejected such a file first, and two checks with two rules invite drift.

**Decision.**

- `PdfTextReader.StartsWithPdfHeader(ReadOnlySpan<byte>)` is the one check: `%PDF-` at byte 0. The reader calls it before the library; the upload page calls it for its early HTTP 400 (ADR 0012). It is the only place in `src/` that compares bytes with `%PDF-`.
- A file with any bytes before `%PDF-` is rejected by the reader with the existing `This file could not be read as a PDF.` and no inner exception. This is the one behaviour change; the upload page already rejected such a file.
- The reader takes a `MemoryStream` that is at its start and exposes its whole buffer (`TryGetBuffer`) without copying; any other stream is copied once. `Read(Stream)` is unchanged. The upload page reads the upload into one array of `file.Length` bytes and hands it to the service in such a stream, so the upload is held in memory once.

**Alternatives.** Keeping the reader lenient and the page strict (two rules for one question). Making the page lenient (accepts files that invoicing software does not produce, for no gain). Routing the upload through the reader for its header check (the page would lose its own HTTP 400 and message).

**Consequences.** `PdfTextReaderTests` covers a file with leading bytes; `UploadAndResultTests.ATextFileRenamedToPdfIsRejected` is unchanged.
