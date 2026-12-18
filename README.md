<div align="center">

![KHost.Plugins.Ass: anime-style karaoke](docs/assets/social-preview.png)

[![KHost 2.6+](https://img.shields.io/badge/KHost-2.6%2B-c8372d)](https://github.com/riddlemd/KHost)
[![KHost contracts 1.6](https://img.shields.io/badge/KHost-contracts%201.6-2f6f78)](https://github.com/riddlemd/KHost)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey)](https://github.com/riddlemd/KHost)
[![ASS / SSA](https://img.shields.io/badge/ASS%20%2F%20SSA-%5Ck%20karaoke-7FB069)](https://aegisub.org/docs/latest/ass_tags/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

[What it does](#what-it-does) ·
[Install](#install) ·
[Supported](#supported) ·
[Ignored](#ignored) ·
[Build from source](#build-from-source) ·
[License](#license)

</div>

---

A lyrics-format plugin for [KHost](https://github.com/riddlemd/KHost). It shows the words from an `.ass` or `.ssa`
subtitle file that sits beside a song (`song.mp4` + `song.ass`), lit syllable by syllable from the file's karaoke
timing. It only reads files next to the song; it has no catalog and does no searching.

Needs KHost 2.6.0 or later.

## What it does

- Claims a plain audio or video song with `.ass` (else `.ssa`) of the same name beside it.
- Leaves MP3+G pairs, `.cdg`, `.zip` and other plugins' containers alone.
- Follows the file's own timing: a line is up from its Dialogue start to its end, and syllables light by `\k`.
- Puts each line where the file puts it (style alignment and margins, `\an`, `\a`, `\pos`) in the script's PlayRes
  space: its box spans the room between the margins (for `\pos`, from the anchor to the frame's edge, keeping the
  anchor at the aligned edge or centre), and its left, centre or right alignment tells the screen where in the box
  to set the words (start, centre or end, mirrored for a right-to-left song). Nothing guesses how wide the words draw.
- Shows a count-in bar before a line that follows eight seconds or more of silence.

## Install

1. Download the release zip (or build it, below).
2. Unzip it into its own folder under KHost's `plugins/` directory.
3. Enable it on KHost's Plugins page and restart.

## Supported

| From the file | Used for |
|---|---|
| `\k`, `\K`, `\kf`, `\ko` (centiseconds, from the Dialogue start) | syllable timing |
| A line with no `\k` | swept across its Start to End, words weighted by length |
| `[Script Info]` `PlayResX/Y` | the coordinate space (one missing: 4:3 from the other; both: 384x288) |
| Style `PrimaryColour` / `SecondaryColour` | sung / unsung colours (`\1c`, `\c`, `\2c` before the first letter override) |
| Style `Fontsize`, `Alignment`, margins, and `\fs`, `\an`, `\a`, `\pos`, `\move` (start point) | placement and size |
| Dialogue `Name` / `Actor` | the page's singer, for duets |
| `\N` | a new line on the same page; `\n` is a space (a line break under `WrapStyle: 2`); `\h` a space |
| `.ssa` | its decimal colours and legacy alignment numbers |
| Aegisub furigana, `base\|reading` or `base｜reading` (only in a file with karaoke templates, templater code or its output) | the base is shown; the reading, which the templater draws small above it, is dropped |
| A syllable starting with `#` or `＃` (Aegisub multi-highlight, same files) | lengthens the syllable before it |

Files are read as UTF-8 (with or without a BOM) or UTF-16 with a BOM, else as Latin-1. Files over 4 MB are skipped.

## Ignored

- `Comment:` lines, and `Dialogue:` lines whose Effect is `fx`, `template`, `code` or `mixin` (Aegisub karaoke
  templater output, which would draw one copy of the lyric per syllable). Effect `karaoke` is kept.
- Except in templater output (Karaoke Mugen / kara.moe files): when no `Dialogue:` line is left with words, the
  `Comment:` lines with Effect `karaoke` are the words, each with its own times, style and singer. Those are the
  source lines Aegisub's templater commented out. A `Comment:` line with any other Effect is never shown.
- `Dialogue:` lines whose Effect is `legend`: Karaoke Mugen's key to which colour is which singer, not words to sing.
- Drawings (`\p`), and every other override: fonts, borders, blur, fades, clips, `\t(...)` animation, `\org`,
  `\move` motion, scrolling and banner effects.
- A size or colour set after the first letter of a line; `[Fonts]`, `[Graphics]` and unknown sections.
- Lead-in placeholder syllables some templates ask for (yuna0x0/karaoke-ass's `＿` bar and `・` beat dots) are
  that template's own convention, not Aegisub's, and are shown as written.
- Exact duplicates of a line (same time, text, place and singer), such as layered shadow copies.

Lines at the same time without a `\pos` are stacked so they do not overlap, as libass does it; two on one row are
stacked whichever side each is aligned to, since only the screen knows how wide the words draw.

## Build from source

```
dotnet test
dotnet build src/KHost.Plugins.Ass -c Release
```

The plugin is `src/KHost.Plugins.Ass/bin/Release/net10.0/`: `manifest.json`, `KHost.Plugins.Ass.dll` and
`KHost.Plugins.Ass.deps.json`.

## License

[MIT](LICENSE) © 2026 Michael Riddle
