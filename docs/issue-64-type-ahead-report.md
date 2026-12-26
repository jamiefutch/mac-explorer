# Issue 64: Type several letters to jump to a file name — Implementation Report

Typing in the file list used only the last key pressed. `TypeAhead` now collects letters typed within one second into a prefix and finds the first name that starts with it. The current item is kept while it still matches.

- Repeating one letter still steps through its matches, unless a name starts with the repeated letters.
- The pane uses text input instead of key codes, so accented and non-Latin letters work. Accents, letter case and full-width forms are ignored when comparing.
- Space is part of the name while a prefix is active. Otherwise it toggles the selection as before.
- Navigation, a click and Escape clear the prefix.

`TypeAheadTests` covers prefixes, the timeout with a fake clock, cycling, accented names, all three views and typing in a text box. Input methods that compose characters, such as Japanese, were not tried in the running app.
