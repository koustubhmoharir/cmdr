using System.Diagnostics;
using Shared.Core;
using Shared.Core.Tests.Config;

namespace Shared.Core.Tests.Files;

/// <summary>
/// The details a file browser shows beyond its common columns. On Linux the permissions and owner are checked against the explicit text
/// and against stat; on other systems they are null. The Windows blocked flag is checked only where it can be read without a Windows machine.
/// </summary>
public class FileDetailsReaderTests
{
    // The output of stat for a path, with one format. Used only on Linux, where stat is present.
    private static string Stat(string path, string format)
    {
        var start = new ProcessStartInfo("stat") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(format);
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("stat did not start.");
        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    private static FolderEntry EntryOf(string folder, string name)
    {
        FolderContents contents = FolderListing.Read(folder);
        return contents.Entries.Single(e => e.Name == name);
    }

    [Theory]
    [InlineData(0x81A4u, false, "-rw-r--r--")]
    [InlineData(0x8180u, false, "-rw-------")]
    [InlineData(0x8000u, false, "----------")]
    [InlineData(0x41EDu, false, "drwxr-xr-x")]
    [InlineData(0x89EDu, false, "-rwsr-xr-x")]
    [InlineData(0x89A4u, false, "-rwSr--r--")]
    [InlineData(0x85E8u, false, "-rwxr-s---")]
    [InlineData(0x85A0u, false, "-rw-r-S---")]
    [InlineData(0x43FFu, false, "drwxrwxrwt")]
    [InlineData(0x43FEu, false, "drwxrwxrwT")]
    [InlineData(0x11A4u, false, "prw-r--r--")]
    [InlineData(0xC1EDu, false, "srwxr-xr-x")]
    [InlineData(0x61B0u, false, "brw-rw----")]
    [InlineData(0x2190u, false, "crw--w----")]
    [InlineData(0u, false, "?---------")]
    [InlineData(0x81A0u, true, "lrw-r-----")]
    [InlineData(0xA1FFu, true, "lrwxrwxrwx")]
    public void PermissionText_shows_the_type_then_the_bits_as_ls_does(uint mode, bool isLink, string expected)
    {
        Assert.Equal(expected, FileDetailsReader.PermissionText(mode, isLink));
    }

    [Fact]
    public void NameOrNumber_gives_the_number_of_an_id_with_no_name()
    {
        Assert.Equal("4242", FileDetailsReader.NameOrNumber(4242, null));
        Assert.Equal("0", FileDetailsReader.NameOrNumber(0, null));
        Assert.Equal("root", FileDetailsReader.NameOrNumber(0, "root"));
    }

    [Theory]
    [InlineData("[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://example.test/\r\n", true)]
    [InlineData("[ZoneTransfer]\nZoneId=4\n", true)]
    [InlineData("[ZoneTransfer]\r\n  zoneid = 3  \r\n", true)]
    [InlineData("[ZoneTransfer]\nZoneId=2\n", false)]
    [InlineData("[ZoneTransfer]\nZoneId=0\n", false)]
    [InlineData("[ZoneTransfer]\nZoneId=33\n", false)]
    [InlineData("[ZoneTransfer]\nZoneId=three\n", false)]
    [InlineData("[ZoneTransfer]\nReferrerUrl=ZoneId=3\n", false)]
    [InlineData("[Other]\nZoneId=3\n", false)]
    [InlineData("ZoneId=3\n", false)]
    [InlineData("", false)]
    public void ParseIsBlocked_is_true_only_for_zone_3_or_4_in_the_zone_transfer_section(string text, bool expected)
    {
        Assert.Equal(expected, FileDetailsReader.ParseIsBlocked(text));
    }

    [Fact]
    public void A_regular_file_has_permissions_and_an_owner_as_stat_reports_them_and_no_blocked_flag_off_windows()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("plain.txt"), "text");
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(dir.File("plain.txt"), (UnixFileMode)0x1A0);
        }

        FileDetails details = FileDetailsReader.Read(EntryOf(dir.Path, "plain.txt"));

        Assert.Equal(OperatingSystem.IsLinux() ? "-rw-r-----" : null, details.Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("plain.txt"), "%A") : null, details.Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("plain.txt"), "%U:%G") : null, details.Owner);
        Assert.Equal(OperatingSystem.IsWindows() ? (bool?)false : null, details.IsBlocked);
    }

    [Fact]
    public void A_folder_shows_its_type_as_d_and_has_no_blocked_flag()
    {
        using var dir = new TempDir();
        Directory.CreateDirectory(dir.File("sub"));
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(dir.File("sub"), (UnixFileMode)0x1E8);
        }

        FileDetails details = FileDetailsReader.Read(EntryOf(dir.Path, "sub"));

        Assert.Equal(OperatingSystem.IsLinux() ? "drwxr-x---" : null, details.Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("sub"), "%A") : null, details.Permissions);
        Assert.Null(details.IsBlocked);
    }

    [Fact]
    public void Set_user_set_group_and_sticky_bits_are_shown_as_s_and_t_or_their_capitals_without_execute()
    {
        using var dir = new TempDir();
        string suid = dir.File("suid");
        string sgidNoExecute = dir.File("sgid");
        string sticky = dir.File("sticky");
        File.WriteAllText(suid, "x");
        File.WriteAllText(sgidNoExecute, "x");
        Directory.CreateDirectory(sticky);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(suid, (UnixFileMode)0x9ED);
            File.SetUnixFileMode(sgidNoExecute, (UnixFileMode)0x5A0);
            File.SetUnixFileMode(sticky, (UnixFileMode)0x3FF);
        }

        FolderEntry stickyEntry = EntryOf(dir.Path, "sticky");
        Assert.Equal(OperatingSystem.IsLinux() ? "-rwsr-xr-x" : null, FileDetailsReader.Read(EntryOf(dir.Path, "suid")).Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? "-rw-r-S---" : null, FileDetailsReader.Read(EntryOf(dir.Path, "sgid")).Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? "drwxrwxrwt" : null, FileDetailsReader.Read(stickyEntry).Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(suid, "%A") : null, FileDetailsReader.Read(EntryOf(dir.Path, "suid")).Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(sticky, "%A") : null, FileDetailsReader.Read(stickyEntry).Permissions);
    }

    [Fact]
    public void A_link_to_a_file_shows_the_target_bits_with_the_link_type_as_ls_does_for_size_and_time()
    {
        if (OperatingSystem.IsWindows())
        {
            // Creating a symbolic link on Windows needs a privilege that the test run may not have.
            return;
        }

        using var dir = new TempDir();
        File.WriteAllText(dir.File("target.txt"), "text");
        File.CreateSymbolicLink(dir.File("link"), "target.txt");
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(dir.File("target.txt"), (UnixFileMode)0x1A0);
        }

        FolderEntry link = EntryOf(dir.Path, "link");
        Assert.True(link.IsReparsePoint);
        FileDetails details = FileDetailsReader.Read(link);

        Assert.Equal(OperatingSystem.IsLinux() ? "lrw-r-----" : null, details.Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? "l" + Stat(dir.File("target.txt"), "%A")[1..] : null, details.Permissions);
    }

    [Fact]
    public void A_broken_link_shows_its_own_bits_because_it_has_no_target()
    {
        if (OperatingSystem.IsWindows())
        {
            // Creating a symbolic link on Windows needs a privilege that the test run may not have.
            return;
        }

        using var dir = new TempDir();
        File.CreateSymbolicLink(dir.File("dangling"), "missing.txt");

        FileDetails details = FileDetailsReader.Read(EntryOf(dir.Path, "dangling"));

        Assert.Equal(OperatingSystem.IsLinux() ? "lrwxrwxrwx" : null, details.Permissions);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("dangling"), "%A") : null, details.Permissions);
    }

    [Fact]
    public void An_entry_that_has_gone_gives_nulls_and_does_not_throw()
    {
        using var dir = new TempDir();
        var gone = new FolderEntry("gone.txt", dir.File("gone.txt"), false, false, null, null);

        FileDetails details = FileDetailsReader.Read(gone);

        Assert.Null(details.Permissions);
        Assert.Null(details.Owner);
        Assert.Null(details.IsBlocked);
    }

    [Fact]
    public void Reads_from_many_threads_at_once_give_the_same_details()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("shared.txt"), "text");
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(dir.File("shared.txt"), (UnixFileMode)0x184);
        }

        FolderEntry entry = EntryOf(dir.Path, "shared.txt");
        FileDetails expected = FileDetailsReader.Read(entry);
        var results = new FileDetails[200];
        Parallel.For(0, results.Length, i => results[i] = FileDetailsReader.Read(entry));

        Assert.All(results, details => Assert.Equal(expected, details));
        Assert.Equal(OperatingSystem.IsLinux() ? "-rw----r--" : null, expected.Permissions);
    }

    [Fact]
    public void The_owner_of_a_file_is_the_stat_names_of_its_user_and_group()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("owned.txt"), "text");

        FileDetails details = FileDetailsReader.Read(EntryOf(dir.Path, "owned.txt"));

        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("owned.txt"), "%U:%G") : null, details.Owner);
        Assert.Equal(OperatingSystem.IsLinux() ? Stat(dir.File("owned.txt"), "%U:%G") : null, FileDetailsReader.Read(EntryOf(dir.Path, "owned.txt")).Owner);
    }

    [Theory]
    [InlineData(0u, 0u, OwnerStanding.Root)]
    [InlineData(0u, 1000u, OwnerStanding.Root)]
    [InlineData(1000u, 1000u, OwnerStanding.Own)]
    [InlineData(1001u, 1000u, OwnerStanding.Other)]
    public void A_user_is_root_by_its_id_first_then_the_current_user_or_another(uint uid, uint effectiveUid, OwnerStanding expected)
    {
        Assert.Equal(expected, FileDetailsReader.UserStandingOf(uid, effectiveUid));
    }

    [Theory]
    [InlineData(0u, 0u, OwnerStanding.Root)]
    [InlineData(0u, 1000u, OwnerStanding.Root)]
    [InlineData(1000u, 1000u, OwnerStanding.Own)]
    [InlineData(27u, 1000u, OwnerStanding.Other)]
    public void With_no_supplementary_groups_only_the_effective_group_is_the_process_s_own(uint gid, uint effectiveGid, OwnerStanding expected)
    {
        Assert.Equal(expected, FileDetailsReader.GroupStandingOf(gid, effectiveGid, []));
    }

    [Fact]
    public void A_supplementary_group_of_the_process_is_its_own_and_root_stays_root_even_in_its_groups()
    {
        uint[] groups = [27, 100];

        Assert.Equal(OwnerStanding.Own, FileDetailsReader.GroupStandingOf(27, 1000, groups));
        Assert.Equal(OwnerStanding.Other, FileDetailsReader.GroupStandingOf(28, 1000, groups));
        Assert.Equal(OwnerStanding.Root, FileDetailsReader.GroupStandingOf(0, 1000, [0]));
        Assert.Equal(OwnerStanding.Root, FileDetailsReader.GroupStandingOf(0, 0, []));
    }

    [Fact]
    public void A_file_the_test_creates_is_owned_by_the_current_user_and_group_unless_the_test_runs_as_root()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("mine.txt"), "text");

        FileDetails details = FileDetailsReader.Read(EntryOf(dir.Path, "mine.txt"));

        OwnerStanding expected = OperatingSystem.IsLinux() && UnixOwnership.IsRoot ? OwnerStanding.Root : OwnerStanding.Own;
        Assert.Equal(OperatingSystem.IsLinux() ? (OwnerStanding?)expected : null, details.UserStanding);
        Assert.Equal(OperatingSystem.IsLinux() ? (OwnerStanding?)expected : null, details.GroupStanding);
    }

    [Fact]
    public void Every_entry_of_a_folder_has_details_on_linux_and_none_elsewhere()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("a.txt"), "a");
        File.WriteAllText(dir.File("b.txt"), "b");
        Directory.CreateDirectory(dir.File("c"));

        FolderEntry[] entries = FolderListing.Read(dir.Path).Entries.ToArray();
        FileDetails[] details = entries.Select(FileDetailsReader.Read).ToArray();

        Assert.Equal(3, details.Length);
        Assert.All(details, d => Assert.Equal(OperatingSystem.IsLinux(), d.Permissions is not null));
        Assert.All(details, d => Assert.Equal(OperatingSystem.IsLinux(), d.Owner is not null));
    }
}
