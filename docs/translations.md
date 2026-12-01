# Translations

Every language is one file in [Locale](../Locale/) named by its code, `en.json`, `de.json`. English is the base and anything a
translation leaves out shows in English, so a partial file is fine to send.

## Adding a language

1. in `Locale`, copy `en.json` to `<code>.json` with the language's code (`fr`, `pt-BR`, `ja`)
2. fill in the header
   - `localeCode` same code as the file name
   - `nativeName` the language's name in that language (`Français`), it's what the language picker shows
   - `authors` you and anyone who helped
3. translate the values under `messages`, never touch the keys
4. keep placeholders like `{0}` and `{1}`, they can move around the sentence but every one has to stay
5. PR just that one file, nothing else needs changing, every language file in `Locale` ships with the game

## Plurals and choices

A placeholder can pick its words from the value it gets. Your language doesn't have to follow the English line,
use the forms your language needs even where English gets by with one.

Plural, by the number in `{0}`:

```json
"Inventory.Items": "{0, plural, one {# item} other {# items}}"
```

```json
"Inventory.Items": "{0, plural, one {# przedmiot} few {# przedmioty} many {# przedmiotów} other {# przedmiotu}}"
```

- the forms are `zero`, `one`, `two`, `few`, `many` and `other`, which ones a language uses follows the Unicode
  plural rules for it. English and German use `one` and `other`, Polish and Russian `one`, `few`, `many` and
  `other`, Japanese only `other`
- `other` is always needed, it's what shows when nothing else fits
- `=0`, `=1` and so on match that exact number and beat the forms: `{0, plural, =0 {nothing} one {# item} other {# items}}`
- `#` is the number itself

Select, by the text in `{1}`:

```json
"Session.Joined": "{1, select, host {{0} is hosting} other {{0} joined}}"
```

- the words before each brace are what the game passes in, keep them exactly as the English line has them and
  translate what's inside the braces. `other` catches the rest

Both can hold other placeholders, `{0}` inside a choice works like anywhere else. Inside a choice every brace is part of
the line's shape, so a choice can't show a brace itself. Outside choices `{{` and `}}` still show a single brace.

If a line doesn't parse it shows as written, so a mistake is easy to spot in game.

## Trying it first

Drop your file in the `Locale` folder in Lumora's data folder and pick the language in Settings > Interface. A file
there beats the built-in one for every key it has, so you can also fix a single line of an existing language that way.
