namespace MacExplorer.Services;

/// <summary>Optional extra information about listed items, loaded after the listing itself is on screen.</summary>
public sealed record ItemAnnotationService(IGitStatusService Git, IFinderTagService Tags, ExplorerLocations Settings);
