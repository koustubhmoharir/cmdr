using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Tui;
using Shared.Tui.TestSupport;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The connections dialog, the connecting window and the add and edit dialog, played with the fake driver and a fake tester: each key, Enter and
/// Ctrl+T with their results, the Del confirmation, Ctrl+; and F2 saving to a temporary file, the plain-text confirmation, Test inside the edit
/// dialog, cancel, a result that comes after the window closed, and the check that no secret is drawn.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ConnectionsDialogTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    /// <summary>The file the tests start from: alpha has a plain-text password and two queries; beta has a secret reference and no queries.</summary>
    private const string Initial = """
        {
          "secrets": { "aws": { "region": "ap-south-1" } },
          "connections": {
            "alpha": { "provider": "Npgsql", "connectionString": "Host=postgres;Database=alpha;Password=S3cr3t-Value;", "queries": { "all": { "sql": "select 1" }, "one": { "sql": "select 2" } } },
            "beta": { "provider": "Microsoft.Data.SqlClient", "connectionString": "Server=sql;Database=beta;Password=${aws-secret:dev/db#password}" }
          }
        }
        """;

    /// <summary>A file with one SQL Server connection that gives a login and no password, so that opening it asks for the password.</summary>
    private const string NeedsPassword = """
        { "connections": { "gamma": { "provider": "Microsoft.Data.SqlClient", "connectionString": "Server=sql;Database=g;User ID=sa" } } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", "dialogs-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly FakeConnectionTester _tester = new();
    private bool _disposed;

    public ConnectionsDialogTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, Initial);

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
    }

    [Fact]
    public void The_dialog_lists_the_connections_in_file_order_with_the_hints_row_and_an_empty_status()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                // The ANSI driver can adopt the host's dimensions when its loop starts.
                _app.Driver!.SetScreenSize(Width, Height);
                TerminalScreen screen = ScreenReader.Read(_app, Width, Height);
                string rows = string.Join("\n", Enumerable.Range(0, Height).Select(screen.Text));
                Assert.Contains("⚠ alpha  PostgreSQL  Host=postgres;Database=alpha;Password=********;", rows, StringComparison.Ordinal);
                Assert.Contains("  beta   SQL Server  Server=sql;Database=beta", rows, StringComparison.Ordinal);
                Assert.True(screen.RowOf("⚠ alpha") < screen.RowOf("beta   SQL Server"));
                Assert.Contains(ConnectionsDialog.HintsText, rows, StringComparison.Ordinal);
                int y = screen.RowOf(ConnectionsDialog.HintsText);
                int x = screen.Text(y).IndexOf("Enter Open", StringComparison.Ordinal);
                Assert.NotEqual(screen.Cells[y][x].Attribute.Foreground, screen.Cells[y][x + 6].Attribute.Foreground);
                Assert.Equal(string.Empty, d.Status);
                Press(Key.Esc);
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Esc_closes_the_dialog_with_no_connection()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(_app, dialog, PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));

        Assert.Null(dialog.Result);
        Assert.Equal(0, _tester.Started);
    }

    [Fact]
    public void Enter_on_a_connection_whose_test_succeeds_closes_the_dialog_with_its_spec()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
            PlayerStep.On<ConnectingDialog>(
                connecting =>
                {
                    Assert.Equal("Connecting to alpha…", connecting.ShownText);
                    _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "sk", TimeSpan.FromMilliseconds(423)));
                },
                () => _tester.Started > 0));

        Assert.Equal("alpha", dialog.Result?.Name);
        Assert.Equal("alpha", _tester.LastSpec.Name);
    }

    [Fact]
    public void Enter_on_a_connection_whose_test_fails_shows_the_error_and_the_dialog_stays_open()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
            PlayerStep.On<ConnectingDialog>(_ => _tester.Fail("connection 'alpha': login failed for user 'dev'"), () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("connection 'alpha': login failed for user 'dev'", d.Status);
                Press(Key.Esc);
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Ctrl_T_shows_the_server_version_data_source_database_and_the_time_in_the_status_row()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "sk", TimeSpan.FromMilliseconds(423))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Connected to postgres/sk: 16.2 (0.42 s)", d.Status);
                Press(Key.Esc);
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Ctrl_T_with_an_error_shows_the_message_in_the_status_row()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<ConnectingDialog>(_ => _tester.Fail("connection 'alpha': the server refused the connection"), () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("connection 'alpha': the server refused the connection", d.Status);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Esc_in_the_connecting_window_cancels_the_attempt_and_the_fake_sees_the_cancel()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<ConnectingDialog>(
                _ => Press(Key.Esc),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.True(_tester.CancelSeen);
                Assert.Equal("Cancelled.", d.Status);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void A_result_that_comes_after_the_connecting_window_closed_is_dropped()
    {
        _tester.IgnoreCancel = true;
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),

            // The window closes without its attempt ending; the attempt ignores the cancel and succeeds later.
            PlayerStep.On<ConnectingDialog>(connecting => _app.RequestStop(connecting), () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Cancelled.", d.Status);
                _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "sk", TimeSpan.FromMilliseconds(1)));
            }),

            // The late result has been queued to the loop by now; it must not change the status.
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Cancelled.", d.Status);
                Press(Key.Esc);
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Del_asks_with_the_number_of_saved_queries_and_Remove_removes_the_connection_and_selects_the_next_row()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Delete)),
            PlayerStep.Titled("Remove connection", message =>
            {
                Assert.Equal("Remove connection 'alpha'? Its 2 saved queries are removed too.", message.Text);
                Assert.Equal("Remove", DefaultButton(message));
                Choose(message, "Remove");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Single(d.Config.Connections);
                Assert.Equal("beta", d.Config.Connections[0].Name);
                Assert.Equal(0, d.Selection);
                string text = File.ReadAllText(_path);
                Assert.DoesNotContain("alpha", text, StringComparison.Ordinal);
                Assert.Contains("\n    \"beta\": { \"provider\": \"Microsoft.Data.SqlClient\", \"connectionString\": \"Server=sql;Database=beta;Password=${aws-secret:dev/db#password}\" }\n", text, StringComparison.Ordinal);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Del_on_a_connection_with_one_saved_query_says_query_in_the_singular()
    {
        File.WriteAllText(
            _path,
            """
            {
              "connections": {
                "alpha": { "provider": "Npgsql", "connectionString": "Host=postgres;Database=alpha", "queries": { "all": { "sql": "select 1" } } },
                "beta": { "provider": "Microsoft.Data.SqlClient", "connectionString": "Server=sql;Database=beta" }
              }
            }
            """);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Delete)),
            PlayerStep.Titled("Remove connection", message =>
            {
                Assert.Equal("Remove connection 'alpha'? Its 1 saved query is removed too.", message.Text);
                Choose(message, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(2, d.Config.Connections.Count);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Del_with_Cancel_keeps_the_connection_and_the_file()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Delete)),
            PlayerStep.Titled("Remove connection", message => Choose(message, "Cancel")),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(2, d.Config.Connections.Count);
                Press(Key.Esc);
            }));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_semicolon_or_Ctrl_N_adds_a_connection_to_the_file_and_selects_it_and_the_untouched_text_stays(bool control)
    {
        using ConnectionsDialog dialog = Open(Config());
        string alphaLine = "    \"alpha\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=postgres;Database=alpha;Password=S3cr3t-Value;\", \"queries\": { \"all\": { \"sql\": \"select 1\" }, \"one\": { \"sql\": \"select 2\" } } },\n";

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(control ? Key.N.WithCtrl : InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ProviderChoice.Choose(1);
                edit.ConnectionField.Text = "Host=gamma;Database=g";
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(3, d.Config.Connections.Count);
                Assert.Equal(2, d.Selection);
                string text = File.ReadAllText(_path);
                Assert.Contains("\"gamma\": {", text, StringComparison.Ordinal);
                Assert.Contains("\"connectionString\": \"Host=gamma;Database=g\"", text, StringComparison.Ordinal);
                Assert.Contains(alphaLine, text, StringComparison.Ordinal);
                Assert.Equal("Npgsql", DbxConfigFile.Load(_path).Find("gamma")!.Provider);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Outside_click_closes_provider_list_without_closing_dialog_or_changing_provider()
    {
        using ConnectionsDialog dialog = Open(Config());
        DialogPlayer.Run(_app, dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.ProviderChoice.SetFocus();
                Press(Key.CursorDown);
                Assert.True(edit.ProviderChoice.Picker!.IsOpen);
                var point = new System.Drawing.Point(edit.FrameToScreen().Left, edit.FrameToScreen().Top);
                foreach (var flag in new[] { MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonReleased, MouseFlags.LeftButtonClicked })
                {
                    var mouse = new Mouse { Flags = flag, ScreenPosition = point };
                    _app.Mouse.RaiseMouseEvent(mouse);
                    Assert.True(mouse.Handled);
                }
                Assert.False(edit.ProviderChoice.Picker.IsOpen);
                Assert.Equal(0, edit.ProviderChoice.Index);
                Assert.Same(edit, _app.TopRunnableView);
                Choose(edit, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Down_on_the_provider_opens_the_list_of_providers_with_the_current_one_highlighted_and_Esc_closes_only_the_list()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.ProviderChoice.SetFocus();
                Press(Key.CursorDown);
                Assert.True(edit.ProviderChoice.Picker!.IsOpen);
                Assert.Equal(KnownProviders.All.Select(provider => provider.DisplayName), edit.ProviderChoice.Picker.Shown);
                Assert.Equal(KnownProviders.All[0].DisplayName, edit.ProviderChoice.Picker.Highlighted);

                // The first Esc closes the list and leaves the dialog open; the list is closed, so the dialog is still shown to press Cancel.
                Press(Key.Esc);
                Assert.False(edit.ProviderChoice.Picker.IsOpen);
                Assert.Equal(0, edit.ProviderChoice.Index);
                Choose(edit, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void Down_Down_Enter_on_the_provider_picks_the_second_provider_without_saving_and_the_dialog_stays_open()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.ProviderChoice.SetFocus();
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);

                Assert.False(edit.ProviderChoice.Picker!.IsOpen);
                Assert.Equal(1, edit.ProviderChoice.Index);
                Assert.Equal(KnownProviders.All[1].DisplayName, edit.ProviderChoice.Label);
                Assert.Equal(before, File.ReadAllText(_path));
                Choose(edit, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void Esc_with_the_provider_list_open_closes_only_the_list_and_a_second_Esc_cancels()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.ProviderChoice.SetFocus();
                Press(Key.CursorDown);
                Assert.True(edit.ProviderChoice.Picker!.IsOpen);

                Press(Key.Esc);

                // The dialog is still open here: the step goes on to check it, then the second Esc cancels it.
                Assert.False(edit.ProviderChoice.Picker.IsOpen);
                Assert.Equal(0, edit.ProviderChoice.Index);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(2, d.Config.Connections.Count);
                Press(Key.Esc);
            }));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F2_or_Ctrl_R_edits_the_selected_connection_with_its_string_masked_and_a_rename_is_saved(bool control)
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(control ? Key.R.WithCtrl : Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("alpha", edit.NameField.Text);
                Assert.Equal("Host=postgres;Database=alpha;Password=********;", edit.ConnectionField.Text);
                Assert.Equal(1, edit.ProviderChoice.Index);
                edit.NameField.Text = "alpha-dev";
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("alpha-dev", d.Config.Connections[0].Name);
                Assert.Equal(0, d.Selection);
                string text = File.ReadAllText(_path);
                Assert.Contains("\"alpha-dev\": {", text, StringComparison.Ordinal);
                Assert.Contains("\"connectionString\": \"Host=postgres;Database=alpha;Password=S3cr3t-Value;\"", text, StringComparison.Ordinal);
                Assert.Contains("\"queries\": { \"all\": { \"sql\": \"select 1\" }, \"one\": { \"sql\": \"select 2\" } }", text, StringComparison.Ordinal);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Test_in_the_edit_dialog_runs_the_typed_connection_without_saving_and_shows_the_result()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ProviderChoice.Choose(1);
                edit.ConnectionField.Text = "Host=gamma;Database=g";
                edit.PasswordField.Text = "pw";
                Choose(edit, "^T Test");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("Connected to postgres/g: 16.2 (0.25 s)", edit.Message);
                Assert.Equal("Host=gamma;Database=g", _tester.LastSpec.ConnectionString);
                Assert.Equal("pw", _tester.LastSpec.Password?.Value);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(2, d.Config.Connections.Count);
                Press(Key.Esc);
            }));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void A_plain_text_password_asks_before_saving_with_Save_as_the_default()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g";
                edit.PasswordField.Text = "Typed-9";
                edit.SavePasswordBox.Value = CheckState.Checked;
                Choose(edit, "OK");
            }),
            PlayerStep.Titled("Plain-text password", message =>
            {
                Assert.Equal($"The password will be saved as plain text in {Path.GetFullPath(_path)}. Save it?", message.Text);
                Assert.Equal("Save", DefaultButton(message));
                Choose(message, "Save");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(3, d.Config.Connections.Count);
                Assert.Contains("Server=sql;Database=g;Password=Typed-9", File.ReadAllText(_path), StringComparison.Ordinal);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Cancelling_the_plain_text_question_returns_to_the_edit_dialog_and_saves_nothing()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g";
                edit.PasswordField.Text = "Typed-9";
                edit.SavePasswordBox.Value = CheckState.Checked;
                Choose(edit, "OK");
            }),
            PlayerStep.Titled("Plain-text password", message => Choose(message, "Cancel")),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal(string.Empty, edit.Message);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void An_invalid_connection_string_keeps_the_edit_dialog_open_with_its_message()
    {
        string before = File.ReadAllText(_path);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "   ";
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("The connection string is empty.", edit.Message);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));

        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void The_secret_is_drawn_on_no_screen_while_the_connections_and_the_edit_dialogs_are_open()
    {
        const string secret = "S3cr3t-Value";
        const string typed = "Typed-Pass-42";
        using ConnectionsDialog dialog = Open(Config());
        var screens = new List<string>();

        void Capture() => screens.Add(ScreenReader.AllText(ScreenReader.Read(_app, Width, Height)));

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ =>
            {
                Capture();
                Press(Key.F2);
            }),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Capture();
                edit.PasswordField.Text = typed;
                Capture();
                edit.ModeChoice.Value = 1;
                Capture();
                edit.ModeChoice.Value = 0;
                edit.PasswordField.Text = typed;
                Capture();
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ =>
            {
                Capture();
                Press(Key.Esc);
            }));

        // Six screens: the list, the edit dialog before and after the typing, after each kind change, and the list again.
        Assert.Equal(6, screens.Count);
        foreach (string screen in screens)
        {
            Assert.DoesNotContain(secret, screen, StringComparison.Ordinal);
            Assert.DoesNotContain(typed, screen, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_edit_dialog_shows_its_three_buttons_and_the_password_explanation_at_80_by_24()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                TerminalScreen screen = ScreenReader.Read(_app, Width, Height);
                string rows = string.Join("\n", Enumerable.Range(0, Height).Select(screen.Text));
                Assert.Contains("Save password", rows, StringComparison.Ordinal);
                // The explanation wraps under the field, so its two halves are on two rows.
                Assert.Contains("Not saved: dbx asks for the password when the", rows, StringComparison.Ordinal);
                Assert.Contains("connection opens.", rows, StringComparison.Ordinal);
                Assert.Contains("Test", rows, StringComparison.Ordinal);
                Assert.Contains("Cancel", rows, StringComparison.Ordinal);
                Assert.Contains("OK", rows, StringComparison.Ordinal);

                // A message is drawn on its own rows under the explanation, with the buttons still shown.
                edit.ConnectionField.Text = "   ";
                Choose(edit, "OK");
                TerminalScreen after = ScreenReader.Read(_app, Width, Height);
                rows = string.Join("\n", Enumerable.Range(0, Height).Select(after.Text));                Assert.Contains("The connection string is empty.", rows, StringComparison.Ordinal);
                Assert.Contains("Cancel", rows, StringComparison.Ordinal);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Underscores_are_drawn_literally_in_the_status_row_the_connecting_window_and_the_message_line()
    {
        using ConnectionsDialog dialog = Open(Config());
        string ScreenText() => ScreenReader.AllText(ScreenReader.Read(_app, Width, Height));

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("PostgreSQL a__b", "tcp://postgres:5432", "dbx_tests", TimeSpan.FromMilliseconds(423))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Contains("Connected to tcp://postgres:5432/dbx_tests: PostgreSQL a__b (0.42 s)", ScreenText(), StringComparison.Ordinal);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "dbx_tests";
                edit.ConnectionField.Text = "Host=h;Database=a__b";
                Choose(edit, "^T Test");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ =>
                {
                    Assert.Contains("Connecting to dbx_tests…", ScreenText(), StringComparison.Ordinal);
                    _tester.Succeed(new ConnectionTestResult("x", "h", "a__b", TimeSpan.FromMilliseconds(100)));
                },
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("Connected to h/a__b: x (0.10 s)", edit.Message);
                Assert.Contains("Connected to h/a__b: x (0.10 s)", ScreenText(), StringComparison.Ordinal);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void A_status_longer_than_the_row_is_cut_with_an_ellipsis_and_the_whole_text_is_kept()
    {
        using ConnectionsDialog dialog = Open(Config());
        const string version = "PostgreSQL 16.2 on x86_64-pc-linux-gnu, compiled by gcc, 64-bit and then some more words";

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult(version, "postgres", "sk", TimeSpan.FromMilliseconds(423))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                string row = Enumerable.Range(0, Height).Select(ScreenReader.Read(_app, Width, Height).Text).First(text => text.Contains("Connected to"));
                Assert.Contains("…", row, StringComparison.Ordinal);
                Assert.DoesNotContain("then some more words", row, StringComparison.Ordinal);
                Assert.Equal($"Connected to postgres/sk: {version} (0.42 s)", d.Status);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void From_Name_four_Tabs_reach_the_password_field_and_typed_letters_go_into_it_and_trigger_no_button()
    {
        const string typed = "typedpass";
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.True(edit.NameField.HasFocus);
                for (int i = 0; i < 4; i++)
                {
                    Press(Key.Tab);
                }

                Assert.True(edit.PasswordField.HasFocus);
                foreach (char letter in typed)
                {
                    Press(new Key(letter));
                }

                Assert.Equal(typed, edit.PasswordField.Text);
                Assert.Equal(0, edit.ModeChoice.Value);
                Assert.DoesNotContain(typed, ScreenReader.AllText(ScreenReader.Read(_app, Width, Height)), StringComparison.Ordinal);
                Assert.Equal(0, _tester.Started);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void The_connections_dialog_is_sized_from_the_screen_when_the_screen_is_resized()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ =>
            {
                _app.Driver!.SetScreenSize(50, 14);
                TerminalScreen screen = ScreenReader.Read(_app, 50, 14);
                string rows = string.Join("\n", Enumerable.Range(0, 14).Select(screen.Text));
                Assert.Contains("Enter Open  F2/^R Edit", rows, StringComparison.Ordinal);
                Assert.Contains("⚠ alpha", rows, StringComparison.Ordinal);
                Press(Key.Esc);
            }));

        _app.Driver!.SetScreenSize(Width, Height);
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_and_wraps()
    {
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);
        View[] stops =
        [
            edit.NameField,
            edit.ProviderChoice,
            edit.ConnectionField,
            edit.ModeChoice,
            edit.PasswordField,
            edit.SavePasswordBox,
            .. edit.Buttons,
        ];

        TabOrder.Run(_app, edit, stops);
    }

    [Fact]
    public void A_password_pasted_into_the_connection_string_moves_to_the_password_field_and_is_not_drawn()
    {
        const string password = "Pasted-1";
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                Paste(d, "Server=sql;Database=g;Password=" + password);
                Assert.Equal("Server=sql;Database=g", d.ConnectionField.Text);
                Assert.Equal(0, d.ModeChoice.Value);
                Assert.Equal(password, d.PasswordField.Text);
                Assert.Equal(string.Empty, d.Message);
                Assert.DoesNotContain(password, ScreenReader.AllText(ScreenReader.Read(_app, Width, Height)), StringComparison.Ordinal);
                Press(Key.Esc);
            }));

        Assert.Null(edit.Result);
    }

    [Fact]
    public void A_secret_reference_pasted_into_the_connection_string_moves_to_the_reference_mode()
    {
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                Paste(d, "Server=sql;Database=g;Password=${aws-secret:dev/db#password}");
                Assert.Equal("Server=sql;Database=g", d.ConnectionField.Text);
                Assert.Equal(1, d.ModeChoice.Value);
                Assert.Equal("dev/db#password", d.PasswordField.Text);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Typing_keeps_the_password_in_the_connection_string_until_the_field_loses_the_focus()
    {
        const string typed = "Server=sql;Password=Typed-2";
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                d.ConnectionField.SetFocus();
                foreach (char letter in typed)
                {
                    Press(new Key(letter));
                }

                Assert.Equal(typed, d.ConnectionField.Text);
                Assert.Equal(string.Empty, d.PasswordField.Text);

                d.PasswordField.SetFocus();
                Assert.Equal("Server=sql", d.ConnectionField.Text);
                Assert.Equal(0, d.ModeChoice.Value);
                Assert.Equal("Typed-2", d.PasswordField.Text);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void A_password_left_in_the_connection_string_moves_to_the_password_field_when_the_field_loses_the_focus()
    {
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                d.ConnectionField.SetFocus();
                d.ConnectionField.Text = "Server=sql;Database=g;PWD=Left-1;Password=Left-2";
                d.PasswordField.SetFocus();
                Assert.Equal("Server=sql;Database=g", d.ConnectionField.Text);
                Assert.Equal(0, d.ModeChoice.Value);
                Assert.Equal("Left-2", d.PasswordField.Text);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Test_after_a_paste_writes_the_password_back_under_the_keyword_it_was_pasted_with()
    {
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                Paste(d, "Server=sql;PWD=Pasted-3");
                d.SavePasswordBox.Value = CheckState.Checked;
                Choose(d, "^T Test");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                Assert.Equal("Server=sql;PWD=Pasted-3", _tester.LastSpec.ConnectionString);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Ctrl_T_tests_from_the_name_field_as_the_test_button_does()
    {
        using var edit = new ConnectionEditDialog(_app, Config(), null, _tester);

        DialogPlayer.Run(
            _app,
            edit,
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                d.NameField.Text = "gamma";
                d.ConnectionField.Text = "Host=gamma;Database=g";
                d.NameField.SetFocus();
                Assert.True(d.NameField.HasFocus);
                Press(Key.T.WithCtrl);
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionEditDialog>(d =>
            {
                Assert.Equal("Connected to postgres/g: 16.2 (0.25 s)", d.Message);
                Assert.Equal("gamma", _tester.LastSpec.Name);
                Assert.Equal("Host=gamma;Database=g", _tester.LastSpec.ConnectionString);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void The_save_password_box_is_shown_in_the_password_mode_and_hidden_in_the_secret_reference_mode()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.True(edit.SavePasswordBox.Visible);
                edit.ModeChoice.Value = 1;
                Assert.False(edit.SavePasswordBox.Visible);
                Assert.Equal("Empty keeps the password in the connection string.", edit.Explanation);
                edit.ModeChoice.Value = 0;
                Assert.True(edit.SavePasswordBox.Visible);
                Assert.Equal("Not saved: dbx asks for the password when the connection opens.", edit.Explanation);
                edit.SavePasswordBox.Value = CheckState.Checked;
                Assert.Equal("Empty keeps the password in the connection string.", edit.Explanation);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void The_save_password_box_starts_checked_for_an_edit_with_a_stored_password_and_unchecked_for_an_add()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal(CheckState.Checked, edit.SavePasswordBox.Value);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void The_save_password_box_starts_unchecked_for_an_edit_whose_string_gives_no_password()
    {
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Saving_with_the_save_password_box_unchecked_writes_no_password_and_asks_no_plain_text_question()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g";
                edit.PasswordField.Text = "Typed-9";
                Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                Choose(edit, "OK");
            }),

            // No Plain-text password question is asked: the next dialog is the list itself.
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(3, d.Config.Connections.Count);
                string text = File.ReadAllText(_path);
                Assert.Contains("\"connectionString\": \"Server=sql;Database=g\"", text, StringComparison.Ordinal);
                Assert.DoesNotContain("Typed-9", text, StringComparison.Ordinal);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Test_with_an_unsaved_typed_password_passes_it_to_the_tester_without_a_prompt()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                edit.PasswordField.Text = "Typed-5";
                Choose(edit, "^T Test");
            }),

            // The next dialog is the connecting window: a password prompt here would fail the step.
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("Server=sql;Database=g;User ID=sa", _tester.LastSpec.ConnectionString);
                Assert.Equal("Typed-5", _tester.LastSpec.Password?.Value);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_and_wraps_in_the_password_prompt()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                Choose(edit, "^T Test");
            }),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                View[] stops = [prompt.PasswordField, .. prompt.Buttons];
                stops[0].SetFocus();
                foreach (int expected in TabOrder.ForwardStops(stops.Length))
                {
                    Press(Key.Tab);
                    TabOrder.AssertFocusOn(stops, expected);
                }

                foreach (int expected in TabOrder.BackStops(stops.Length))
                {
                    Press(Key.Tab.WithShift);
                    TabOrder.AssertFocusOn(stops, expected);
                }

                Choose(prompt, "Cancel");
            }),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("Cancelled.", edit.Message);
                Assert.Equal(0, _tester.Started);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Test_with_the_save_password_box_unchecked_and_no_password_typed_asks_for_it_and_Cancel_starts_no_attempt()
    {
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                Choose(edit, "^T Test");
            }),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                Assert.Contains("Login: sa", ScreenReader.AllText(ScreenReader.Read(_app, Width, Height)), StringComparison.Ordinal);
                Choose(prompt, "Cancel");
            }),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                Assert.Equal("Cancelled.", edit.Message);
                Assert.Equal(0, _tester.Started);
                Press(Key.Esc);
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc)));
    }

    [Fact]
    public void Enter_on_a_connection_that_needs_a_password_asks_for_it_and_opens_it_with_the_typed_password_drawn_only_in_the_field()
    {
        const string typed = "Typed-Open-3";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                string screen = ScreenReader.AllText(ScreenReader.Read(_app, Width, Height));
                Assert.Contains("Password for gamma", screen, StringComparison.Ordinal);
                Assert.Contains("Login: sa", screen, StringComparison.Ordinal);
                prompt.PasswordField.Text = typed;
                Assert.DoesNotContain(typed, ScreenReader.AllText(ScreenReader.Read(_app, Width, Height)), StringComparison.Ordinal);
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0));

        Assert.Equal("gamma", dialog.Result?.Name);
        Assert.Equal("Server=sql;Database=g;User ID=sa", dialog.Result?.ConnectionString);
        Assert.Equal(typed, dialog.Result?.Password?.Value);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        Assert.DoesNotContain(typed, File.ReadAllText(_path), StringComparison.Ordinal);
    }

    [Fact]
    public void Esc_at_the_password_prompt_reports_Cancelled_in_the_status_row_and_starts_no_attempt()
    {
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
            PlayerStep.On<PasswordPromptDialog>(_ => Press(Key.Esc)),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Cancelled.", d.Status);
                Assert.Equal(0, _tester.Started);
                Press(Key.Esc);
            }));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Ctrl_T_asks_for_the_password_first_and_tests_with_the_typed_one()
    {
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompt.PasswordField.Text = "Typed-Test-8";
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started > 0),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.StartsWith("Connected to", d.Status, StringComparison.Ordinal);
                Assert.Equal("Typed-Test-8", _tester.LastSpec.Password?.Value);
                Press(Key.Esc);
            }));
    }

    [Fact]
    public void Ctrl_semicolon_with_the_save_password_box_unchecked_keeps_the_typed_password_so_Enter_asks_nothing()
    {
        const string typed = "Typed-A1";
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(InsertKeys.Entry)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "gamma";
                edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                edit.PasswordField.Text = typed;
                Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(2, d.Selection);
                Press(Key.Enter);
            }),

            // The next dialog is the connecting window: a password prompt here would fail the step.
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 1));

        Assert.Equal("gamma", dialog.Result?.Name);
        Assert.Equal(typed, dialog.Result?.Password?.Value);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        Assert.Equal(1, _tester.Started);
        Assert.DoesNotContain(typed, File.ReadAllText(_path), StringComparison.Ordinal);
    }

    [Fact]
    public void F2_with_the_save_password_box_unchecked_keeps_the_typed_password_so_Ctrl_T_asks_nothing()
    {
        const string typed = "Typed-B2";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.PasswordField.Text = typed;
                Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),

            // The next dialog is the connecting window: a password prompt here would fail the step.
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 1),

            // Ctrl+T shows the result and leaves the dialog open.
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.StartsWith("Connected to", d.Status, StringComparison.Ordinal);
                Press(Key.Esc);
            }));

        Assert.Equal(1, _tester.Started);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        Assert.DoesNotContain(typed, File.ReadAllText(_path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_typed_in_the_prompt_for_Ctrl_T_is_kept_so_the_following_Enter_asks_nothing()
    {
        const string typed = "Typed-C3";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompt.PasswordField.Text = typed;
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 1),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.StartsWith("Connected to", d.Status, StringComparison.Ordinal);
                Press(Key.Enter);
            }),

            // No prompt in between: the next dialog is the connecting window of the second attempt.
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 2));

        Assert.Equal(2, _tester.Started);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        Assert.Equal("gamma", dialog.Result?.Name);
        Assert.Equal(typed, dialog.Result?.Password?.Value);
    }

    [Fact]
    public void A_typed_password_that_fails_is_forgotten_so_the_following_Enter_asks_again()
    {
        const string first = "Typed-D4";
        const string second = "Typed-D4b";
        const string error = "connection 'gamma': login failed for user 'sa'";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());
        string? failedStatus = null;
        int prompts = 0;

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompt.PasswordField.Text = first;
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(_ => _tester.Fail(error), () => _tester.Started == 1),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                failedStatus = d.Status;
                Press(Key.Enter);
            }),

            // The failed password was forgotten: Enter asks again.
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompts++;
                prompt.PasswordField.Text = second;
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 2));

        Assert.Equal(error, failedStatus);
        Assert.Equal(1, prompts);
        Assert.Equal(2, _tester.Started);
        Assert.Equal(second, _tester.LastSpec.Password?.Value);
        Assert.Equal(second, dialog.Result?.Password?.Value);
    }

    [Fact]
    public void F2_that_changes_the_connection_string_without_a_password_forgets_the_kept_one_so_Enter_asks()
    {
        const string typed = "Typed-E5";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());
        int prompts = 0;
        string? cancelledStatus = null;

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompt.PasswordField.Text = typed;
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 1),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.ConnectionField.Text = "Server=sql;Database=h;User ID=sa";
                Assert.Equal(string.Empty, edit.PasswordField.Text);
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),

            // The kept password was forgotten with the old string: the prompt is shown, and Cancel ends the attempt before it starts.
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompts++;
                Choose(prompt, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                cancelledStatus = d.Status;
                Press(Key.Esc);
            }));

        Assert.Equal(1, prompts);
        Assert.Equal("Cancelled.", cancelledStatus);
        Assert.Equal(1, _tester.Started);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void F2_that_only_renames_moves_the_kept_password_to_the_new_name_so_Enter_asks_nothing()
    {
        const string typed = "Typed-F6";
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.T.WithCtrl)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompt.PasswordField.Text = typed;
                Choose(prompt, "OK");
            }),
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 1),
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.F2)),
            PlayerStep.On<ConnectionEditDialog>(edit =>
            {
                edit.NameField.Text = "delta";
                Assert.Equal(string.Empty, edit.PasswordField.Text);
                Choose(edit, "OK");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal(0, d.Selection);
                Press(Key.Enter);
            }),

            // No prompt: the next dialog is the connecting window of the second attempt, under the new name.
            PlayerStep.On<ConnectingDialog>(
                _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                () => _tester.Started == 2));

        Assert.Equal(2, _tester.Started);
        Assert.Equal("delta", _tester.LastSpec.Name);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        Assert.Equal("delta", dialog.Result?.Name);
    }

    [Fact]
    public void A_cancelled_prompt_keeps_nothing_so_the_next_Enter_asks_again()
    {
        File.WriteAllText(_path, NeedsPassword);
        using ConnectionsDialog dialog = Open(Config());
        int prompts = 0;

        DialogPlayer.Run(
            _app,
            dialog,
            PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompts++;
                Choose(prompt, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Cancelled.", d.Status);
                Press(Key.Enter);
            }),
            PlayerStep.On<PasswordPromptDialog>(prompt =>
            {
                prompts++;
                Choose(prompt, "Cancel");
            }),
            PlayerStep.On<ConnectionsDialog>(d =>
            {
                Assert.Equal("Cancelled.", d.Status);
                Press(Key.Esc);
            }));

        Assert.Equal(2, prompts);
        Assert.Equal(0, _tester.Started);
        Assert.Null(dialog.Result);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _app.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The configuration of the test file, loaded.</summary>
    private DbxConfig Config() => DbxConfigFile.Load(_path);

    /// <summary>A dialog for a configuration, with the fake tester for every configuration.</summary>
    private ConnectionsDialog Open(DbxConfig config) => new(_app, config, _ => _tester);

    /// <summary>Presses a key through the application's keyboard, as the terminal does.</summary>
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    /// <summary>Presses the button of a message box with the label, as the user does.</summary>
    private static void Choose(Dialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    /// <summary>Presses the button of a dialog with a result with the label, as the user does.</summary>
    private static void Choose<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    /// <summary>The label of the default button of a dialog, without its mnemonic.</summary>
    private static string? DefaultButton(Dialog dialog) => dialog.Buttons.FirstOrDefault(button => button.IsDefault)?.Text.TrimStart('_');

    /// <summary>Pastes a text into the connection string field, as the terminal does: the field's paste command with the text on the clipboard.</summary>
    private void Paste(ConnectionEditDialog edit, string text)
    {
        _app.Driver!.Clipboard = new TextClipboard(text);
        edit.ConnectionField.SetFocus();
        edit.ConnectionField.InvokeCommand(Command.Paste);
    }

    /// <summary>A clipboard that holds a fixed text, so that a paste takes it.</summary>
    private sealed class TextClipboard(string text) : ClipboardBase
    {
        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => text;

        protected override void SetClipboardDataImpl(string value)
        {
        }
    }
}
