using System.Collections.Generic;

namespace MacExplorer.Services;

public class ContextMenuService : IContextMenuService
{
    public List<string> GetMenuItems(string itemType)
    {
        var items = new List<string> { "Open", "Cut", "Copy", "Paste", "Delete", "Rename", "Properties" };
        if (itemType == "Folder")
            items.Insert(1, "New Folder Here");
        return items;
    }
}
