# Encoding examples

These11fixtures were generated independently with Python's strict codecs. The catalog records each format, original bytes hash and normalized text. All use CRLF line endings and no final newline.

Ordinary Open detects BOM-tagged UTF-8/16/32; unmarked ASCII/UTF-8 is read as UTF-8. Use File > Open with encoding for files ending `-no-bom.txt` in UTF-16/32. ASCII is a subset of UTF-8, so ordinary opening of `ascii.txt` may display UTF-8 while preserving its bytes. Choose ASCII explicitly when you need strict ASCII-only saving.

A successful unchanged Save must preserve the original encoding, BOM and CRLF bytes. Do not convert these fixture files' line endings during checkout.
