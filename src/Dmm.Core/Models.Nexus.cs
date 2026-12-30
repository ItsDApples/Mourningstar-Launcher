namespace Dmm.Core;

public sealed class NexusSettings
{
    public bool AutoCheckOnStart { get; set; } = true;
    public bool AutoInstallUpdates { get; set; } = false;
    public bool ExcludeAdult { get; set; } = true;
    public string LastCheck { get; set; } = "";
    public string LastResult { get; set; } = "";
}

public sealed class NexusTrackedMod
{
    public int ModId { get; set; }
    public string Name { get; set; } = "";
    public string Author { get; set; } = "";
    public string Summary { get; set; } = "";
    public string PictureUrl { get; set; } = "";
    public string PageUrl { get; set; } = "";
    public string Version { get; set; } = "";          // installed version reported by Nexus at install time
    public string LatestVersion { get; set; } = "";
    public int FileId { get; set; }
    public string FileName { get; set; } = "";
    public string InstalledName { get; set; } = "";
    public string InstalledAt { get; set; } = "";
    public string LastChecked { get; set; } = "";
    public bool UpdateAvailable { get; set; }
}
