namespace Sts2McpBridge.Tests;

internal static class TestPaths
{
    public static string RepoRoot { get; } = FindRepoRoot();
    public static string ProtocolDir => Path.Combine(RepoRoot, "tools", "sts2-mcp", "protocol");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Makefile")) &&
                Directory.Exists(Path.Combine(dir.FullName, "tools", "sts2-mcp", "protocol")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing tools/sts2-mcp/protocol.");
    }
}
