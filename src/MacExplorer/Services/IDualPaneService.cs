using System;

namespace MacExplorer.Services;

public interface IDualPaneService
{
    string LeftPath { get; set; }
    string RightPath { get; set; }
    bool IsDualPaneEnabled { get; set; }
    bool IsSyncEnabled { get; set; }
    void SwapPanes();
    void SetActivePane(string pane);
}
