using Cmdr.Tui;

namespace Termex;

/// <summary>What the Run command field starts with: the command that runs the selected file.</summary>
internal static class RunField
{
    // What cmd reads as more than a part of a name.
    private const string CmdSpecial = " &()[]{}^=;!'+,~`";

    /// <summary>
    /// The path of the file from the working folder, quoted for the shell. Empty when there is no file, or when its name has a control
    /// character, which a terminal would act on.
    /// </summary>
    /// <param name="kind">The shell that reads the command.</param>
    /// <param name="folder">The full path of the working folder.</param>
    /// <param name="file">The full path of the file, or null.</param>
    public static string For(ShellKind kind, string folder, string? file)
    {
        if (file is null || file.Any(char.IsControl)) return "";
        string relative = Path.GetRelativePath(folder, file);
        bool outside = Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        string path = outside ? file : (kind == ShellKind.Cmd ? ".\\" : "./") + relative;
        switch (kind)
        {
            case ShellKind.PowerShell:
                string literal = CommandLineFormatter.QuotePowerShell(path);
                return literal.StartsWith('\'') ? "& " + literal : literal;
            case ShellKind.Cmd:
                string quoted = path.Any(CmdSpecial.Contains) ? $"\"{path}\"" : path;

                // cmd opens a .ps1 file in an editor rather than running it.
                return path.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? "powershell -File " + quoted : quoted;
            default:
                return CommandLineFormatter.QuotePosix(path);
        }
    }
}
