# Issue 65: Show the location of each search result — Implementation Report

- Details has a **Location** column while search results are shown. It is relative to the searched folder and empty for items directly in it. It can be sorted, and long locations have the full path as a tooltip.
- The column is not part of the column choice and is never saved. Sorting by it is not saved either; the earlier sort order returns when the search is cleared.
- List and Icons show the full path in the tooltip of a result.
- **Show in Enclosing Folder** opens the folder of a result, selects the item and scrolls to it. If the item is gone or hidden, the status says so.
- Showing or hiding hidden files during a search now keeps the results. Before, it showed the folder instead.

`SearchLocationTests` covers the column, sorting, the unchanged column choice and showing an item in its folder.
