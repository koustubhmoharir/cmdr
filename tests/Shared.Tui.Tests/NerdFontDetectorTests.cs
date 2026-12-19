namespace Shared.Tui.Tests;

/// <summary>
/// How the app decides whether the terminal's font has the Nerd Font glyphs: the <c>CMDR_NERD_FONT</c> override, the terminals that ship the
/// symbols, and the font of the Windows Terminal profile the window runs in. The environment and the settings files are fakes.
/// </summary>
public sealed class NerdFontDetectorTests
{
    private const string LocalAppData = "C:/Users/me/AppData/Local";
    private const string Stable = "Packages/Microsoft.WindowsTerminal_8wekyb3d8bbwe/LocalState/settings.json";
    private const string Preview = "Packages/Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe/LocalState/settings.json";
    private const string Unpackaged = "Microsoft/Windows Terminal/settings.json";

    private const string ProfileB = "{5a6b7c8d-1111-2222-3333-444455556666}";
    private const string ProfileBBare = "5A6B7C8D-1111-2222-3333-444455556666";

    private static readonly string StablePath = Path.Combine(LocalAppData, Stable);
    private static readonly string PreviewPath = Path.Combine(LocalAppData, Preview);
    private static readonly string UnpackagedPath = Path.Combine(LocalAppData, Unpackaged);

    // The environment with the given variables set; every other variable is unset.
    private static Func<string, string?> Env(params (string Name, string Value)[] variables)
    {
        Dictionary<string, string> map = variables.ToDictionary(v => v.Name, v => v.Value);
        return name => map.TryGetValue(name, out string? value) ? value : null;
    }

    // The files that exist, by path; every other path is missing.
    private static Func<string, string?> Files(params (string Path, string Text)[] files)
    {
        Dictionary<string, string> map = files.ToDictionary(f => Key(f.Path), f => f.Text);
        return path => map.TryGetValue(Key(path), out string? text) ? text : null;
    }

    // The fake disk keys its paths with '/'. The product builds paths with Path.Combine, which uses '\\' on Windows, so every path is
    // normalised before it is used as a key or compared. A lookup then finds the file whatever separator the product used.
    private static string Key(string path) => path.Replace('\\', '/');

    private static bool Decide(Func<string, string?> env, Func<string, string?>? files = null) =>
        NerdFontDetector.DetectWith(env, files ?? (_ => null), _ => [], _ => null);

    // A fake disk for the Windows drive mount: each file has its text and last write time, and a folder lists the folders directly under it.
    private static bool DecideOnDisk(Func<string, string?> env, params (string Path, string Text, DateTime Modified)[] files)
    {
        Dictionary<string, (string Text, DateTime Modified)> disk = files.ToDictionary(f => Key(f.Path), f => (f.Text, f.Modified));
        return NerdFontDetector.DetectWith(
            env,
            path => disk.TryGetValue(Key(path), out (string Text, DateTime Modified) file) ? file.Text : null,
            folder => SubfoldersOf(Key(folder), disk.Keys),
            path => disk.TryGetValue(Key(path), out (string Text, DateTime Modified) file) ? file.Modified : null);
    }

