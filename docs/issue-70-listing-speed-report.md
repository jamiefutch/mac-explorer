# Issue 70: List large folders faster by reading file details once — Implementation Report

Items are now created from the entries of the folder listing, so each file is read once. The path-only constructors, which search uses, also read once instead of twice.

| 20,000 empty files, Debug build, internal drive | Before | After |
|---|---|---|
| Complete listing | 167 to 190 ms | 113 to 126 ms |

Of the time after the change, about 50 ms is the listing with its file details and about 47 ms is sorting by natural order (#63). Sorting was not changed. No network drive was available for a measurement.

`ListingDetailsTests` compares every detail with an item read by path, for normal, hidden, read-only and linked files, broken links, folders and packages. It also covers files that disappear during the listing.
