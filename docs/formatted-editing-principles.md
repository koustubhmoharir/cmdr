# Formatted editing design principles (during migration)

- The editable document owns the text, structure, formatting ranges, logical selection and typing affinity. Layout and serialization are projections. A redraw or a failed mapping must never move an edit into another block.
- Preserve spaces as editable characters. Distinguish wrapping, hard breaks, empty paragraphs and paragraph spacing. Test the next keystroke and the caret after every transition.
- Normalize only the region the caret leaves, or the whole document for an explicit save or mode switch. Background saves and copy serialize snapshots without changing live editing state.
- Track authored syntax separately from saved state. Keep untouched source verbatim, simplify generated syntax locally, use the target language's own constructs and never generate HTML in Markdown. Preserve user HTML and opaque source.
- Keep edits and their logical selections undoable. Recognition of typed syntax is a separate undo step. Share editing semantics across Markdown, AsciiDoc and scratchpad.
- When a test fails, check whether the model lacks a concept or invariant before adding a special case. Verify source, layout, selection and round trips with realistic multi-key sequences.
- Run the [random key tests](../tests/FormattedEditing/README.md#random-keys) after a change. They pass on a clean checkout, so a failure comes from the change: fix it, and do not add it to the known failures.
