using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>
/// Random trees, conflict answers and cancellation points, against the one promise that matters: no content is lost unless the user chose to
/// overwrite it. Every file has content of its own, so a lost or damaged file shows as content that is nowhere.
/// </summary>
[Collection("dev-shm")] // One test fills /dev/shm, so the classes that use it do not run at the same time.
public class FileJobSafetyTests
{
    [Theory]
    [InlineData(FileJobKind.Copy)]
    [InlineData(FileJobKind.Move)]
    public void MissingDestination_RequiresPermissionAndCreatesOnlyAfterSafetyChecks(FileJobKind kind)
    {
        using var dir = new TempDir();
        string source = dir.File("source");
        File.WriteAllText(source, "content");
        string destination = Path.Join(dir.Path, "new", "destination");
        var host = new ScriptedHost();
        FileJobResult Run(bool create, CancellationToken token = default) => FileJob.Run(
            new FileJobRequest(kind, [source], destination) { CreateDestination = create }, host, new FileJobProgress(), token);

        Assert.NotEmpty(Run(false).Errors);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.True(Run(true, cancelled.Token).Cancelled);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        Assert.Empty(Run(true).Errors);
        Assert.Equal("content", File.ReadAllText(Path.Join(destination, "source")));
    }

    [Theory]
    [InlineData(FileJobKind.Copy)]
    [InlineData(FileJobKind.Move)]
    public void MissingDestination_IsNotCreatedForMissingSourceOrSelf(FileJobKind kind)
    {
        using var dir = new TempDir();
        string source = dir.File("source");
        Directory.CreateDirectory(source);
        string destination = Path.Join(source, "new", "destination");
        FileJobResult Run(string item) => FileJob.Run(
            new FileJobRequest(kind, [item], destination) { CreateDestination = true }, new ScriptedHost(), new FileJobProgress(), default);
        Assert.NotEmpty(Run(dir.File("missing")).Errors);
        Assert.NotEmpty(Run(source).Errors);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        if (!OperatingSystem.IsWindows())
        {
            string alias = dir.File("alias");
            Directory.CreateSymbolicLink(alias, source);
            destination = Path.Join(alias, "new", "destination");
            Assert.NotEmpty(Run(source).Errors);
            Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
        }
    }

    private const string OtherFileSystem = "/dev/shm";

    [Theory]
    [InlineData(FileJobKind.Copy, false)]
    [InlineData(FileJobKind.Move, false)]
    [InlineData(FileJobKind.Copy, true)]
    [InlineData(FileJobKind.Move, true)]
    public void NoContentIsLost_WhateverIsAnsweredAndWheneverItIsCancelled(FileJobKind kind, bool acrossFileSystems)
    {
        using var dir = new TempDir();
        string other = dir.File("other");
        if (acrossFileSystems)
        {
            if (!Directory.Exists(OtherFileSystem) || FileEntry.SameDevice(dir.Path, OtherFileSystem)) return;
            other = Path.Join(OtherFileSystem, "file-job-" + Guid.NewGuid().ToString("N"));
        }

        try
        {
            for (int seed = 0; seed < 150; seed++)
            {
                var random = new Random(seed);
                string source = Path.Join(dir.Path, "source" + seed);
                string target = Path.Join(other, "target" + seed);
                Directory.CreateDirectory(source);
                Directory.CreateDirectory(target);
                Fill(source, "s", random, depth: 0);
                Fill(target, "t", random, depth: 0);
                Dictionary<string, string> before = Contents(source, target);

                var overwritten = new List<string>();
                var host = new ScriptedHost
                {
                    Answer = conflict =>
                    {
                        ConflictChoice choice = random.Next(20) == 0 ? ConflictChoice.Cancel : (ConflictChoice)random.Next(3);
                        if (choice == ConflictChoice.Overwrite && !conflict.CanOverwrite) choice = ConflictChoice.KeepBoth;
                        return new ConflictAnswer(choice, ForAll: random.Next(8) == 0);
                    },
                    Refuse = (operation, path) =>
                    {
                        if (operation == "overwrite") overwritten.Add(File.ReadAllText(path));
                        return null;
                    },
                };
                using var cancellation = new CancellationTokenSource();
                int cancelAfter = random.Next(40);
                var progress = new FileJobProgress { OnCurrent = _ => { if (--cancelAfter == 0) cancellation.Cancel(); } };

                FileJobResult result = FileJob.Run(
                    new FileJobRequest(kind, Directory.GetFileSystemEntries(source), target), host, progress, cancellation.Token);

                Dictionary<string, string> after = Contents(source, target);
                foreach ((string content, string path) in before)
                {
                    Assert.True(
                        after.ContainsKey(content) || overwritten.Contains(content),
                        $"Seed {seed}: the content of {path} is gone. Errors: {string.Join("; ", result.Errors)}");
                }

                Assert.All(after.Keys, content => Assert.True(before.ContainsKey(content), $"Seed {seed}: damaged content '{content}'"));
                Assert.False(Files.HasTempFiles(target), $"Seed {seed}: a temporary file was left");
                Assert.Empty(result.Errors);
                if (kind == FileJobKind.Copy)
                {
                    Assert.All(before.Where(item => item.Value.StartsWith(source, StringComparison.Ordinal)), item => Assert.Equal(item.Key, File.ReadAllText(item.Value)));
                }

                // The other file system can be a small one.
                Directory.Delete(source, recursive: true);
                Directory.Delete(target, recursive: true);
            }
        }
        finally
        {
            if (acrossFileSystems && Directory.Exists(other)) Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void SkipAll_WhereNothingCanBeOverwritten_DoesNotSkipTheFilesChosenToBeOverwritten()
    {
        using var dir = new TempDir();
        string source = dir.File("source");
        string target = dir.File("target");
        Files.Write(Path.Join(source, "a"), "new a");
        Files.Write(Path.Join(source, "b"), "a file where the target has a folder");
        Files.Write(Path.Join(source, "c"), "new c");
        Files.Write(Path.Join(target, "a"), "old a");
        Files.Write(Path.Join(target, "b", "inside"), "kept");
        Files.Write(Path.Join(target, "c"), "old c");
        var host = new ScriptedHost
        {
            Answer = conflict => new ConflictAnswer(conflict.CanOverwrite ? ConflictChoice.Overwrite : ConflictChoice.Skip, ForAll: true),
        };

        Job.Copy([Path.Join(source, "a"), Path.Join(source, "b"), Path.Join(source, "c")], target, host);

        Assert.Equal("new a", Files.Read(Path.Join(target, "a")));
        Assert.Equal("kept", Files.Read(Path.Join(target, "b", "inside")));
        Assert.Equal("new c", Files.Read(Path.Join(target, "c")));
        Assert.Equal(2, host.Conflicts.Count);
    }

    private static void Fill(string folder, string mark, Random random, int depth)
    {
        // Few names, so that the two trees clash often, also a file with a folder.
        foreach (string name in new[] { "a", "b", "c.txt", "d" })
        {
            string path = Path.Join(folder, name);
            int kind = random.Next(5);
            if (kind <= 1) File.WriteAllText(path, $"{mark}:{Guid.NewGuid():N}" + new string('x', random.Next(10) == 0 ? 150_000 : random.Next(2_000)));
            else if (kind <= 3 && depth < 3)
            {
                Directory.CreateDirectory(path);
                Fill(path, mark, random, depth + 1);
            }
        }
    }

    private static Dictionary<string, string> Contents(params string[] folders)
    {
        var contents = new Dictionary<string, string>();
        foreach (string file in folders.SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)))
        {
            contents[File.ReadAllText(file)] = file;
        }

        return contents;
    }
}