    private static IEnumerable<string> SubfoldersOf(string folder, IEnumerable<string> paths)
    {
        string prefix = folder.TrimEnd('/') + "/";
        return paths
            .Where(path => path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(path => path[prefix.Length..].Split('/'))
            .Where(rest => rest.Length > 1)
            .Select(rest => prefix + rest[0])
            .Distinct();
    }

    // The Windows Terminal environment of a WSL session (WSL_DISTRO_NAME set, no LOCALAPPDATA) with the given variables.
    private static Func<string, string?> WslTerminal(params (string Name, string Value)[] variables) =>
        Env([("WT_SESSION", "session"), ("WSL_DISTRO_NAME", "Ubuntu"), .. variables]);

    private const string WslProfile = "{f719e0aa-23c4-5d80-8767-9c64b5f1e1e1}";
    private const string MountUsers = "/mnt/c/Users";
    private const string Kernel = "Linux version 5.15.167.4-microsoft-standard-WSL2 (root@1d5b0c) #1 SMP";

    // The settings file of a Windows user, at the given path relative to its local app data folder.
    private static string UserFile(string user, string relative) => Path.Combine(MountUsers, user, "AppData", "Local", relative);

    // A settings file whose profile with the given guid has the given font face.
    private static string SettingsWithProfile(string profile, string face) => $$"""
        {
          "defaultProfile": "{{profile}}",
          "profiles": {
            "list": [ { "guid": "{{profile}}", "font": { "face": "{{face}}" } } ]
          }
        }
        """;

    private static readonly DateTime Early = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Late = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    // The Windows Terminal environment for a window with the given variables, with the local app data folder set.
    private static Func<string, string?> WindowsTerminal(params (string Name, string Value)[] variables) =>
        Env([("WT_SESSION", "session"), ("LOCALAPPDATA", LocalAppData), .. variables]);

    // A settings file whose window's profile has the given font face (as the defaultProfile's font.face).
    private static string SettingsWithFace(string face) => $$"""
        {
          "defaultProfile": "{{ProfileB}}",
          "profiles": {
            "defaults": { "font": { "face": "Fira Code" } },
            "list": [
              { "guid": "{{ProfileB}}", "name": "Main", "font": { "face": "{{face}}" } }
            ]
          }
        }
        """;

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("yes")]
    [InlineData("on")]
    [InlineData(" TRUE ")]
    [InlineData("On")]
    public void CMDR_NERD_FONT_set_to_a_true_word_turns_the_icons_on(string value)
    {
        Assert.True(Decide(Env(("CMDR_NERD_FONT", value))));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("no")]
    [InlineData("off")]
    [InlineData(" NO ")]
    public void CMDR_NERD_FONT_set_to_a_false_word_turns_the_icons_off_even_in_a_terminal_that_ships_the_symbols(string value)
    {
        Assert.False(Decide(Env(("CMDR_NERD_FONT", value), ("TERM_PROGRAM", "WezTerm"))));
    }

    [Fact]
    public void CMDR_NERD_FONT_set_to_another_value_is_ignored()
    {
        Assert.False(Decide(Env(("CMDR_NERD_FONT", "maybe"))));
        Assert.True(Decide(Env(("CMDR_NERD_FONT", "maybe"), ("TERM_PROGRAM", "WezTerm"))));
    }

    [Fact]
    public void CMDR_NERD_FONT_set_to_empty_is_ignored()
    {
        Assert.True(Decide(Env(("CMDR_NERD_FONT", ""), ("KITTY_WINDOW_ID", "1"))));
    }

    [Theory]
    [InlineData("WezTerm")]
    [InlineData("wezterm")]
    [InlineData("ghostty")]
    [InlineData("GHOSTTY")]
    public void A_terminal_program_that_ships_the_symbols_counts_as_having_them(string program)
    {
        Assert.True(Decide(Env(("TERM_PROGRAM", program))));
    }

    [Theory]
    [InlineData("xterm-kitty")]
    [InlineData("xterm-ghostty")]
    public void A_TERM_that_names_kitty_or_ghostty_counts_as_having_the_symbols(string term)
    {
        Assert.True(Decide(Env(("TERM", term))));
    }

    [Fact]
    public void KITTY_WINDOW_ID_set_counts_as_having_the_symbols()
    {
        Assert.True(Decide(Env(("KITTY_WINDOW_ID", "7"))));
    }

    [Fact]
    public void An_empty_KITTY_WINDOW_ID_does_not_count()
    {
        Assert.False(Decide(Env(("KITTY_WINDOW_ID", ""))));
    }

    [Fact]
    public void A_plain_terminal_without_any_of_these_is_not_a_nerd_font()
    {
        Assert.False(Decide(Env(("TERM", "xterm-256color"), ("TERM_PROGRAM", "Apple_Terminal"))));
    }

