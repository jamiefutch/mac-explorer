# Issue 69: Show search results as they are found — Implementation Report

- The search service reports matches in groups, at most every 100 ms. The first match is shown at once. The complete result is still returned at the end, so other callers are not affected.
- The status shows "Searching… 128 found" and then the total, with the warnings about unreadable folders.
- Every group is checked against the current search, so results of two searches never mix. The list is extended instead of replaced, which keeps the selection and the scroll position.
- Stopping a search keeps the results found so far and says that they are incomplete. Stopping again clears the search. Before, Cancel always cleared it.
- An unfinished search is removed from the search cache.

`IncrementalSearchTests` covers groups, an older search that reports late, stopping, and a slow subfolder in the real service.
