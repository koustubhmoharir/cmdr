using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cleanup.Core.Categories;
using Shared.Core;

namespace Cleanup.Core.Config;

/// <summary>
/// Reads and validates a cleanup configuration file. Validation runs once over the members in the order the file documents them, and reports
/// the first error with its JSON pointer. Nothing is deleted or scanned here.
/// </summary>
public static class CleanupConfigLoader
{
    /// <summary>The configuration format this version reads.</summary>
    public const int FormatVersion = 1;

    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];

    private static readonly JsonDocumentOptions FormatDocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly Regex IdlePattern = new(@"^([1-9][0-9]{0,5})([mhd])$", RegexOptions.CultureInvariant);
    private static readonly Regex SizePattern = new(@"^([1-9][0-9]{0,8})(KB|MB|GB)$", RegexOptions.CultureInvariant);

    /// <summary>Reads, parses and validates the file at <paramref name="configPath"/>.</summary>
    /// <exception cref="CleanupConfigException">The file cannot be read, is malformed, is of a newer format, or has an invalid setting.</exception>
    public static CleanupSettings Read(string configPath)
    {
        string fullPath = FullPath(configPath);
        return Build(fullPath, ReadBytes(fullPath));
    }

    /// <summary>As <see cref="Read(string)"/>, but parses <paramref name="text"/> as the file's content. The path names the file in
    /// messages, and relative paths start from its folder.</summary>
    /// <exception cref="CleanupConfigException">The text is malformed, is of a newer format, or has an invalid setting.</exception>
    public static CleanupSettings Read(string configPath, string text)
    {
        string fullPath = FullPath(configPath);
        ArgumentNullException.ThrowIfNull(text);
        return Build(fullPath, Encoding.UTF8.GetBytes(text));
    }

    private static string FullPath(string configPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(configPath);
        try
        {
            return Path.GetFullPath(configPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new CleanupConfigException($"Invalid configuration path '{configPath}': {ex.Message}", ex.Message, null, innerException: ex);
        }
    }

    private static byte[] ReadBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CleanupConfigException($"Could not read configuration file '{path}': {ex.Message}", ex.Message, null, innerException: ex);
        }
    }

    private static CleanupSettings Build(string path, byte[] bytes)
    {
        CleanupConfigDocument document = Deserialize(path, bytes);
        return Validate(path, document);
    }

    private static CleanupConfigDocument Deserialize(string path, byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(Utf8Bom))
        {
            bytes = bytes[Utf8Bom.Length..];
        }

        // A newer format is refused before the document is read, since it may hold members this version does not know.
        string? tooNew = null;
        try
        {
            using JsonDocument parsed = JsonDocument.Parse(bytes, FormatDocumentOptions);
            tooNew = Shared.Core.FormatVersion.TooNew(parsed.RootElement, FormatVersion, "cleanup");
        }
        catch (JsonException)
        {
            // Reported below.
        }

        if (tooNew is not null)
        {
            throw new CleanupConfigException($"Configuration file '{path}' {tooNew}", tooNew, Shared.Core.FormatVersion.Pointer);
        }

        CleanupConfigDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(bytes, CleanupConfigJsonContext.Default.CleanupConfigDocument);
        }
        catch (JsonException ex)
        {
            string detail = Detail(ex.Message);
            throw new CleanupConfigException(
                $"Malformed JSON in '{path}' at line {(ex.LineNumber ?? 0) + 1}, position {(ex.BytePositionInLine ?? 0) + 1}: " +
                $"{detail} (path: {ex.Path ?? "$"})",
                detail,
                ex.Path is null ? null : JsonPath.ToPointer(ex.Path),
                innerException: ex);
        }

        return document ?? throw new CleanupConfigException(
            $"Configuration file '{path}': $: expected a JSON object, found null",
            "$: expected a JSON object, found null",
            string.Empty);
    }

    /// <summary>The message of a JSON exception without its trailing location, which is reported separately.</summary>
    private static string Detail(string message)
    {
        int end = message.Length;
        foreach (string marker in new[] { " Path: ", " LineNumber: " })
        {
            int index = message.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && index < end)
            {
                end = index;
            }
        }

        return message[..end];
    }

    private static CleanupSettings Validate(string path, CleanupConfigDocument document)
    {
        if (document.Version is { } version && version < 1)
        {
            throw Error(path, "version", $"must be 1 or more, got {version}", Pointer("version"));
        }

        ConfigFolder start = StartOf(path);
        var allowed = new List<ConfiguredPath>();
        List<string?> allowedDocuments = document.Allowed ?? [];
        for (int i = 0; i < allowedDocuments.Count; i++)
        {
            allowed.Add(PathOf(path, $"allowed[{i}]", Pointer("allowed", i.ToString(CultureInfo.InvariantCulture)), allowedDocuments[i], wildcards: false, start));
        }

        var excluded = new List<ExcludedEntry>();
        List<string?> excludedDocuments = document.Excluded ?? [];
        for (int i = 0; i < excludedDocuments.Count; i++)
        {
            string display = $"excluded[{i}]";
            string pointer = Pointer("excluded", i.ToString(CultureInfo.InvariantCulture));
            string? text = excludedDocuments[i];
            if (text is null)
            {
                throw Error(path, display, "must be a string, not null", pointer);
            }

            // A text with a separator is a path, relative to the file when it is not absolute. Without one it is a name, but for . and ..
            if (ConfiguredPath.LooksLikePath(text) || text.Contains('/') || text is "." or "..")
            {
                excluded.Add(new ExcludedEntry(PathOf(path, display, pointer, text, wildcards: false, start), null));
            }
            else if (ConfiguredPath.IsName(text))
            {
                excluded.Add(new ExcludedEntry(null, text));
            }
            else
            {
                throw Error(path, display, $"'{text}' is neither a path (/x, C:\\x, C:/x, ~/x or a/x) nor a name without a separator", pointer);
            }
        }

        var categories = new Dictionary<string, CategorySettings>();
        if (document.Categories is not null)
        {
            foreach ((string id, CategoryDocument? category) in document.Categories)
            {
                categories[id] = Category(path, id, category, start);
            }
        }

        return new CleanupSettings(allowed, excluded, categories);
    }

    private static ConfigFolder StartOf(string path)
    {
        try
        {
            return ConfigFolder.Of(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CleanupConfigException($"The folder of '{path}' cannot be read: {ex.Message}", ex.Message, null, innerException: ex);
        }
    }

    private static CategorySettings Category(string path, string id, CategoryDocument? document, ConfigFolder start)
    {
        string display = $"categories.{id}";
        string pointer = Pointer("categories", id);
        CleanupCategory? category = CleanupCategories.Find(id)
            ?? throw Error(path, display, $"'{id}' is not a cleanup category", pointer, onKey: true);
        if (document is null)
        {
            throw Error(path, display, "must be an object, not null", pointer);
        }

        IReadOnlyList<ConfiguredPath>? folders = null;
        if (document.Folders is not null)
        {
            var list = new List<ConfiguredPath>();
            for (int i = 0; i < document.Folders.Count; i++)
            {
                string folderPointer = Pointer("categories", id, "folders", i.ToString(CultureInfo.InvariantCulture));
                list.Add(PathOf(path, $"{display}.folders[{i}]", folderPointer, document.Folders[i], wildcards: true, start));
            }

            folders = list;
        }

        TimeSpan? idle = document.Idle is null ? null : TakesIdle(path, id, "idle", category.TakesIdle, document.Idle);
        TimeSpan? largeIdle = document.LargeIdle is null ? null : TakesIdle(path, id, "largeIdle", category.TakesLargeIdle, document.LargeIdle);

        long? largeSize = null;
        if (document.LargeSize is not null)
        {
            if (!category.TakesLargeIdle)
            {
                throw Error(path, $"{display}.largeSize", $"{id} does not take largeSize", Pointer("categories", id, "largeSize"), onKey: true);
            }

            largeSize = Size(path, $"{display}.largeSize", Pointer("categories", id, "largeSize"), document.LargeSize);
        }

        return new CategorySettings(document.Enabled, document.Selected, folders, idle, largeIdle, largeSize);
    }

    private static TimeSpan TakesIdle(string path, string id, string member, bool takes, string text)
    {
        string memberPath = $"categories.{id}.{member}";
        string memberPointer = Pointer("categories", id, member);
        if (!takes)
        {
            throw Error(path, memberPath, $"{id} does not take {member}", memberPointer, onKey: true);
        }

        Match match = IdlePattern.Match(text);
        if (!match.Success)
        {
            throw Error(path, memberPath, $"'{text}' is not a time: a whole number and m, h or d, such as 14d", memberPointer);
        }

        int amount = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value switch
        {
            "m" => TimeSpan.FromMinutes(amount),
            "h" => TimeSpan.FromHours(amount),
            _ => TimeSpan.FromDays(amount),
        };
    }

    private static long Size(string path, string display, string pointer, string text)
    {
        Match match = SizePattern.Match(text);
        if (!match.Success)
        {
            throw Error(path, display, $"'{text}' is not a size: a whole number and KB, MB or GB, such as 20MB", pointer);
        }

        long amount = long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        long unit = match.Groups[2].Value switch
        {
            "KB" => 1024L,
            "MB" => 1024L * 1024,
            _ => 1024L * 1024 * 1024,
        };
        return amount * unit;
    }

    private static ConfiguredPath PathOf(string path, string display, string pointer, string? text, bool wildcards, ConfigFolder start)
    {
        if (text is null)
        {
            throw Error(path, display, "must be a string, not null", pointer);
        }

        ConfiguredPath? parsed = ConfiguredPath.Parse(text, wildcards, start, out string? problem);
        return parsed ?? throw Error(path, display, problem ?? "is not valid", pointer);
    }

    private static CleanupConfigException Error(string path, string display, string problem, string pointer, bool onKey = false)
    {
        string detail = $"{display}: {problem}";
        return new CleanupConfigException($"Configuration file '{path}': {detail}", detail, pointer, onKey);
    }

    /// <summary>An RFC 6901 pointer from its tokens: each is escaped, so a category id may hold any character.</summary>
    private static string Pointer(params string[] tokens) =>
        string.Concat(tokens.Select(token => "/" + token.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)));

    /// <summary>Converts the JSON paths of the parser (<c>$.a[0]</c>, <c>$['a b']</c>) into pointers.</summary>
    private static class JsonPath
    {
        public static string ToPointer(string jsonPath)
        {
            var tokens = new List<string>();
            int i = jsonPath.StartsWith('$') ? 1 : 0;
            while (i < jsonPath.Length)
            {
                if (jsonPath[i] == '.')
                {
                    int end = i + 1;
                    while (end < jsonPath.Length && jsonPath[end] is not '.' and not '[')
                    {
                        end++;
                    }

                    tokens.Add(jsonPath[(i + 1)..end]);
                    i = end;
                }
                else if (jsonPath.AsSpan(i).StartsWith("['"))
                {
                    int end = jsonPath.IndexOf("']", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? jsonPath.Length : end;
                    tokens.Add(jsonPath[(i + 2)..end]);
                    i = end + 2;
                }
                else if (jsonPath[i] == '[')
                {
                    int end = jsonPath.IndexOf(']', i);
                    end = end < 0 ? jsonPath.Length : end;
                    tokens.Add(jsonPath[(i + 1)..end]);
                    i = end + 1;
                }
                else
                {
                    i++;
                }
            }

            return Pointer(tokens.ToArray());
        }

    }
}
