# Fixed PDF fonts

These assets are only for document rendering, not Avalonia UI or XLSX.
Redistributed under SIL Open Font License 1.1; see the accompanying copyright
and license notices (Liberation-LICENSE.txt and Noto-LICENSE.txt).

- Liberation Sans Regular, Bold and Italic: unchanged TTFs from the
  preinstalled Debian Liberation fonts distribution
  (upstream https://github.com/liberationfonts).
- Noto Sans CJK SC Regular and Bold: single SC face (index 2) extracted from
  the preinstalled Debian Noto Sans CJK TTC regular and bold fonts
  (upstream https://github.com/notofonts/noto-cjk).
  Full face, no glyph subset, outline or style changes. The separate face was
  saved as OTF using fontTools 4.61.1, losslessly compressed with gzip
  (mtime=0), and split into 1,572,864-byte numbered parts for binary transport.
  Parts are not individual fonts. The shared loader concatenates and
  decompresses each complete face at first use. The SHA-256 of each
  uncompressed font is pinned in DocumentFontAssets.cs.

The font license notices are embedded in the assembly and copied to build and
publish output. Distributors should retain them alongside released software.
Never substitute an installed family silently; a missing/corrupt embedded
asset is a render error. Unsupported glyphs retain the existing missing-glyph
behavior rather than depend on arbitrary OS fonts.
