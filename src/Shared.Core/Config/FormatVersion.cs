using System.Reflection;
using System.Text.Json;

namespace Shared.Core;

/// <summary>
/// The configuration format version check shared by the apps. A configuration file may have a top-level <c>"version"</c> member; a
/// file whose version is newer than the app reads is refused with a message asking the user to upgrade, before anything else in it is
/// read, so that unknown values of a newer format do not produce confusing errors.
/// </summary>
public static class FormatVersion
{
    /// <summary>The member that holds the format version, at the top of the file.</summary>
    public const string Pointer = "/version";

    private const string Member = "version";

    /// <summary>
    /// Returns the detail of a refusal when <paramref name="root"/> is an object whose <c>version</c> member is an integer greater than
    /// <paramref name="supported"/>, and null otherwise. A missing, non-numeric or non-integer version, or one that is not greater than
    /// <paramref name="supported"/>, is not a refusal; other problems with the value are left to the normal validation.
    /// </summary>
    /// <param name="root">The root value of the file.</param>
    /// <param name="supported">The highest format the app reads.</param>
    /// <param name="app">The app's name, for the message (<c>cmdr</c> or <c>logvu</c>).</param>
    /// <returns>The detail, e.g. <c>uses configuration format 3, but cmdr 0.1.0 reads formats up to 2. Upgrade cmdr to open it.</c>, or null.</returns>
    public static string? TooNew(JsonElement root, int supported, string app)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(Member, out JsonElement value)
            || value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (value.TryGetInt64(out long integer))
        {
            return integer > supported ? Detail(value, supported, app) : null;
        }

        if (value.TryGetDouble(out double number))
        {
            // A fraction is not an integer; a whole number beyond Int64 is still a format too new.
            return number == Math.Floor(number) && number > supported ? Detail(value, supported, app) : null;
        }

        // The number is too large for a double. Only a positive one can be a format too new; a negative one is not.
        return value.GetRawText().StartsWith('-') ? null : Detail(value, supported, app);
    }

    private static string Detail(JsonElement value, int supported, string app) =>
        $"uses configuration format {value.GetRawText()}, but {app} {AppVersion()} reads formats up to {supported}. Upgrade {app} to open it.";

    // The informational version of this assembly, without any "+suffix" (the build's source revision).
    private static string AppVersion()
    {
        string? version = typeof(FormatVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = version?.IndexOf('+', StringComparison.Ordinal) ?? -1;
        if (plus >= 0)
        {
            version = version![..plus];
        }

        return string.IsNullOrWhiteSpace(version) ? "unknown" : version.Trim();
    }
}
