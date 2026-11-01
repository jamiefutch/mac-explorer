namespace MacExplorer.Services;

public class ViewModeService : IViewModeService
{
    public ViewMode CurrentMode { get; set; } = ViewMode.Details;

    public void CycleMode()
    {
        CurrentMode = CurrentMode switch
        {
            ViewMode.Icon => ViewMode.List,
            ViewMode.List => ViewMode.Details,
            ViewMode.Details => ViewMode.Tiles,
            _ => ViewMode.Icon
        };
    }
}
