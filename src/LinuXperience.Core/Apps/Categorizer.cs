namespace LinuXperience.Core.Apps;

/// <summary>Heuristic categories from name, exe name and Start Menu folder. Whole-word matching, so "Barcode" is not "code".</summary>
public static class Categorizer
{
    private static string[] N(params string[] raw) => raw.Select(AppText.Normalize).ToArray();

    private static readonly (AppCategory Category, string[] Keys)[] KeywordRules =
    {
        (AppCategory.Games, N("steam", "epic games", "battle net", "ubisoft", "gog galaxy", "minecraft", "xbox", "valorant", "riot client",
            "league of legends", "fortnite", "ea app", "roblox", "game", "games")),
        (AppCategory.Development, N("visual studio", "vs code", "git", "python", "idle", "node js", "jetbrains", "intellij", "pycharm", "webstorm",
            "clion", "rider", "android studio", "docker", "postman", "sublime", "cmake", "github", "sql server management", "sdk",
            "devtools", "developer", "arduino", "unity hub", "unreal", "wsl", "cursor")),
        (AppCategory.Media, N("vlc", "spotify", "media player", "photos", "audacity", "obs", "itunes", "music", "video", "gimp", "photoshop",
            "premiere", "after effects", "davinci", "handbrake", "camera", "movies", "paint net", "inkscape", "blender", "krita")),
        (AppCategory.Office, N("word", "excel", "powerpoint", "onenote", "outlook", "microsoft access", "microsoft publisher", "libreoffice",
            "openoffice", "onlyoffice", "acrobat", "adobe reader", "pdf", "wps", "notion", "evernote", "office")),
        (AppCategory.Internet, N("edge", "chrome", "firefox", "brave", "opera", "vivaldi", "browser", "thunderbird", "teams", "zoom", "slack",
            "discord", "telegram", "whatsapp", "skype", "signal", "mail", "filezilla", "onedrive", "dropbox")),
        (AppCategory.System, N("settings", "control panel", "task manager", "registry editor", "device manager", "services", "event viewer",
            "administrative tools", "windows security", "defender", "disk management", "computer management", "resource monitor",
            "system information", "windows tools", "msconfig", "performance monitor", "windows memory diagnostic", "component services",
            "task scheduler", "local security policy", "group policy", "print management")),
        (AppCategory.Utilities, N("calculator", "notepad", "paint", "snipping tool", "7 zip", "winrar", "winzip", "everything", "powertoys",
            "terminal", "command prompt", "cmd", "powershell", "wordpad", "character map", "remote desktop", "magnifier", "sticky notes",
            "file explorer", "quick assist", "on screen keyboard", "narrator", "ccleaner", "teamviewer", "anydesk", "putty", "wireshark")),
    };

    private static readonly (string Folder, AppCategory Category)[] FolderRules =
    {
        ("games", AppCategory.Games), ("microsoft office", AppCategory.Office), ("office", AppCategory.Office),
        ("accessories", AppCategory.Utilities), ("windows accessories", AppCategory.Utilities), ("windows ease of access", AppCategory.Utilities),
        ("windows system", AppCategory.Utilities), ("system tools", AppCategory.Utilities), ("windows powershell", AppCategory.Utilities),
        ("windows tools", AppCategory.System), ("administrative tools", AppCategory.System), ("windows administrative tools", AppCategory.System),
        ("development", AppCategory.Development), ("jetbrains", AppCategory.Development), ("visual studio", AppCategory.Development),
    };

    public static AppCategory Classify(string name, string folder, string? targetPath)
    {
        var hay = AppText.Normalize(name + " " + AppText.FileNameWithoutExtension(targetPath));
        foreach (var (category, keys) in KeywordRules)
            if (keys.Any(k => AppText.ContainsPhrase(hay, k))) return category;

        var f = AppText.Normalize(folder);
        foreach (var (folderKey, category) in FolderRules)
            if (f == folderKey || f.StartsWith(folderKey + " ", StringComparison.Ordinal)) return category;
        return AppCategory.Other;
    }
}
