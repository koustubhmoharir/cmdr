using System.Text.Json;

namespace Shared.Tui;

/// <summary>
/// Whether the terminal's font has the Nerd Font glyphs, so the file dialog can draw its icons. A terminal cannot be asked that, so this is a
/// heuristic with an override: <c>CMDR_NERD_FONT</c> (1/true/yes/on or 0/false/no/off) decides when it is set. Otherwise the terminals that ship
/// the symbols themselves (WezTerm, Ghostty, kitty) count as having them, and Windows Terminal counts when the font of the profile the window
/// runs in is a Nerd Font (its settings.json is read: from LOCALAPPDATA, or through the Windows drive mount when the app runs in WSL and
/// LOCALAPPDATA gives no file). Any other terminal does not.
/// </summary>
public static class NerdFontDetector
{
    private const string OverrideVariable = "CMDR_NERD_FONT";

    private static readonly Lazy<bool> Cached = new(() => DetectWith(
        name => Environment.GetEnvironmentVariable(name), ReadFileOrNull, ListDirectoriesOrEmpty, LastWriteTimeOrNull));

    /// <summary>
    /// Whether the terminal's font has the Nerd Font glyphs, from the real environment and the Windows Terminal settings. Decided once per process.
    /// </summary>
    public static bool Detect() => Cached.Value;

    /// <summary>
    /// Decides from the environment and the files it names. <paramref name="getEnv"/> returns a variable's value, or null when it is unset.
    /// <paramref name="readFile"/> returns a file's text, or null when the file is missing or cannot be read.
    /// <paramref name="listDirectories"/> returns the full paths of a folder's subfolders (empty when there are none or it is missing), and
    /// <paramref name="lastWriteTime"/> returns a file's last write time (UTC), or null when the file is missing. Both are used only to find
    /// the Windows Terminal settings through the Windows drive mount in WSL.
    /// </summary>
    internal static bool DetectWith(
        Func<string, string?> getEnv,
        Func<string, string?> readFile,
        Func<string, IEnumerable<string>> listDirectories,
        Func<string, DateTime?> lastWriteTime)
    {
        ArgumentNullException.ThrowIfNull(getEnv);
        ArgumentNullException.ThrowIfNull(readFile);
        ArgumentNullException.ThrowIfNull(listDirectories);
        ArgumentNullException.ThrowIfNull(lastWriteTime);

        if (OverrideFrom(getEnv(OverrideVariable)) is bool overridden)
        {
            return overridden;
        }

        if (ShipsNerdFontSymbols(getEnv))
        {
            return true;
        }

        return !string.IsNullOrEmpty(getEnv("WT_SESSION")) && WindowsTerminalFontIsNerdFont(getEnv, readFile, listDirectories, lastWriteTime);
    }

