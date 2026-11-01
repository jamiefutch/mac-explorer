using System;

namespace MacExplorer.Services;

public class DualPaneService : IDualPaneService
{
    private string _leftPath;
    private string _rightPath;
    private bool _isDualPaneEnabled = true;
    private string _activePane = "Left";
    private bool _isSyncEnabled = false;

    public DualPaneService(ExplorerLocations? locations = null)
    {
        var roots = locations ?? ExplorerLocations.CreateDefault();
        _leftPath = roots.InitialLeftPath;
        _rightPath = roots.InitialRightPath;
    }

    public string LeftPath
    {
        get => _leftPath;
        set => _leftPath = value;
    }

    public string RightPath
    {
        get => _rightPath;
        set => _rightPath = value;
    }

    public bool IsDualPaneEnabled
    {
        get => _isDualPaneEnabled;
        set => _isDualPaneEnabled = value;
    }

    public string ActivePane
    {
        get => _activePane;
        set => _activePane = value;
    }

    public bool IsSyncEnabled
    {
        get => _isSyncEnabled;
        set => _isSyncEnabled = value;
    }

    public void SwapPanes()
    {
        var temp = LeftPath;
        LeftPath = RightPath;
        RightPath = temp;
    }

    public void SetActivePane(string pane)
    {
        if (pane == "Left" || pane == "Right")
            _activePane = pane;
    }
}
