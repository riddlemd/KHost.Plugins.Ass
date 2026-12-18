# Test fixtures

Every file here is hand-made for these tests and is MIT-licensed with the rest of this repository. None
holds real lyrics: each copies only the *structure* of a real-world file that broke the plugin, which
cannot itself be committed (the lyrics are under copyright).

| File | Copies the structure of | Source | Licence |
|---|---|---|---|
| `templater-output.ass` | Karaoke Mugen / kara.moe karaoke base files: Aegisub karaoke-templater output, where every Dialogue line has Effect `fx` and the sung lines are `Comment:` lines with Effect `karaoke` (plus `template`/`code` lines and a commented-out kanji line with no Effect) | hand-made; structure from https://gitlab.com/kara.moe/karaokebase (`lyrics/*.ass`) and Aegisub's `kara-templater.lua` | MIT (this repository) |
| `templater-output-legend.ass` | The same, with the Dialogue line Karaoke Mugen recommends at the start to name each style's singer (Effect `legend`, text `Main \| Backing` in the real file) | hand-made; structure from https://gitlab.com/kara.moe/karaokebase (`lyrics/85a2efa2-….ass`) and https://docs.karaokes.moe/contrib-guide/create-karaoke/karaoke-advanced/ ("insert a legend") | MIT (this repository) |
| `furigana.ass` | An Aegisub karaoke-template source file whose Dialogue lines carry furigana (`base\|reading`, fullwidth `｜`, `#`/`＃` multi-highlight, `<` layout prefix) | hand-made; structure from https://github.com/yuna0x0/karaoke-ass (`examples/ja-furigana.ass`), syntax from https://aegisub.org/docs/latest/furigana_karaoke/ | MIT (this repository) |