    // The value of CMDR_NERD_FONT, or null when it is unset or not one of the listed words.
    private static bool? OverrideFrom(string? value)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "1" or "true" or "yes" or "on":
                return true;
            case "0" or "false" or "no" or "off":
                return false;
            default:
                return null;
        }
    }

    private static bool ShipsNerdFontSymbols(Func<string, string?> getEnv)
    {
        string? termProgram = getEnv("TERM_PROGRAM");
        string? term = getEnv("TERM");
        return string.Equals(termProgram, "WezTerm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(termProgram, "ghostty", StringComparison.OrdinalIgnoreCase)
            || string.Equals(term, "xterm-kitty", StringComparison.OrdinalIgnoreCase)
            || string.Equals(term, "xterm-ghostty", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(getEnv("KITTY_WINDOW_ID"));
    }

    // The Windows Terminal settings files, relative to a folder that holds a user's local app data (stable, preview, unpackaged).
    private static readonly string[][] SettingsInLocalAppData =
    [
        ["Packages", "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "LocalState", "settings.json"],
        ["Packages", "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe", "LocalState", "settings.json"],
        ["Microsoft", "Windows Terminal", "settings.json"],
    ];

    // The folders under the Windows drive's Users folder that belong to no user.
    private static readonly string[] NonUserFolders = ["Public", "Default", "Default User", "All Users"];

    // Asks whether the font of the window's profile is a Nerd Font, using the settings file that Windows Terminal has: the one in LOCALAPPDATA
    // when it has one, else (in WSL, where LOCALAPPDATA is not set) the newest one among the Windows users' profiles on the drive mount.
    private static bool WindowsTerminalFontIsNerdFont(
        Func<string, string?> getEnv,
        Func<string, string?> readFile,
        Func<string, IEnumerable<string>> listDirectories,
        Func<string, DateTime?> lastWriteTime)
    {
        string? json = SettingsFromLocalAppData(getEnv("LOCALAPPDATA"), readFile);
        if (json is null && IsWsl(getEnv, readFile))
        {
            json = SettingsFromWindowsMount(readFile, listDirectories, lastWriteTime);
        }

        return json is not null && IsNerdFontFace(ProfileFace(json, getEnv("WT_PROFILE_ID")));
    }

    // The text of the first settings file that exists under the local app data folder, or null when the folder is unset or none exists.
    private static string? SettingsFromLocalAppData(string? localAppData, Func<string, string?> readFile)
    {
        if (string.IsNullOrEmpty(localAppData))
        {
            return null;
        }

        foreach (string[] segments in SettingsInLocalAppData)
        {
            string[] parts = [localAppData, .. segments];
            string? json = readFile(Path.Combine(parts));
            if (json is not null)
            {
                return json;
            }
        }

        return null;
    }

    // The text of the most recently written settings file among the Windows users' local app data folders on the Windows drive mount (the
    // running Windows Terminal's file when several users have one), or null when none exists. Any file system failure counts as missing.
    private static string? SettingsFromWindowsMount(
        Func<string, string?> readFile,
        Func<string, IEnumerable<string>> listDirectories,
        Func<string, DateTime?> lastWriteTime)
    {
        try
        {
            string[] usersParts = [MountRoot(readFile), "c", "Users"];
            string? newest = null;
            DateTime newestWritten = DateTime.MinValue;
            foreach (string userFolder in listDirectories(Path.Combine(usersParts)))
            {
                if (NonUserFolders.Contains(Path.GetFileName(userFolder), StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (string[] segments in SettingsInLocalAppData)
                {
                    string[] parts = [userFolder, "AppData", "Local", .. segments];
                    string candidate = Path.Combine(parts);
                    if (lastWriteTime(candidate) is DateTime written && (newest is null || written > newestWritten))
                    {
                        newest = candidate;
                        newestWritten = written;
                    }
                }
            }

            return newest is null ? null : readFile(newest);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    // Whether the process runs in WSL: WSL_DISTRO_NAME is set, or the kernel version names Microsoft.
    private static bool IsWsl(Func<string, string?> getEnv, Func<string, string?> readFile) =>
        !string.IsNullOrEmpty(getEnv("WSL_DISTRO_NAME"))
        || (readFile("/proc/version") is string version && version.Contains("microsoft", StringComparison.OrdinalIgnoreCase));

    // The folder that holds the Windows drives: root from the [automount] section of /etc/wsl.conf, else /mnt/. Always ends with a slash.
    private static string MountRoot(Func<string, string?> readFile)
    {
        string root = AutomountRoot(readFile("/etc/wsl.conf")) ?? "/mnt/";
        return root.EndsWith('/') ? root : root + "/";
    }

    // The root key of the [automount] section of a wsl.conf text, without quotes; null when there is none or it is empty. Lines that start with
    // # or ; are comments. Section and key names are case-insensitive.
    private static string? AutomountRoot(string? wslConf)
    {
        if (wslConf is null)
        {
            return null;
        }

        bool inAutomount = false;
        foreach (string raw in wslConf.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[')
            {
                inAutomount = line.EndsWith(']') && string.Equals(line[1..^1].Trim(), "automount", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            int equals = line.IndexOf('=');
            if (!inAutomount || equals < 0 || !string.Equals(line[..equals].Trim(), "root", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && (value[0] is '"' or '\'') && value[^1] == value[0])
            {
                value = value[1..^1].Trim();
            }

            return value.Length > 0 ? value : null;
        }

        return null;
    }

    // The font face of the profile with the given id, else of the defaults, else Windows Terminal's default font. Null when the JSON is not a
    // readable settings object.
    private static string? ProfileFace(string json, string? profileIdFromEnv)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            JsonElement root = document.RootElement;
            string? profileId = string.IsNullOrEmpty(profileIdFromEnv) ? StringProperty(root, "defaultProfile") : profileIdFromEnv;

            JsonElement defaults = default;
            IEnumerable<JsonElement> profiles = [];
            if (root.TryGetProperty("profiles", out JsonElement profilesElement))
            {
                if (profilesElement.ValueKind == JsonValueKind.Array)
                {
                    // The legacy shape: the profiles are the array itself, and there are no defaults.
                    profiles = profilesElement.EnumerateArray();
                }
                else if (profilesElement.ValueKind == JsonValueKind.Object)
                {
                    if (profilesElement.TryGetProperty("defaults", out JsonElement defaultsElement) && defaultsElement.ValueKind == JsonValueKind.Object)
                    {
                        defaults = defaultsElement;
                    }

                    if (profilesElement.TryGetProperty("list", out JsonElement listElement) && listElement.ValueKind == JsonValueKind.Array)
                    {
                        profiles = listElement.EnumerateArray();
                    }
                }
            }

            JsonElement? profile = FindProfile(profiles, profileId);
            return (profile.HasValue ? FaceOf(profile.Value) : null) ?? (defaults.ValueKind == JsonValueKind.Object ? FaceOf(defaults) : null) ?? "Cascadia Mono";
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The profile whose guid is the id, compared without the braces and case-insensitively. Null when the id is empty or no profile has it.
    private static JsonElement? FindProfile(IEnumerable<JsonElement> profiles, string? profileId)
    {
        string? wanted = NormalizeGuid(profileId);
        if (wanted is null)
        {
            return null;
        }

        foreach (JsonElement profile in profiles)
        {
            if (profile.ValueKind == JsonValueKind.Object
                && NormalizeGuid(StringProperty(profile, "guid")) is string guid
                && string.Equals(guid, wanted, StringComparison.OrdinalIgnoreCase))
            {
                return profile;
            }
        }

        return null;
    }

    private static string? NormalizeGuid(string? guid) => guid?.Trim().Trim('{', '}') is { Length: > 0 } normalized ? normalized : null;

    // The face of a profile or of the defaults: font.face, else fontFace. Null when neither is set to a non-empty string.
    private static string? FaceOf(JsonElement element)
    {
        if (element.TryGetProperty("font", out JsonElement font) && font.ValueKind == JsonValueKind.Object
            && StringProperty(font, "face") is string face)
        {
            return face;
        }

        return StringProperty(element, "fontFace");
    }

    // The string value of a property, or null when it is missing, not a string, or blank.
    private static string? StringProperty(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is string text
            && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return null;
    }

    /// <summary>
    /// Whether a font face is a Nerd Font: a name that contains "Nerd Font", or a word "NF", "NFM" or "NFP" (for example "CaskaydiaCove NF").
    /// The face may be a comma-separated list of fallback fonts, and any of them counts.
    /// </summary>
    internal static bool IsNerdFontFace(string? face)
    {
        if (string.IsNullOrWhiteSpace(face))
        {
            return false;
        }

        if (face.Contains("Nerd Font", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return face.Split([' ', ',', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Any(word => word is "NF" or "NFM" or "NFP");
    }

    private static string? ReadFileOrNull(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static string[] ListDirectoriesOrEmpty(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    private static DateTime? LastWriteTimeOrNull(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
