# Issue 63: Natural order for names with numbers — Implementation Report

- Names sort by the value of their numbers: `Chapter 2` comes before `Chapter 10`. This applies to the Name and Path columns, to equal values in other columns, and to folder listings, in all three views and in search results.
- `NaturalOrder` is one shared comparer. Names that differ only in leading zeros or capitals fall back to an exact comparison, so `file02` always comes before `file2`.
- Names without numbers sort as before, including accented letters.

Sorting 20,000 names took about 53 ms, compared with 17 ms before. `NaturalOrderTests` covers the cases above. The running app was not checked.
