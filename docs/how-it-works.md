# How redaction works

The goal: nothing in an exported file can be used to recover what was redacted, because it was never written there.

## Images

1. The file is decoded, turned upright according to its EXIF rotation, painted on white and converted to 8-bit sRGB.
   What you see in the editor is exactly this. Colours that hide under full transparency are gone at this point.
2. In a copy of the pixels, every pixel of a covered area is overwritten with one opaque colour. The new value does not
   depend on the old one. There is no blur or pixelation option: both compute the new pixels from the old ones, and
   text under them can often be reconstructed.
3. The copy is encoded as a new PNG or JPEG.
4. Of the encoded file, only the parts needed to decode the pixels are kept. They are allowed by name, so an unknown part
   is dropped. PNG: `IHDR`, `PLTE`, `tRNS`, `IDAT`, `IEND`. JPEG: a plain `JFIF` header, quantisation and Huffman tables,
   frame and scan data, restart interval.
5. The finished bytes are read back. The export is refused unless it has only allowed parts, nothing after the end, the
   right size and the fill colour in every covered area. For JPEG exports the outermost 8 pixels of an area are not
   compared, because compression blends them with their new surroundings.
6. The bytes are written to a new file that is then renamed. An existing file is never written over in place: that could
   leave the end of its old content behind.

### JPEG sources

JPEG compresses blocks of 8 to 32 pixels as a whole. The noise it adds around a letter therefore reaches pixels next to the
letter, and depends on it. Covering only the letter would leave those pixels. The application reads the block size from the
file and covers every block that a rectangle touches, plus two pixels, because colours are blended across block edges. The
dashed line in the editor shows the real extent.

`ImageExportTests` has a control test showing that the traces exist without this step, and one showing that they are gone for
every rotation and colour resolution.

This works for the compression of the file you open. If a screenshot was a JPEG earlier and was saved as a PNG since, the old
blocks cannot be known. Leave a margin around what you cover.

## Text

1. The file is decoded as UTF-8, or as UTF-16 when it is marked as such. Other files are read as Windows-1252, with a note.
2. The rules propose ranges. Before searching, invisible characters and terminal colour codes are taken out and full-width
   characters are simplified, so that they cannot split a value. Results are mapped back to the original text.
3. The export is built from the text outside the accepted ranges and from fixed placeholders such as `[REDACTED:EMAIL]`. They
   do not show the length of what they replace.
4. If a redacted value still appears elsewhere, because you rejected that proposal, a note says so.

**Number equal values** adds numbers, as in `[REDACTED:IP-2]`. This keeps a log readable but reveals which redacted values are
equal. It is off unless you switch it on.

Invisible characters outside redacted ranges stay in the export. The preview shows them as `·`, and control characters as symbols
such as `␛`.
