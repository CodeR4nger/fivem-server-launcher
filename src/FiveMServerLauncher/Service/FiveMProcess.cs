using System.Diagnostics;

namespace FiveMServerLauncher.Service;

public static class FiveMProcess
{
    // Every process of both clients starts with this; the rest of the name varies with the
    // game build and the client (FiveM_b3889_GTAProcess, FiveM_cl2_ChromeBrowser).
    private const string NamePrefix = "FiveM";

    public static bool IsRunning() => IsRunning(ProcessNames);

    public static bool IsRunning(Func<IEnumerable<string>> processNames) =>
        processNames().Any(name => name.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase));

    private static List<string> ProcessNames()
    {
        var names = new List<string>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    names.Add(process.ProcessName);
                }
                catch (InvalidOperationException)
                {
                    // It exited since the list was taken.
                }
            }
        }

        return names;
    }
}
