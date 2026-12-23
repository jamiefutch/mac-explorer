# Issue 15 implementation report

Submitting a pane's address now leaves keyboard focus in its address field after navigation. Escape continues to restore the address and focus the pane contents.

The headless UI regression test submits a new path in each pane and checks navigation, focus, and the other pane's location. Both cases passed with `dotnet test src/MacExplorer.Tests/MacExplorer.Tests.csproj --filter 'FullyQualifiedName~EnterInAddressNavigatesAndKeepsFocus' --no-restore`.
