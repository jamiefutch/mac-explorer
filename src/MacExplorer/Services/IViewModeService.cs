namespace MacExplorer.Services;

public enum ViewMode
{
    Icon = 0,
    List = 1,
    Details = 2,
    Tiles = 3
}

public interface IViewModeService
{
    ViewMode CurrentMode { get; set; }
    void CycleMode();
}
