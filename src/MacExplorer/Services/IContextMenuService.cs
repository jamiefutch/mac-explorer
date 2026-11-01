using System.Collections.Generic;

namespace MacExplorer.Services;

public interface IContextMenuService
{
    List<string> GetMenuItems(string itemType);
}
