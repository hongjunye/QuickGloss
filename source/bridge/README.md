# PDF stdio bridge

Copyright 2026 PDF stdio bridge contributors. The Python program in this directory is provided as source under the GNU Affero General Public License version 3 only (AGPL-3.0-only). See [LICENSE](LICENSE). This notice applies to the filter. The licenses for its dependencies and the Windows client are separate.

The filter runs as an independent command-line process. It loads [BabelDOC 0.8.2](https://github.com/funstory-ai/BabelDOC/releases/tag/v0.8.2) for layout and rendering and [PyMuPDF](https://pymupdf.readthedocs.io/en/latest/about.html#license-and-copyright) for inspection and optional OCR. It does not need the desktop program to implement its translation service. The command below assumes the pinned Windows x64 embedded Python tree, installed wheel contents, and validated assets under that tree's `.cache/babeldoc`. See `source/Babel.lock.json` in the source bundle or `Resources/Notices/Babel.lock.json` in the portable build. The optional component fetches the original distributions from upstream. Each wheel's own notices remain in its dist-info directory.

The filter subclasses the pinned BabelDOC CPU layout class to initialize its ONNX session directly from the local model path. It reads stride and class names from that session. The layout model uses half the logical CPUs, rounded up and capped at six threads. Its worker threads can sleep between operations. See [ONNX Runtime thread management](https://onnxruntime.ai/docs/performance/tune-performance/threading.html). Image preparation, inference inputs, confidence filtering, coordinates and class labels use the upstream implementation. Run the layout checks in the source bundle after changing the pinned library or weights.

```text
python.exe -I -B -u pdf_stdio.py
```

## Stream protocol

Use UTF-8 JSON objects, one per line, on standard input and output. Diagnostic output is separate on stderr. Each client owns a fresh private working folder per PDF. The caller must validate its paths before launching the filter and remove these working files after saving its results. Never put provider credentials, contact details or network settings in the request. The filter accepts local paths and may create files there. Do not expose it as a public server.

1. Send an analysis command. Use 1-based page numbers and inclusive ranges, an empty string for all pages. Directions 0, 1 and 2 mean detect, English to Chinese and Chinese to English. The OCR directory holds eng.traineddata and chi_sim.traineddata. Input should be a disposable working copy.
2. Wait for an estimate. It contains the selected page and scan counts, approximate Latin and Han character counts, block count, direction, and a local text sample for genre detection. The client is responsible for obtaining any necessary consent before external translation.
3. Send a render command with the same folder. Output is dual, mono or both. A translate event expects one text response. Preserve all formula and formatting tokens exactly, in order, including `{v1}`, `<b2>` and `</b2>`. Progress events require no response. When done, use dual.pdf or mono.pdf in that folder. An error event ends the current job. Aborting the subprocess cancels it.
4. Repeat with another folder, or send exit. A process loads the layout model once per batch.

The optional integer `window` on the render command defaults to 1. Values 2, 3 and 4 allow the filter to group independent layout requests after the first request. The client must also handle `{"event":"translate_many","texts":["first","second"]}` and return `{"texts":["第一段","第二段"]}` in the same order. Each entry is an independent translation with its own formatting tokens. Empty answers and mismatched counts fail the job. Cover fields, column joins, and groups of one use the single-text protocol.

On English text pages, the bridge can detect a column of multi-line quotations in a single table. It groups a quotation only within one PDF text block, using aligned starts and closing punctuation. Nearby columns, headers and uncertain rows keep the original table treatment. For nearly coincident paragraph boxes with a one-pixel difference at the right, the adapter can align the edges when repeated word bounds confirm the same justified margin and the added strip is clear. For two-line definitions broken at discretionary hyphens, the bridge checks for a repeated hanging indent, separate row labels and a full stop. Overlapping or irregular areas retain their original layout. When a quoted label spans a discretionary hyphen, repeated single-column blocks of evenly spaced lines can be translated as complete cells. No separate PDF blocks are combined. The adapter also keeps a survey question together when two lines form a single isolated text block in the rightmost column. At least three questions must share this layout. It skips ambiguous boundaries, mixed fonts and intervening rules. A spacing correction for these cells requires an exact match on every non-space character and layout token.

If the layout engine separates decimal points from their digits, the bridge can use the original PDF text block. It requires matching text at both ends, matching nonnumeric text in order, and exactly the same characters apart from spacing. Ambiguous or incomplete blocks stay unchanged.

Where the layout engine has grouped several fractions with a sample size, the bridge can recover the affected survey sentence from visible text on the page. This requires the same left context, the same next 65 characters, and an ordered match for all surviving characters. Only digits and commas may be missing. The printed counts and percentages are used verbatim, with no inference or rounding.

```jsonl
{"cmd":"analyze","file":"C:/Temp/job1/input.pdf","folder":"C:/Temp/job1","pages":"1,3-4","direction":1,"ocr":"C:/Tools/Ocr"}
{"cmd":"render","folder":"C:/Temp/job1","output":"dual"}
{"text":"实验组与对照组的差异为 {v1}。"}
{"cmd":"exit"}
```

The lines above illustrate client messages at different protocol steps. Wait for each requested event before sending the corresponding line. An offline Python audit hook rejects nonlocal Python socket connections. It is an additional safeguard, not an operating-system sandbox. The filter uses a local translator subclass, disables automatic glossary extraction and returns control to its caller for each text. It neither selects a provider nor holds an API key.

## Missing character mappings

A PDF font can have a visible glyph with no usable Unicode mapping. The filter asks BabelDOC to carry a replacement character in a formula span so that the layout engine can keep the original embedded glyph. This does not restore a searchable character or assign mathematical meaning to it. Inspect the source when a symbol is ambiguous.

## Scans

The filter performs OCR locally on the selected pages. On a scan made of a single plain full-page image it tries to keep that image behind the recognized text. This requires equal page bounds and an exact comparison of the RGB render at OCR resolution. Composite images, unusual color transforms, annotations and rotations can require a flattened copy. Verify the result against the original.

Searchable image scans with invisible OCR text use the scan layout mode. On a drawing with sparse isolated labels below a separate text band, the filter can skip the stray invisible OCR fragments and limit BabelDOC 0.8.2's white paragraph backgrounds. This is heuristic. A visible cover on a document is not a guarantee that underlying text is absent from a PDF. For sensitive documents choose offline processing or apply and verify actual redactions before external translation.

On searchable patent scans with clearly separated English fields, the filter recognizes the (54) title and labelled (57) abstract from their number, position and neighbouring lines. See [WIPO ST.9](https://www.wipo.int/documents/d/standards/docs-en-03-09-01.pdf). The filter sends these two fields to its usual translation service and uses MuPDF to fit the answers into the cover. Bibliographic data and citations keep their original pixels. Numbered drawing sheets with no detected prose are retained as original pages. The estimate includes counts in `form` and `plates`. Only pages outside these protected areas pass through general layout processing. Other formats, uncertain page structures and complex overlays still require visual inspection.

Some English grant scans have two numbered columns, a central gutter with printed line numbers, and an OCR layer with many short, unconnected spans. For these pages the filter checks the grant number, column and row sequence, baseline spacing and whitespace in the scanned image. BabelDOC's layout model must also identify text without figures, tables or displayed formulas. The filter keeps the header, gutter and margins, fits the new paragraphs in their original column bands, and can translate a short continuation across adjacent columns in a single request. Cross-page joins require matching grants and consecutive column numbers. When the layout cannot be confirmed, the filter uses the usual BabelDOC route. Bad OCR, embedded math, images that the layout model misses, and long translations still need review.

For identified English patent forms or numbered grant pages the estimate can include a local "patent" flag. The host can use it to choose the right section names. For the (54) title or the heading at the start of column 1, a restricted OCR pass can recover missing boundaries or an interior letter in a long word. Only simple uppercase titles qualify. Three local renders have to agree. Original characters and existing word boundaries must be retained. A translate event with "rechecked" set to true asks the host to mark that title for review against the original scan. This match is a heuristic, not a guarantee of correctness.

On digitally typeset pages, the layout adapter looks for entire numbered bibliography columns before paragraph grouping. A shared margin, consecutive labels, author patterns, publication years and repeated DOI, PMID or arXiv markers must agree. The adapter asks BabelDOC to retain glyph positions as a fixed region. This prevents inserted placeholders and line reflow from separating citation numbers from their entries. Other text on the page, including adjacent headings and declarations, follows the usual translation path. Numbering alone is insufficient. Sparse entries, combined prose and references, unusual fonts, scans and ambiguous columns may still need manual review. The initial estimate can include references that the later layout pass leaves unchanged.

## PDF navigation

The optional final pass uses [PyMuPDF links](https://pymupdf.readthedocs.io/en/latest/classes/page/links.html) and [outlines](https://pymupdf.readthedocs.io/en/latest/classes/document/metadata-toc.html). It maps selected pages to their new indices, resolves local chapter and citation destinations, and rebuilds ordinary HTTP and HTTPS links. It does not visit the links, copy action dictionaries or import attachments. A link in translated text requires a matching citation, figure, table or equation label, an identifiable URL, or matching text in place. Repeated references require the same sequence and reciprocal nearest positions. In a dual output the original and translated links point to their respective halves.

The pass can skip rotated or cropped pages, hidden annotations, omitted destinations, unresolved names, changed source files and ambiguous translated text. Destination coordinates follow the original page geometry, so a reflowed paragraph may start above or below that point. The filter leaves the rendered output available if it cannot add navigation. This feature is not a PDF sanitizer. Treat links and documents from unknown sources with care.

## Mixed numbers and indices

Preserve encoded vulgar fractions, superscript and subscript characters as source glyphs before text normalization. Otherwise a mixed number such as 1½ can become 11⁄2, and 10⁸ can appear as 108. The client keeps short recognized operators, measurements and ion labels attached to an adjacent protected index. The source font and the PDF text map still matter. This cannot reconstruct missing characters or recover indices from a scan with a flat text layer. Check the original page for complex notation.

## Copying translated scans

On a scanned page, some generated PDF content streams paint one letter per paragraph in turn. A viewer can display a complete page while a selection copies isolated, interleaved characters. For translated Chinese text only, the filter recognizes a limited form of self-contained black OCR text with absolute, unrotated glyph origins. It groups the existing instructions by baseline and, for a clear central gutter, by column. It preserves each original character code, font, size and placement. It skips protected pages, unfamiliar operators, ambiguous layouts, very large streams and diagrams. A 72 dpi pixel check of the translated side must agree before a change is kept. The check covers that rendering only. Extraction and selection still depend on the PDF viewer. The original input and left page are never reordered.

If the layout model assigns a paragraph to two nested text regions, the narrower region can separate the final letter from several words. The bridge checks repeated clipped line endings against the text layer and keeps these letters in the same block.

For a labelled table caption split through a word, the filter can extend the detected box to the edges of one or two horizontal lines. It checks both new margins for overlapping text and other layout regions before using the printed line. The original glyphs stay in place.

## Source and redistribution

The editable source of the filter is the distributed `pdf_stdio.py`. No obfuscated, binary-only or generated Python program is substituted at install time. Preserve the license and notices. If you distribute modified versions, binaries or a network service, review the [AGPL terms](https://www.gnu.org/licenses/agpl-3.0.html), provide corresponding source as required and review the licenses of BabelDOC, MuPDF, fonts, models, and other dependencies. Separate process execution alone does not determine the legal classification of a combined distribution.