    [Fact]
    public void Windows_Terminal_with_a_Nerd_Font_profile_by_WT_PROFILE_ID_is_true()
    {
        string json = SettingsWithFace("CaskaydiaCove NF");

        Assert.True(Decide(WindowsTerminal(("WT_PROFILE_ID", ProfileB)), Files((StablePath, json))));
    }

    [Fact]
    public void WT_PROFILE_ID_is_matched_without_braces_and_regardless_of_case()
    {
        string json = SettingsWithFace("JetBrainsMono NFM");

        Assert.True(Decide(WindowsTerminal(("WT_PROFILE_ID", ProfileBBare.ToLowerInvariant())), Files((StablePath, json))));
    }

    [Fact]
    public void Without_WT_PROFILE_ID_the_default_profile_is_used()
    {
        string json = SettingsWithFace("Cascadia Code NF");

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void A_font_on_the_profile_overrides_the_defaults_font()
    {
        string json = """
            {
              "defaultProfile": "{5a6b7c8d-1111-2222-3333-444455556666}",
              "profiles": {
                "defaults": { "font": { "face": "CaskaydiaCove NF" } },
                "list": [ { "guid": "{5a6b7c8d-1111-2222-3333-444455556666}", "font": { "face": "Fira Code" } } ]
              }
            }
            """;

        Assert.False(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void A_legacy_fontFace_on_the_profile_is_used()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": {
                "list": [ { "guid": "{{ProfileB}}", "fontFace": "Hack Nerd Font Mono" } ]
              }
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void The_defaults_font_face_is_used_when_the_profile_has_no_font()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": {
                "defaults": { "font": { "face": "Symbols NFP" } },
                "list": [ { "guid": "{{ProfileB}}", "name": "Main" } ]
              }
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void The_defaults_fontFace_is_used_when_neither_the_profile_nor_defaults_font_has_a_face()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": {
                "defaults": { "fontFace": "Iosevka NF" },
                "list": [ { "guid": "{{ProfileB}}" } ]
              }
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void The_default_profile_of_the_settings_is_used_when_WT_PROFILE_ID_is_not_set()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": {
                "list": [
                  { "guid": "{11111111-0000-0000-0000-000000000000}", "font": { "face": "Fira Code" } },
                  { "guid": "{{ProfileB}}", "font": { "face": "Hack NF" } }
                ]
              }
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void Legacy_settings_with_profiles_as_an_array_are_read()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": [
                { "guid": "{{ProfileB}}", "fontFace": "Cascadia Code NF" }
              ]
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void A_window_with_no_font_set_uses_Cascadia_Mono_which_is_not_a_nerd_font()
    {
        string json = $$"""
            {
              "defaultProfile": "{{ProfileB}}",
              "profiles": { "list": [ { "guid": "{{ProfileB}}", "name": "Main" } ] }
            }
            """;

        Assert.False(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void Settings_with_comments_and_trailing_commas_are_read()
    {
        string json = """
            {
              // the Windows Terminal settings file allows comments
              "defaultProfile": "{5a6b7c8d-1111-2222-3333-444455556666}",
              "profiles": {
                "list": [
                  {
                    /* the profile in the window */
                    "guid": "{5a6b7c8d-1111-2222-3333-444455556666}",
                    "font": { "face": "CaskaydiaCove NF", },
                  },
                ],
              },
            }
            """;

        Assert.True(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void The_Preview_settings_are_read_when_the_stable_settings_are_missing()
    {
        string json = SettingsWithFace("Cascadia Code NF");

        Assert.True(Decide(WindowsTerminal(), Files((PreviewPath, json))));
    }

    [Fact]
    public void The_unpackaged_settings_are_read_when_the_packaged_ones_are_missing()
    {
        string json = SettingsWithFace("Cascadia Code NF");

        Assert.True(Decide(WindowsTerminal(), Files((UnpackagedPath, json))));
    }

    [Fact]
    public void The_first_settings_file_that_exists_is_the_one_read()
    {
        string plain = SettingsWithFace("Cascadia Code");
        string nerd = SettingsWithFace("Cascadia Code NF");

        Assert.False(Decide(WindowsTerminal(), Files((StablePath, plain), (PreviewPath, nerd), (UnpackagedPath, nerd))));
    }

    [Fact]
    public void Broken_settings_are_not_a_nerd_font()
    {
        string json = """{ "defaultProfile": "{5a6b7c8d-1111-2222-3333-444455556666}", "profiles": [ """;

        Assert.False(Decide(WindowsTerminal(), Files((StablePath, json))));
    }

    [Fact]
    public void Settings_that_are_not_an_object_are_not_a_nerd_font()
    {
        Assert.False(Decide(WindowsTerminal(), Files((StablePath, "[\"CaskaydiaCove NF\"]"))));
    }

    [Fact]
    public void Without_LOCALAPPDATA_the_settings_are_not_read()
    {
        string json = SettingsWithFace("Cascadia Code NF");

        Assert.False(Decide(Env(("WT_SESSION", "session")), Files((StablePath, json))));
    }

    [Fact]
    public void Without_WT_SESSION_the_settings_are_not_read()
    {
        string json = SettingsWithFace("Cascadia Code NF");

        Assert.False(Decide(Env(("LOCALAPPDATA", LocalAppData)), Files((StablePath, json))));
    }

    [Theory]
    [InlineData("CaskaydiaCove NF", true)]
    [InlineData("JetBrainsMono NFM", true)]
    [InlineData("Symbols NFP", true)]
    [InlineData("Cascadia Code NF", true)]
    [InlineData("Hack Nerd Font Mono", true)]
    [InlineData("Hack nerd font", true)]
    [InlineData("Fira Code, Symbols NFP", true)]
    [InlineData("Fira-Code NF", true)]
    [InlineData("Fira Code", false)]
    [InlineData("INFO Mono", false)]
    [InlineData("NFX Mono", false)]
    [InlineData("Cascadia Code nf", false)]
    [InlineData("Cascadia Code", false)]
    [InlineData("Consolas", false)]
    public void A_face_is_a_nerd_font_when_it_names_one(string face, bool expected)
    {
        Assert.Equal(expected, NerdFontDetector.IsNerdFontFace(face));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_missing_or_blank_face_is_not_a_nerd_font(string? face)
    {
        Assert.False(NerdFontDetector.IsNerdFontFace(face));
    }

    [Theory]
    [InlineData("CaskaydiaCove NF", true)]
    [InlineData("Cascadia Mono", false)]
    public void In_WSL_the_settings_come_through_the_drive_mount_when_LOCALAPPDATA_is_not_set(string face, bool expected)
    {
        string json = SettingsWithProfile(WslProfile, face);

        Assert.Equal(expected, DecideOnDisk(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            (UserFile("me", Stable), json, Late)));
    }

    [Fact]
    public void WSL_is_detected_from_the_kernel_version_when_WSL_DISTRO_NAME_is_not_set()
    {
        string json = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");

        Assert.True(DecideOnDisk(
            Env([("WT_SESSION", "session"), ("WT_PROFILE_ID", WslProfile)]),
            ("/proc/version", Kernel, Early),
            (UserFile("me", Stable), json, Late)));
    }

    [Fact]
    public void Outside_WSL_the_drive_mount_is_not_searched()
    {
        string json = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");

        Assert.False(DecideOnDisk(
            Env([("WT_SESSION", "session"), ("WT_PROFILE_ID", WslProfile)]),
            ("/proc/version", "Linux version 6.8.0-generic (buildd@lcy02)", Early),
            (UserFile("me", Stable), json, Late)));
    }

    [Fact]
    public void The_wsl_conf_automount_root_replaces_the_default_mount_root()
    {
        string json = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");
        const string wslConf = """
            # the mount settings
            ; another comment
            [boot]
            root = /nowhere/

            [Automount]
            enabled = true
            root = "/win/"
            options = "metadata"
            """;

        Assert.True(DecideOnDisk(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            ("/etc/wsl.conf", wslConf, Early),
            (Path.Combine("/win/c/Users/me/AppData/Local", Stable), json, Late),
            (UserFile("me", Stable), plain, Late)));
    }

    [Fact]
    public void A_root_key_outside_the_automount_section_is_ignored()
    {
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");
        string json = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        const string wslConf = """
            [boot]
            root = /win/
            """;

        Assert.False(DecideOnDisk(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            ("/etc/wsl.conf", wslConf, Early),
            (Path.Combine("/win/c/Users/me/AppData/Local", Stable), json, Late),
            (UserFile("me", Stable), plain, Late)));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void With_two_users_the_newer_settings_file_decides_in_either_order(bool aliceNewer, bool aliceFirst)
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");
        var alice = (UserFile("alice", Stable), nerd, aliceNewer ? Late : Early);
        var bob = (UserFile("bob", Stable), plain, aliceNewer ? Early : Late);

        Assert.Equal(aliceNewer, aliceFirst
            ? DecideOnDisk(WslTerminal(("WT_PROFILE_ID", WslProfile)), alice, bob)
            : DecideOnDisk(WslTerminal(("WT_PROFILE_ID", WslProfile)), bob, alice));
    }

    [Theory]
    [InlineData("Public")]
    [InlineData("public")]
    [InlineData("Default")]
    [InlineData("Default User")]
    [InlineData("All Users")]
    public void The_well_known_non_user_folders_are_skipped(string folder)
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");

        Assert.False(DecideOnDisk(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            (Path.Combine(MountUsers, folder, "AppData", "Local", Stable), nerd, Late),
            (UserFile("me", Stable), plain, Early)));
    }

    [Fact]
    public void A_LOCALAPPDATA_settings_file_is_used_and_the_drive_mount_is_not_searched()
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");

        Assert.False(DecideOnDisk(
            WslTerminal(("LOCALAPPDATA", LocalAppData), ("WT_PROFILE_ID", WslProfile)),
            (StablePath, plain, Early),
            (UserFile("me", Stable), nerd, Late)));
    }

    [Fact]
    public void A_LOCALAPPDATA_settings_file_that_is_a_nerd_font_is_used_over_the_drive_mount()
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");
        string plain = SettingsWithProfile(WslProfile, "Cascadia Mono");

        Assert.True(DecideOnDisk(
            WslTerminal(("LOCALAPPDATA", LocalAppData), ("WT_PROFILE_ID", WslProfile)),
            (StablePath, nerd, Early),
            (UserFile("me", Stable), plain, Late)));
    }

    [Fact]
    public void With_LOCALAPPDATA_set_but_no_file_in_it_in_WSL_the_drive_mount_is_searched()
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");

        Assert.True(DecideOnDisk(
            WslTerminal(("LOCALAPPDATA", LocalAppData), ("WT_PROFILE_ID", WslProfile)),
            (UserFile("me", Stable), nerd, Late)));
    }

    [Theory]
    [InlineData(Preview)]
    [InlineData(Unpackaged)]
    public void The_Preview_and_unpackaged_settings_are_read_through_the_drive_mount(string relative)
    {
        string nerd = SettingsWithProfile(WslProfile, "CaskaydiaCove NF");

        Assert.True(DecideOnDisk(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            (UserFile("me", relative), nerd, Late)));
    }

    [Fact]
    public void A_folder_listing_that_throws_is_not_a_nerd_font_and_does_not_throw()
    {
        Assert.False(NerdFontDetector.DetectWith(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            _ => null,
            _ => throw new IOException("the Users folder cannot be listed"),
            _ => null));
    }

    [Fact]
    public void A_folder_listing_with_no_users_is_not_a_nerd_font_and_does_not_throw()
    {
        Assert.False(NerdFontDetector.DetectWith(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            _ => null,
            _ => [],
            _ => null));
    }

    [Fact]
    public void A_write_time_that_throws_is_not_a_nerd_font_and_does_not_throw()
    {
        Assert.False(NerdFontDetector.DetectWith(
            WslTerminal(("WT_PROFILE_ID", WslProfile)),
            _ => null,
            _ => [MountUsers + "/me"],
            _ => throw new UnauthorizedAccessException("denied")));
    }
}
