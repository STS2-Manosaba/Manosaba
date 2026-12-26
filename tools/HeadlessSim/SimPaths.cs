using System.Reflection;

/// <summary>Folders of this computer, written into the assembly by HeadlessSim.csproj (Local.Build.props). No game types here: used before they can load.</summary>
static class SimPaths
{
    public static string Built(string key) => typeof(SimPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value!;

    /// <summary>BaseLib: BASELIB_DIR, else the Steam Workshop copy (what the game loads), else the copy a mod build puts into the game's mods folder.</summary>
    public static string BaseLib()
    {
        if (Environment.GetEnvironmentVariable("BASELIB_DIR") is { Length: > 0 } dir) return dir;
        var tried = new[]
        {
            Path.Combine(Built("SteamLibrary"), "workshop", "content", "2868840", "3737335127", "BaseLib"),
            Path.Combine(Path.GetDirectoryName(Built("GameData"))!, "mods", "BaseLib"),
        };
        return tried.FirstOrDefault(d => File.Exists(Path.Combine(d, "BaseLib.dll")))
            ?? throw new DirectoryNotFoundException("BaseLib.dll not found. Subscribe to BaseLib on the Steam Workshop or build the mod once. Looked in: " + string.Join(" ; ", tried));
    }
}
