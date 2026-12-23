using System.Text.Json.Nodes;
using Dbx.Core.Config;
using Dbx.Core.Execution;
using Dbx.Core.Queries;
using Dbx.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The saved and built-in queries in the main window with a temporary configuration file and a fake runner: the Open query list (Ctrl+P) with its
/// rows and filter, Enter, the rename (F2) and the removal (Del) of a saved query with the file's text, the built-in refusal, Save (Ctrl+S) with
/// its conflict, Save as (Ctrl+S on an ad hoc tab, Alt+S) with the replacement confirmation, and the parameters dialog before a run.
/// </summary>
/// <remarks>
/// The dialogs are played with <see cref="DialogPlayer"/>: a key that opens a dialog runs the steps from the loop, as the user would answer it.
/// </remarks>
[Collection("Terminal GUI")]
public sealed class SavedQueryTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The text of the configuration the tests start from: alpha has four saved queries in this order (Maybe has a nullable parameter), beta has none.
    internal const string Initial = """
        {
          "connections": {
            "alpha": {
              "provider": "Npgsql",
              "connectionString": "Host=postgres;Database=alpha",
              "queries": {
                "Users": { "sql": "select 1 as one" },
                "Recent orders": {
                  "sql": "select {{@day}} as day",
                  "parameters": { "day": { "type": "date", "default": "2026-01-02" } }
                },
                "Counts": { "sql": "select count(*) from pg_class" },
                "Maybe": {
                  "sql": "select {{@when}} as w",
                  "parameters": { "when": { "type": "int", "nullable": true } }
                }
              }
            },
            "beta": { "provider": "Npgsql", "connectionString": "Host=postgres;Database=beta" }
          }
        }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", "saved-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly MainWindow _window;
    private readonly FakeQueryRunnerFactory _factory = new();

    // Whether the provider offers its built-in tabs (the Tables and views tab) to the window. Off until a connection is open, so that it opens
    // with Query 1; the Open list offers them from then on.
    private bool _offersBuiltIns;
    private bool _disposed;

    public SavedQueryTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, Initial);

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _window = new MainWindow(
            _app,
            DbxConfigFile.Load(_path),
            runners: _ => _factory,
            schemas: _ => new FakeSchemaLoader(),
            clock: () => TimeSpan.Zero,
            writeRaw: _ => { },
            // The Activity tab is left out: these tests are about the saved queries of the Open list, whose rows they count and position.
            builtInTabs: provider => _offersBuiltIns ? BuiltInTabs.For(provider).Where(definition => definition.Kind == BuiltInTabs.TablesAndViews).ToList() : []);
    }

    [Fact]
    public void Open_query_lists_the_saved_queries_in_file_order_then_the_built_in_ones_marked_built_in()
    {
        string[] rows = [];
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(dialog =>
            {
                rows = dialog.RowLabels.ToArray();
                Press(Key.Esc);
            })));

        int builtIns = BuiltInQueries.For(_window.Workspace.SelectedConnectionTab!.Spec.ProviderInfo).Count;
        Assert.Equal(1 + 4 + builtIns, rows.Length);
        Assert.StartsWith("Tables and views", rows[0], StringComparison.Ordinal);
        Assert.EndsWith(" tab", rows[0], StringComparison.Ordinal);
        Assert.Equal(new[] { "Users", "Recent orders", "Counts", "Maybe" }, rows.Skip(1).Take(4).ToArray());
        Assert.All(rows.Skip(5), row => Assert.EndsWith(" built-in", row, StringComparison.Ordinal));
    }

    [Fact]
    public void The_filter_matches_names_as_a_case_insensitive_substring()
    {
        string[] rows = [];
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(dialog =>
            {
                dialog.FilterBox.Text = "COUNT";
                rows = dialog.RowLabels.ToArray();
                Press(Key.Esc);
            })));

        Assert.Contains("Counts", rows.Select(row => row.Split(' ')[0]));
        Assert.All(rows, row => Assert.Contains("count", row, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Users", rows.Select(row => row.Split(' ')[0]));
    }

    [Fact]
    public void Enter_opens_a_saved_query_in_a_new_tab_titled_with_its_name_and_selects_the_tab_when_it_is_open_already()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => Assert.Equal(2, Tabs().Count),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.Enter);
            })));

        QueryTab selected = _window.Workspace.SelectedQueryTab!;
        Assert.Equal("Users", selected.Title);
        Assert.Equal("select 1 as one", selected.Text);
        Assert.Equal(new QuerySource.Saved("Users"), selected.Source);
        Assert.False(selected.IsModified);
        Assert.Equal(2, Tabs().Count);
        Assert.Equal(1, _window.Workspace.SelectedConnectionTab!.SelectedIndex);
    }

    [Fact]
    public void Enter_on_a_built_in_query_opens_it_with_its_sql_and_the_built_in_source()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.End);
                Press(Key.Enter);
            })));

        QueryTab selected = _window.Workspace.SelectedQueryTab!;
        BuiltInQuery last = BuiltInQueries.For(_window.Workspace.SelectedConnectionTab!.Spec.ProviderInfo).Last();
        Assert.Equal(last.Name, selected.Title);
        Assert.Equal(new QuerySource.BuiltIn(last.Name), selected.Source);
        Assert.Equal(last.Sql, selected.Text);
        Assert.False(selected.IsModified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void F2_or_Ctrl_R_renames_the_saved_query_in_the_file_and_the_open_tab_of_it_follows(bool control)
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(
                Key.P.WithCtrl,
                PlayerStep.On<QueryListDialog>(_ =>
                {
                    Press(Key.CursorDown);
                    Press(Key.CursorDown);
                    Press(Key.CursorDown);
                    Press(control ? Key.R.WithCtrl : Key.F2);
                }),
                PlayerStep.On<NamePromptDialog>(prompt =>
                {
                    Assert.Equal("Counts", prompt.Field.Text);
                    prompt.Field.Text = "Totals";
                    Choose(prompt, "OK");
                }),
                PlayerStep.On<QueryListDialog>(dialog =>
                {
                    Assert.Contains("Totals", dialog.RowLabels);
                    Press(Key.Esc);
                })));

        Assert.Equal(new[] { "Users", "Recent orders", "Totals", "Maybe" }, SavedNames());
        Assert.Equal("select count(*) from pg_class", Saved("Totals"));
    }

    [Fact]
    public void F2_on_a_built_in_query_says_it_cannot_be_renamed_and_the_file_is_unchanged()
    {
        string before = File.ReadAllText(_path);
        string message = string.Empty;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(
                Key.P.WithCtrl,
                PlayerStep.On<QueryListDialog>(_ =>
                {
                    Press(Key.End);
                    Press(Key.F2);
                }),
                PlayerStep.Titled("Built-in query", dialog =>
                {
                    message = dialog.Text;
                    Choose(dialog, "OK");
                }),
                PlayerStep.On<QueryListDialog>(_ => Press(Key.Esc))));

        Assert.Equal("Built-in queries cannot be renamed or removed.", message);
        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public void Del_removes_the_saved_query_after_the_confirmation_and_its_open_tab_becomes_an_ad_hoc_tab_marked_modified()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.P.WithCtrl,
                PlayerStep.On<QueryListDialog>(_ =>
                {
                    Press(Key.CursorDown);
                    Press(Key.CursorDown);
                    Press(Key.Delete);
                }),
                PlayerStep.Titled("Remove query", dialog =>
                {
                    Assert.Equal("Remove query 'Recent orders'?", dialog.Text);
                    Choose(dialog, "Remove");
                }),
                PlayerStep.On<QueryListDialog>(dialog =>
                {
                    Assert.DoesNotContain("Recent orders", dialog.RowLabels);
                    Press(Key.Esc);
                })));

        Assert.Equal(new[] { "Users", "Counts", "Maybe" }, SavedNames());
        QueryTab open = Tabs().Single(tab => tab.Title == "Recent orders");
        Assert.Null(open.Source);
        Assert.Equal("select {{@day}} as day", open.Text);
        Assert.True(open.IsModified);
    }

    [Fact]
    public void Ctrl_S_on_a_saved_tab_writes_its_text_to_the_file_and_the_tab_is_no_longer_modified()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => Editor().Text = "select 9",
            () => Press(Key.S.WithCtrl));

        Assert.Equal("select 9", Saved("Users"));
        QueryTab query = _window.Workspace.SelectedQueryTab!;
        Assert.False(query.IsModified);
        Assert.Equal("select 9", query.SavedText);
        Assert.Equal("select 9", DbxConfigFile.Load(_path).Find("alpha")!.Queries[0].Sql);
    }

    [Fact]
    public void Ctrl_S_after_the_file_changed_on_disk_shows_the_conflict_and_the_tab_stays_modified()
    {
        string message = string.Empty;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => Editor().Text = "select 9",
            () =>
            {
                File.WriteAllText(_path, Initial.Replace("select 1 as one", "select 5", StringComparison.Ordinal));
                PressAndPlay(Key.S.WithCtrl, PlayerStep.Titled("Save query", dialog =>
                {
                    message = dialog.Text;
                    Choose(dialog, "OK");
                }));
            });

        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.Equal("select 5", Saved("Users"));
        QueryTab query = _window.Workspace.SelectedQueryTab!;
        Assert.True(query.IsModified);
        Assert.Equal("select 9", query.Text);
    }

    [Fact]
    public void Tab_moves_through_every_field_and_button_and_wraps()
    {
        Run(
            () => Open("alpha"),
            () => Press(Key.N.WithCtrl),
            () => Editor().Text = "select 3",
            () => PressAndPlay(Key.S.WithCtrl, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                View[] stops = [prompt.Field, .. prompt.Buttons];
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
            })));

        Assert.Equal(new[] { "Users", "Recent orders", "Counts", "Maybe" }, SavedNames());
    }

    [Fact]
    public void Ctrl_S_on_an_ad_hoc_tab_asks_for_a_name_empty_and_saves_it_as_a_saved_query()
    {
        Run(
            () => Open("alpha"),
            () => Press(Key.N.WithCtrl),
            () => Editor().Text = "select 3",
            () => PressAndPlay(Key.S.WithCtrl, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                Assert.Equal(string.Empty, prompt.Field.Text);
                prompt.Field.Text = "Fresh";
                Choose(prompt, "OK");
            })));

        Assert.Equal(new[] { "Users", "Recent orders", "Counts", "Maybe", "Fresh" }, SavedNames());
        Assert.Equal("select 3", Saved("Fresh"));
        QueryTab query = _window.Workspace.SelectedQueryTab!;
        Assert.Equal("Fresh", query.Title);
        Assert.Equal(new QuerySource.Saved("Fresh"), query.Source);
        Assert.False(query.IsModified);
    }

    [Fact]
    public void Alt_S_on_a_built_in_tab_asks_for_a_name_prefilled_with_the_built_in_name_and_saves_a_copy()
    {
        string prefilled = string.Empty;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.End);
                Press(Key.Enter);
            })),
            () => PressAndPlay(Key.S.WithAlt, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                prefilled = prompt.Field.Text;
                prompt.Field.Text = "My copy";
                Choose(prompt, "OK");
                Assert.Equal(string.Empty, prompt.ErrorText);
            })));

        QueryTab query = _window.Workspace.SelectedQueryTab!;
        Assert.Equal(BuiltInQueries.For(_window.Config.Find("alpha")!.ProviderInfo).Last().Name, prefilled);
        Assert.Equal("My copy", query.Title);
        Assert.Equal(new QuerySource.Saved("My copy"), query.Source);
        Assert.Contains("My copy", SavedNames());
        Assert.False(query.IsModified);
    }

    [Fact]
    public void Ctrl_S_on_an_unchanged_built_in_tab_asks_for_a_name_prefilled_with_the_built_in_name()
    {
        string prefilled = string.Empty;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.End);
                Press(Key.Enter);
            })),
            () => PressAndPlay(Key.S.WithCtrl, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                prefilled = prompt.Field.Text;
                Choose(prompt, "Cancel");
            })));

        Assert.Equal(BuiltInQueries.For(_window.Config.Find("alpha")!.ProviderInfo).Last().Name, prefilled);
        Assert.IsType<QuerySource.BuiltIn>(_window.Workspace.SelectedQueryTab!.Source);
        Assert.Equal(4, SavedNames().Count);
    }

    [Fact]
    public void Save_as_with_an_existing_name_asks_to_replace_and_Replace_saves_over_it()
    {
        Run(
            () => Open("alpha"),
            () => Editor().Text = "select 4",
            () => PressAndPlay(Key.S.WithAlt, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                prompt.Field.Text = "Users";
                Choose(prompt, "OK");
            }),
            PlayerStep.Titled("Save as", dialog =>
            {
                Assert.Contains("'Users' already exists", dialog.Text, StringComparison.Ordinal);
                Assert.Equal("Replace", dialog.Buttons.First(button => button.IsDefault).Text.TrimStart('_'));
                Choose(dialog, "Replace");
            })));

        Assert.Equal("select 4", Saved("Users"));
        Assert.Equal(new QuerySource.Saved("Users"), _window.Workspace.SelectedQueryTab!.Source);
        Assert.Equal(new[] { "Users", "Recent orders", "Counts", "Maybe" }, SavedNames());
    }

    [Fact]
    public void Save_as_with_an_existing_name_and_Cancel_leaves_the_file_and_keeps_the_prompt_open()
    {
        string before = File.ReadAllText(_path);
        string error = string.Empty;
        Run(
            () => Open("alpha"),
            () => Editor().Text = "select 4",
            () => PressAndPlay(
                Key.S.WithAlt,
                PlayerStep.On<NamePromptDialog>(prompt =>
                {
                    prompt.Field.Text = "Users";
                    Choose(prompt, "OK");
                }),
                PlayerStep.Titled("Save as", dialog => Choose(dialog, "Cancel")),
                PlayerStep.On<NamePromptDialog>(prompt =>
                {
                    error = prompt.ErrorText;
                    Choose(prompt, "Cancel");
                })));

        Assert.Equal("Not saved: the existing query was kept.", error);
        Assert.Equal(before, File.ReadAllText(_path));
        Assert.Null(_window.Workspace.SelectedQueryTab!.Source);
    }

    [Fact]
    public void A_query_with_parameters_asks_for_them_with_the_declared_defaults_and_passes_the_values_to_the_run()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    Assert.Equal(1, dialog.FieldCount);
                    Assert.Equal("2026-01-02", dialog.FieldOf("day")!.Text);
                    Assert.Equal("date", dialog.TypeOf("day"));
                    dialog.FieldOf("day")!.Text = "2026-03-04";
                    Choose(dialog, "OK");
                })));

        FakeRun run = _factory.Made[0].Runs[0];
        Assert.Equal("select {{@day}} as day", run.Text);
        Assert.Equal(new DateOnly(2026, 3, 4), Bound(run)[0]);
    }

    [Fact]
    public void The_parameters_dialog_prefills_each_field_with_the_last_value_the_tab_used()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    dialog.FieldOf("day")!.Text = "2026-03-04";
                    Choose(dialog, "OK");
                })),
            () => FinishRun(_factory.Made[0].Runs[0]),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    Assert.Equal("2026-03-04", dialog.FieldOf("day")!.Text);
                    Choose(dialog, "OK");
                })));

        Assert.Equal(2, _factory.Made[0].Runs.Count);
    }

    [Fact]
    public void Validation_names_the_parameter_and_keeps_the_dialog_open_and_Cancel_runs_nothing()
    {
        string message = string.Empty;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    dialog.FieldOf("day")!.Text = "not a date";
                    Choose(dialog, "OK");
                }),
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    message = dialog.Message;
                    Press(Key.Esc);
                })));

        Assert.Equal("Parameter 'day': 'not a date' is not a date (yyyy-MM-dd)", message);
        Assert.Empty(_factory.Made.SelectMany(runner => runner.Runs));
    }

    [Fact]
    public void A_nullable_parameter_with_its_NULL_box_checked_runs_with_null_and_the_field_is_disabled()
    {
        bool disabledWhileNull = false;
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    CheckBox box = dialog.NullOf("when")!;
                    Assert.Equal(CheckState.UnChecked, box.Value);
                    box.Value = CheckState.Checked;
                    disabledWhileNull = !dialog.FieldOf("when")!.Enabled;
                    Choose(dialog, "OK");
                })));

        Assert.True(disabledWhileNull);
        Assert.Null(Bound(_factory.Made[0].Runs[0])[0]);
    }

    [Fact]
    public void An_int_parameter_is_passed_to_the_run_as_a_long()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(
                Key.F5,
                PlayerStep.On<ParametersDialog>(dialog =>
                {
                    dialog.NullOf("when")!.Value = CheckState.UnChecked;
                    dialog.FieldOf("when")!.Text = "42";
                    Choose(dialog, "OK");
                })));

        FakeRun run = _factory.Made[0].Runs[0];
        Assert.Equal("select {{@when}} as w", run.Text);
        Assert.Equal(42L, Bound(run)[0]);
    }

    [Fact]
    public void Cancel_runs_nothing()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => PressAndPlay(Key.F5, PlayerStep.On<ParametersDialog>(dialog => Press(Key.Esc))));

        Assert.Empty(_factory.Made.SelectMany(runner => runner.Runs));
    }

    [Fact]
    public void A_query_without_parameters_runs_directly_with_no_values()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
            {
                Press(Key.CursorDown);
                Press(Key.Enter);
            })),
            () => Press(Key.F5));

        FakeRun run = _factory.Made[0].Runs[0];
        Assert.Equal("select 1 as one", run.Text);
        Assert.Null(run.Values);
    }

    [Fact]
    public void Save_as_of_a_built_in_writes_its_declarations_and_reopening_the_copy_prefills_schema_with_its_default()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(dialog =>
            {
                dialog.FilterBox.Text = "Columns of a table";
                Press(Key.Enter);
            })),
            () => PressAndPlay(Key.S.WithAlt, PlayerStep.On<NamePromptDialog>(prompt =>
            {
                prompt.Field.Text = "Column list";
                Choose(prompt, "OK");
            })),
            () => Press(Key.F4.WithCtrl),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(dialog =>
            {
                dialog.FilterBox.Text = "Column list";
                Press(Key.Enter);
            })),
            () => PressAndPlay(Key.F5, PlayerStep.On<ParametersDialog>(dialog =>
            {
                Assert.Equal("public", dialog.FieldOf("schema")!.Text);
                Assert.Equal(string.Empty, dialog.FieldOf("table")!.Text);
                Press(Key.Esc);
            })));

        JsonNode? declarations = JsonNode.Parse(File.ReadAllText(_path))?["connections"]?["alpha"]?["queries"]?["Column list"]?["parameters"];
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("{\"schema\": {\"default\": \"public\"}, \"table\": {}}"), declarations));
        Assert.Empty(_factory.Made);
    }

    [Fact]
    public void Enter_on_the_built_in_tab_row_opens_its_tab_and_a_second_Enter_selects_it_without_a_second_tab()
    {
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Assert.Equal("Tables and views", _window.Workspace.SelectedTab!.Title),
            () => Assert.IsType<BuiltInTab>(_window.Workspace.SelectedTab),
            () => Assert.Null(_window.Workspace.SelectedQueryTab),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))));

        Assert.Equal(2, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
        Assert.Equal(1, _window.Workspace.SelectedConnectionTab.SelectedIndex);
        Assert.Equal(["Query 1", "Tables and views"], _window.Workspace.SelectedConnectionTab.Tabs.Select(tab => tab.Title));
    }

    [Fact]
    public void F2_and_Del_on_the_built_in_tab_row_say_it_cannot_be_renamed_or_removed_and_the_list_stays_open()
    {
        var messages = new List<string>();
        Run(
            () => Open("alpha"),
            () => PressAndPlay(
                Key.P.WithCtrl,
                PlayerStep.On<QueryListDialog>(_ => Press(Key.F2)),
                PlayerStep.Titled("Built-in tab", dialog =>
                {
                    messages.Add(dialog.Text);
                    Choose(dialog, "OK");
                }),
                PlayerStep.On<QueryListDialog>(_ => Press(Key.Esc))),
            () => PressAndPlay(
                Key.P.WithCtrl,
                PlayerStep.On<QueryListDialog>(_ => Press(Key.Delete)),
                PlayerStep.Titled("Built-in tab", dialog =>
                {
                    messages.Add(dialog.Text);
                    Choose(dialog, "OK");
                }),
                PlayerStep.On<QueryListDialog>(_ => Press(Key.Esc))));

        Assert.Equal(["Built-in tabs cannot be renamed or removed.", "Built-in tabs cannot be renamed or removed."], messages);
        Assert.Equal(new[] { "Users", "Recent orders", "Counts", "Maybe" }, SavedNames());
    }

    [Fact]
    public void The_filter_matches_the_built_in_tab_row_by_its_name()
    {
        string[] rows = [];
        Run(
            () => Open("alpha"),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(dialog =>
            {
                dialog.FilterBox.Text = "and views";
                rows = dialog.RowLabels.ToArray();
                Press(Key.Esc);
            })));

        Assert.Single(rows);
        Assert.StartsWith("Tables and views", rows[0], StringComparison.Ordinal);
    }

    private void Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    // Plays the steps in the dialogs that the key opens; the key returns when they have all run, and the steps' failures are rethrown.
    private void PressAndPlay(Key key, params PlayerStep[] steps)
    {
        using var player = new DialogPlayer(_app, null, steps);
        player.Start();
        Press(key);
        player.Finish();
    }

    // Opens the connection on Query 1; the built-in tabs are offered from here on, so the Open list lists them.
    private void Open(string name)
    {
        _window.OpenConnection(_window.Config.Find(name)!);
        _offersBuiltIns = true;
    }

    // The query tabs of the selected connection.
    private List<QueryTab> Tabs() => _window.Workspace.SelectedConnectionTab!.QueryTabs.ToList();

    private TextArea Editor() => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!;

    // The names of the saved queries of alpha in the file, in file order.
    private List<string> SavedNames() => DbxConfigFile.Load(_path).Find("alpha")!.Queries.Select(query => query.Name).ToList();

    // The saved SQL of a query of alpha in the file.
    private string Saved(string name) => DbxConfigFile.Load(_path).Find("alpha")!.Queries.Single(query => query.Name == name).Sql;

    // Ends a run as the session does: its summary reaches the results, and its task completes, so that the tab is no longer running.
    private static void FinishRun(FakeRun run)
    {
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, true, null, null));
        run.End();
    }

    // The values a run was given, in the order of the SQL parameters.
    private static List<object?> Bound(FakeRun run) => run.Values!.Bind().Select(parameter => parameter.Value).ToList();

    // Presses the button of a dialog with the label, as the user does.
    private static void Choose<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    private static void Choose(Dialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.Dispose();
        _app.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}
