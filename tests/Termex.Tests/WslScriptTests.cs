using System.Diagnostics;
using System.Text;

namespace Termex.Tests;

// The script of a WSL tab, run for real through its boot line in a pseudo terminal that script makes, with a home folder of its own. Skipped where
// there is no script or no such shell.
public class WslScriptTests
{
    private const string Prompt = "PROMPT> ";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("bash")]
    [InlineData("zsh")]
    public void Open_shell_ends_at_a_prompt_in_the_folder(string name)
    {
        Run(name, null, terminal =>
        {
            terminal.Await(Prompt);
            terminal.Type("pwd; hello\n");
            terminal.Await("it's a folder;é", "alias-ran");
        });
    }

    [Theory]
    [InlineData("bash")]
    [InlineData("zsh")]
    public void Run_command_has_the_aliases_and_Ctrl_C_returns_to_the_prompt(string name)
    {
        // The quotes keep the words out of the echo of what is typed.
        Run(name, "hello; echo sta''rted; sleep 60; echo not''reached", terminal =>
        {
            terminal.Await("alias-ran", "started");
            terminal.Type("\u0003");
            terminal.Await(Prompt);
            terminal.Type("pwd; echo do''ne\n");
            terminal.Await("it's a folder;é", "done");
            Assert.DoesNotContain("notreached", terminal.Text);
        });
    }

    private static void Run(string name, string? command, Action<Terminal> steps)
    {
        if (OperatingSystem.IsWindows()) return;
        string? script = Installed("script");
        string? shell = Installed(name);
        if (script is null || shell is null) return;

        string home = Path.Combine(Path.GetTempPath(), $"termex-wsl-{Guid.NewGuid():N}");
        string folder = Path.Combine(home, "it's a folder;é");
        Directory.CreateDirectory(folder);
        try
        {
            string settings = $"alias hello='echo alias\"\"-ran'\nPS1='{Prompt}'\n";

            // A login bash reads the profile, and zsh its own file.
            File.WriteAllText(Path.Combine(home, ".bash_profile"), settings);
            File.WriteAllText(Path.Combine(home, ".zshrc"), settings);
            string boot = TerminalLaunch.WslBoot(TerminalLaunch.WslScript(folder, shell, command));
            var start = new ProcessStartInfo(script)
            {
                ArgumentList = { "-qfec", $"sh -c '{boot}'", "/dev/null" },
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            start.Environment["HOME"] = home;
            start.Environment["TERM"] = "xterm";
            start.Environment["LANG"] = "C.UTF-8";
            start.Environment.Remove("ZDOTDIR");
            start.Environment.Remove("PROMPT_COMMAND");
            using var terminal = new Terminal(Process.Start(start)!);
            steps(terminal);
        }
        finally
        {
            Directory.Delete(home, true);
        }

        static string? Installed(string program) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Select(path => Path.Combine(path, program)).FirstOrDefault(File.Exists);
    }

    private sealed class Terminal : IDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _text = new();
        private int _seen;

        public Terminal(Process process)
        {
            _process = process;
            new Thread(Read) { IsBackground = true }.Start();
        }

        public string Text
        {
            get { lock (_text) return _text.ToString(); }
        }

        public void Type(string keys)
        {
            _process.StandardInput.Write(keys);
            _process.StandardInput.Flush();
        }

        // Waits for each text after what was waited for before.
        public void Await(params string[] texts)
        {
            foreach (string text in texts)
            {
                var waited = Stopwatch.StartNew();
                int at;
                while ((at = Text.IndexOf(text, _seen, StringComparison.Ordinal)) < 0)
                {
                    Assert.True(waited.Elapsed < Patience, $"'{text}' did not appear in:\n{Text}");
                    Thread.Sleep(20);
                }

                _seen = at + text.Length;
            }
        }

        private void Read()
        {
            var buffer = new char[4096];
            try
            {
                int count;
                while ((count = _process.StandardOutput.Read(buffer, 0, buffer.Length)) > 0)
                {
                    lock (_text) _text.Append(buffer, 0, count);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        public void Dispose()
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
            _process.Dispose();
        }
    }
}
