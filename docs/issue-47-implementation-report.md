# Issue 47 implementation report

The toolbar row is 52px high instead of 44px. The buttons sit at the top and the horizontal scroll bar has its own 16px band beneath them, so it never draws over a button, before or after a click. The band stays reserved when the window is wide enough not to need the bar, so the layout does not jump while resizing.

The search icon, text field, Save button and Cancel button share one vertical centre line inside the search box. Save and Cancel have the same height and spacing, and the search and Cancel glyphs are inset about equally from the two ends.

Focus is shown by the border of the whole search box. The text field inside it no longer draws its own border or fill, which appeared as a solid block in dark themes. Themes with a dedicated focus colour use it for the border; the others use the accent colour.

Headless window tests check the scroll bar position at 960 and 1280px before and after a click, the alignment of the search box contents, and the focused border and fill in three themes. The toolbar was also rendered off-screen in light and dark themes. It was not checked in a running macOS window, where the scroll bar's hover expansion can be seen.
