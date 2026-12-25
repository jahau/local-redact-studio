# Security and privacy

## What the application promises

- **Redacted content is not in the export.** Covered pixels are replaced with a colour that does not depend on them, and
  redacted text is replaced with fixed placeholders. See [how it works](docs/how-it-works.md).
- **Exports carry no metadata** and are checked before they are saved.
- **The original is only opened for reading** and is refused as a target.
- **No network access, telemetry, history or automatic saving.** Tests check that the application's own libraries do not
  reference .NET's network libraries.
- **Untrusted input is bounded.** Files, image dimensions and numbers of findings have limits, and patterns run on an engine
  that cannot be stalled by crafted text.

## What it cannot promise

- **Finding everything.** Automatic search misses secrets, and there is none for images.
- **Hiding that something was redacted,** or the size and place of a covered area in an image.
- **Protecting the computer it runs on.** The original stays where it was. The opened content is in memory and may be
  written to swap space by the operating system.
- **Freedom from bugs in decoders.** Images are decoded by Skia. Open files from untrusted sources with the same care as in
  any image viewer.

## Reporting a vulnerability

Please report security issues privately through
[GitHub Security Advisories](https://github.com/jahau/local-redact-studio/security/advisories/new) and not in a public issue.
Do not attach real secrets; a made-up example is enough. A way to recover redacted content from an export is always a
security issue.
