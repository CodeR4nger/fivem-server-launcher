using FiveMServerLauncher.Service;
using FiveMServerLauncher.ViewModels;

namespace FiveMServerLauncher.Tests.Service;

internal static class TestCatalog
{
    // The browser row a published server becomes, through the catalog's own mapping.
    public static ServerBrowserItem BrowserItem(Master.Server server)
    {
        return ServerBrowserItem.FromServer(CatalogServer.FromProto(server));
    }
}
