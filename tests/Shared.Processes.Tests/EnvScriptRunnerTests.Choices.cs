namespace Shared.Processes.Tests;

// The input choices runs (EnvScriptRunner.RunChoicesAsync) share the launch helpers and the timeout of the environment script runs.
public partial class EnvScriptRunnerTests
{
    [Fact]
    public async Task Choices_ArrayOfStrings_ListedInOrder()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["b","a","c"]'""", dir.Path));

        Assert.True(result.Succeeded, result.Error);
        Assert.Null(result.Error);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(new[] { "b", "a", "c" }, result.Choices);
    }

    [Fact]
    public async Task Choices_WhitespaceAndByteOrderMark_AreTolerated()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '\357\273\277 \n\t["1"]\r\n  \n'""", dir.Path));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(new[] { "1" }, result.Choices);
    }

    [Fact]
    public async Task Choices_EmptyArray_IsAnEmptyList()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '[]'""", dir.Path));

        Assert.True(result.Succeeded, result.Error);
        Assert.Empty(result.Choices!);
    }

    [Fact]
    public async Task Choices_NotAnArray_IsRejected()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '{"A":"1"}'""", dir.Path));

        Assert.False(result.Succeeded);
        Assert.Null(result.Choices);
        Assert.Equal("output is not a JSON array: found an object", result.Error);
    }

    [Fact]
    public async Task Choices_EmptyOutput_IsRejected()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh(":", dir.Path));

        Assert.Equal("output is not a JSON array: empty output", result.Error);
    }

    [Fact]
    public async Task Choices_InvalidJson_IsRejectedWithItsPosition()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["a",'""", dir.Path));

        Assert.False(result.Succeeded);
        Assert.StartsWith("output is not a JSON array: invalid JSON", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Choices_NonStringElement_IsRejected()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["a",1]'""", dir.Path));

        Assert.Equal("element 2 is not a string", result.Error);
    }

    [Fact]
    public async Task Choices_EmptyString_IsRejected()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["a",""]'""", dir.Path));

        Assert.Equal("element 2 is empty", result.Error);
    }

    [Fact]
    public async Task Choices_Duplicates_AreDroppedKeepingTheFirst()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["b","a","b","a","c"]'""", dir.Path));

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(new[] { "b", "a", "c" }, result.Choices);
    }

    [Fact]
    public async Task Choices_MoreThan10000Elements_IsRejected()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '[%s]' "$(seq 1 10001 | sed 's/.*/"&"/' | paste -sd, -)" """, dir.Path));

        Assert.False(result.Succeeded);
        Assert.Equal("output has more than 10000 elements", result.Error);
    }

    [Fact]
    public async Task Choices_NonZeroExit_KeepsStderr_AndOmitsTheChoices()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '%s' '["secret-value"]'; printf 'boom detail\n' >&2; exit 3""", dir.Path));

        Assert.False(result.Succeeded);
        Assert.Null(result.Choices);
        Assert.Equal("exited with code 3", result.Error);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("boom detail", result.StdErr);
        Assert.DoesNotContain("secret-value", result.Error);
    }

    [Fact]
    public async Task Choices_Timeout_IsAFailure()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();

        InputChoicesResult result = await RunChoicesAsync(Sh("""sleep 30""", dir.Path), TimeSpan.FromSeconds(1));

        Assert.False(result.Succeeded);
        Assert.Equal("timed out after 1 s", result.Error);
        Assert.Null(result.ExitCode);
    }

    [Fact]
    public async Task Choices_MissingWorkingDirectory_ReportsCouldNotStart()
    {
        if (!OperatingSystem.IsLinux()) return;

        using var dir = new TempDir();
        string missing = Path.Combine(dir.Path, "does-not-exist");

        InputChoicesResult result = await RunChoicesAsync(Sh("""printf '[]'""", missing));

        Assert.False(result.Succeeded);
        Assert.StartsWith("could not start: ", result.Error, StringComparison.Ordinal);
    }

    private static Task<InputChoicesResult> RunChoicesAsync(LaunchSpec spec, TimeSpan? timeout = null) =>
        new EnvScriptRunner().RunChoicesAsync(spec, timeout ?? LongTimeout, CancellationToken.None);
}
