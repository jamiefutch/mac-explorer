using System.Threading.Tasks;

namespace MacExplorer.Services;

public interface IShellOpenService
{
    Task OpenAsync(string path);
}
