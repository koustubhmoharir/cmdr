using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The schema features for an XML document with an XSD (S5), in the window, as drawn: the mark on the attribute that is invalid (the second of two
/// on one element), F8 and the detail line, F1 help on an attribute value and on a text-only element, the element list at a place of a sequence
/// and its skeleton inserted as one undo step, Other element…, the attribute list and its insert, the choice list and Ctrl+Space on an
/// enumerated attribute, and the live warning as an attribute's value is typed. The schema and the documents are temp files.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string SiteSchemaName = "site.xsd";
    private const string SiteFileName = "site.xml";

    // A site with a required header, then any number of items, then an optional footer whose text is one of two words. An item has a required
    // name, a mode (an enumeration, default fast) and an optional port (an int up to 65535). Every element and attribute is documented.
    private const string SiteSchema = """
        <?xml version="1.0" encoding="utf-8"?>
        <xs:schema attributeFormDefault="unqualified" elementFormDefault="qualified" xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="site">
            <xs:annotation>
              <xs:documentation>The site's configuration.</xs:documentation>
            </xs:annotation>
            <xs:complexType>
              <xs:sequence>
                <xs:element name="header">
                  <xs:annotation>
                    <xs:documentation>The page header.</xs:documentation>
                  </xs:annotation>
                  <xs:complexType>
                    <xs:attribute name="text" type="xs:string" use="required" />
                  </xs:complexType>
                </xs:element>
                <xs:element name="item" minOccurs="0" maxOccurs="unbounded">
                  <xs:annotation>
                    <xs:documentation>An item of the site.</xs:documentation>
                  </xs:annotation>
                  <xs:complexType>
                    <xs:attribute name="name" type="xs:string" use="required">
                      <xs:annotation>
                        <xs:documentation>The item's name.</xs:documentation>
                      </xs:annotation>
                    </xs:attribute>
                    <xs:attribute name="mode" default="fast">
                      <xs:annotation>
                        <xs:documentation>How the item runs.</xs:documentation>
                      </xs:annotation>
                      <xs:simpleType>
                        <xs:restriction base="xs:string">
                          <xs:enumeration value="fast">
                            <xs:annotation>
                              <xs:documentation>Runs at once.</xs:documentation>
                            </xs:annotation>
                          </xs:enumeration>
                          <xs:enumeration value="slow">
                            <xs:annotation>
                              <xs:documentation>Waits its turn.</xs:documentation>
                            </xs:annotation>
                          </xs:enumeration>
                        </xs:restriction>
                      </xs:simpleType>
                    </xs:attribute>
                    <xs:attribute name="port" use="optional">
                      <xs:simpleType>
                        <xs:restriction base="xs:int">
                          <xs:maxInclusive value="65535" />
                        </xs:restriction>
                      </xs:simpleType>
                    </xs:attribute>
                  </xs:complexType>
                </xs:element>
                <xs:element name="footer" minOccurs="0">
                  <xs:simpleType>
                    <xs:restriction base="xs:string">
                      <xs:enumeration value="end" />
                      <xs:enumeration value="stop" />
                    </xs:restriction>
                  </xs:simpleType>
                </xs:element>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string SiteRoot = "<site xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"site.xsd\">";

    // The rows of the tree: 0 the root, 1 the header, 2 item a, 3 item b, 4 the footer. The mode of item b is invalid: it is the second attribute of
    // its element (the name is the first, and fine). An element's parts are its name, then each attribute's name and value.
    private const string SiteDoc = SiteRoot + """

          <header text="Home"/>
          <item name="a" mode="fast" port="80"/>
          <item name="b" mode="turbo"/>
          <footer>end</footer>
        </site>
        """;

    private const int HeaderRow = 1;
    private const int ItemRow = 2;
    private const int FooterRow = 4;

    // An item with a mode only: its name is missing, so the attribute list offers it first.
    private const string AttrDoc = SiteRoot + """

          <header text="Home"/>
          <item mode="slow"/>
          <footer>end</footer>
        </site>
        """;

    // Item a's parts: 0 the name, 1 the name's attribute, 2 its value, 3 mode, 4 mode's value, 5 port, 6 port's value.
    private const int ModeValuePart = 4;
    private const int PortValuePart = 6;

    private const string SkeletonDoc = SiteRoot + """

          <header text="Home"/>
          <item name=""/>
          <item name="a" mode="fast" port="80"/>
          <item name="b" mode="turbo"/>
          <footer>end</footer>
        </site>
        """;

    private const string AttrInsertedDoc = SiteRoot + """

          <header text="Home"/>
          <item mode="slow" name=""/>
          <footer>end</footer>
        </site>
        """;

    private const string EnumChosenDoc = SiteRoot + """

          <header text="Home"/>
          <item name="a" mode="slow" port="80"/>
          <item name="b" mode="turbo"/>
          <footer>end</footer>
        </site>
        """;

    // ----- Marks and the detail line -----

    [Fact]
    public void The_mark_and_the_error_colour_fall_on_the_invalid_attribute_of_two_not_on_its_neighbour()
    {
        OpenedFile file = OpenSite(SiteDoc);

        TerminalScreen screen = RunSchema(file, Schema(), 110, 24).Screens[0];

        Assert.StartsWith("✗", screen.Text(screen.RowOf("<item name=\"b\"")), StringComparison.Ordinal);
        Assert.StartsWith(" ", screen.Text(screen.RowOf("<item name=\"a\"")), StringComparison.Ordinal);
        Assert.Equal(ErrorColor, screen.At("turbo").Foreground);
        Assert.NotEqual(ErrorColor, screen.At("\"b\"").Foreground);
    }

    [Fact]
    public void F8_moves_to_the_invalid_attribute_and_the_detail_line_says_what_is_wrong_with_it()
    {
        OpenedFile file = OpenSite(SiteDoc);

        Session session = RunSchema(file, Schema(), 200, 24, (_, w) => Keys(w, Key.F8));

        // The cursor is on mode's value: the second attribute (index 1) of item b, not its name.
        DocPart? cursor = session.Window.Tree.CursorDocPart;
        Assert.Equal(PartKind.AttributeValue, cursor?.Kind);
        Assert.Equal(1, cursor?.AttributeIndex);
        Assert.StartsWith(
            "✗ The 'mode' attribute is invalid - The value 'turbo' is invalid according to its datatype 'String' - The Enumeration constraint failed",
            session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    // ----- F1 -----

    [Fact]
    public void F1_on_an_attribute_value_with_its_own_documentation_shows_the_value_and_that_documentation()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? shown = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                // The mode of item a is "fast", which the XSD documents: its help is the value and its documentation, not the attribute's.
                GoToPart(w, ItemRow, ModeValuePart);
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        shown = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        Assert.DoesNotContain("How the item runs.", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Allowed values:", shown, StringComparison.Ordinal);

        // The screen holds the document too, so the documentation's row is found by its text, and the value is the second row above it: the
        // help's first line is the value, then a blank row, then the documentation.
        string[] rows = shown.Split('\n');
        int documentation = Array.FindIndex(rows, row => row.Contains("Runs at once.", StringComparison.Ordinal));
        Assert.True(documentation >= 2, shown);
        Assert.Contains("fast", rows[documentation - 2], StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_an_attribute_value_that_is_not_allowed_lists_the_attributes_allowed_values_with_their_documentation()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? shown = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                // The mode of item b is "turbo", which is not allowed: no value's documentation applies, so the attribute's help is shown.
                GoToPart(w, 3, ModeValuePart);
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        shown = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        Assert.Contains("How the item runs.", shown, StringComparison.Ordinal);
        Assert.Contains("Allowed values:", shown, StringComparison.Ordinal);
        Assert.Contains("  fast  Runs at once.", shown, StringComparison.Ordinal);
        Assert.Contains("  slow  Waits its turn.", shown, StringComparison.Ordinal);
        Assert.Contains("Default: fast", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_a_text_only_element_lists_the_enumeration_of_its_text()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? shown = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, FooterRow, 1);
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        shown = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(shown);
        Assert.Contains("Allowed values:", shown, StringComparison.Ordinal);
        Assert.Contains("  end", shown, StringComparison.Ordinal);
        Assert.Contains("  stop", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void F1_on_an_element_name_shows_the_element_declaration_and_on_an_attribute_name_the_attributes_own()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? onElement = null;
        string? onName = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, ItemRow, 0);
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        onElement = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.F1);
                help.Finish();
            },
            (app, w) =>
            {
                // The mode's name is the third part: the help is the mode's, not the name's or the port's.
                GoToPart(w, ItemRow, 3);
                using var help = new DialogWatch(
                    app,
                    "the help",
                    view => view is HelpDialog,
                    view =>
                    {
                        onName = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, Key.F1);
                help.Finish();
            });

        Assert.NotNull(onElement);
        Assert.Contains("An item of the site.", onElement, StringComparison.Ordinal);
        Assert.NotNull(onName);
        Assert.Contains("How the item runs.", onName, StringComparison.Ordinal);
        Assert.DoesNotContain("The item's name.", onName, StringComparison.Ordinal);
    }

    // ----- Adding elements -----

    [Fact]
    public void a_on_the_header_lists_the_elements_the_sequence_allows_after_it_then_the_extras()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, HeaderRow, 0);
                using var list = new DialogWatch(
                    app,
                    "the element list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, new Key('a'));
                list.Finish();
            });

        Assert.NotNull(drawn);
        // The names are padded to "footer", the widest; neither is required at this place. The first row (item) is highlighted, so its
        // description is in the detail pane.
        Assert.Contains("item", drawn, StringComparison.Ordinal);
        Assert.Contains("An item of the site.", drawn, StringComparison.Ordinal);
        Assert.Contains("footer", drawn, StringComparison.Ordinal);
        Assert.Contains("Other element…", drawn, StringComparison.Ordinal);
        Assert.Contains("Text…", drawn, StringComparison.Ordinal);
        Assert.Contains("Comment…", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void i_before_the_header_lists_the_required_header_first_with_its_mark()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, HeaderRow, 0);
                using var list = new DialogWatch(
                    app,
                    "the element list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, new Key('i'));
                list.Finish();
            });

        Assert.NotNull(drawn);
        // The required header is the first row, with its mark; its description is in the detail pane, which describes the highlighted row.
        Assert.Contains("header  *", drawn, StringComparison.Ordinal);
        Assert.Contains("The page header.", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("An item of the site.", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void A_on_the_site_after_the_footer_lists_no_element_only_the_extras()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, 0, 0);
                using var list = new DialogWatch(
                    app,
                    "the element list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                Keys(w, new Key('A'));
                list.Finish();
            });

        Assert.NotNull(drawn);
        Assert.DoesNotContain("An item of the site.", drawn, StringComparison.Ordinal);
        Assert.Contains("Other element…", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_an_element_writes_its_skeleton_as_exact_xml_and_opens_its_first_value()
    {
        OpenedFile file = OpenSite(SiteDoc);
        bool editing = false;

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) => PickRow(app, w, 0, [.. GoToPartKeys(HeaderRow, 0), new Key('a')]),
            (_, w) => editing = w.Tree.IsEditing);

        Assert.True(editing);
        Assert.Equal(SkeletonDoc, Text(session));
    }

    [Fact]
    public void The_skeleton_insert_is_one_undo_step()
    {
        OpenedFile file = OpenSite(SiteDoc);

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) => PickRow(app, w, 0, [.. GoToPartKeys(HeaderRow, 0), new Key('a')]),
            (_, w) => Keys(w, Key.Esc),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal(SiteDoc, Text(session));
    }

    [Fact]
    public void Other_element_opens_the_add_dialog_and_the_element_list_closes_first()
    {
        OpenedFile file = OpenSite(SiteDoc);
        bool opened = false;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, HeaderRow, 0);
                using var add = new DialogWatch(
                    app,
                    "the add dialog",
                    view => view is AddDialog,
                    view =>
                    {
                        opened = true;
                        view.NewKeyDownEvent(Key.Esc);
                    },
                    null);
                using var list = new DialogWatch(
                    app,
                    "the element list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        // Two elements are listed, so Other element… is the third row.
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, new Key('a'));
                list.Finish();
                add.Finish();
            });

        Assert.True(opened);
    }

    [Fact]
    public void Text_and_Comment_rows_of_the_element_list_open_the_add_dialog_with_their_kind()
    {
        OpenedFile file = OpenSite(SiteDoc);
        int opened = 0;

        RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) => ChooseElementListRow(app, w, 3, () => opened++),
            (app, w) => ChooseElementListRow(app, w, 4, () => opened++));

        // Text… is the fourth row and Comment… the fifth: two elements are listed before them.
        Assert.Equal(2, opened);
    }

    // Opens the element list of the header's "a" (after the header), chooses a row, and counts the Add dialog it opens.
    private static void ChooseElementListRow(IApplication app, MainWindow window, int row, Action addOpened)
    {
        using var add = new DialogWatch(
            app,
            "the add dialog",
            view => view is AddDialog,
            view =>
            {
                addOpened();
                view.NewKeyDownEvent(Key.Esc);
            },
            null);
        using var list = new DialogWatch(
            app,
            "the element list",
            view => view is ListRowsDialog,
            view =>
            {
                ((ListRowsDialog)view).List.SelectedItem = row;
                view.NewKeyDownEvent(Key.Enter);
            },
            null);
        GoToPart(window, HeaderRow, 0);
        Keys(window, new Key('a'));
        list.Finish();
        add.Finish();
    }

    // ----- Attributes -----

    [Fact]
    public void Plus_on_an_element_lists_the_missing_attributes_required_first_and_inserts_the_chosen_one_with_its_value_open()
    {
        OpenedFile file = OpenSite(AttrDoc);
        string? drawn = null;
        bool editing = false;

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, ItemRow, 0);
                using var list = new DialogWatch(
                    app,
                    "the attribute list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        ((ListRowsDialog)view).List.SelectedItem = 0;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, new Key('+'));
                list.Finish();
            },
            (_, w) => editing = w.Tree.IsEditing);

        Assert.NotNull(drawn);
        // The required name is the first row, with its mark; its description is in the detail pane, which describes the highlighted row.
        Assert.Contains("name  *", drawn, StringComparison.Ordinal);
        Assert.Contains("The item's name.", drawn, StringComparison.Ordinal);
        Assert.Contains("port", drawn, StringComparison.Ordinal);
        Assert.True(editing);
        Assert.Equal(AttrInsertedDoc, Text(session));
    }

    [Fact]
    public void Enter_on_an_enumerated_attribute_value_opens_the_choice_list_and_choosing_writes_the_value()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;
        string? drawnSlow = null;

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, ItemRow, ModeValuePart);
                using var list = new DialogWatch(
                    app,
                    "the choice list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        drawnSlow = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Enter);
                list.Finish();
            });

        // The rows show the values and the default mark; each description is in the detail pane when its row is the highlighted one.
        Assert.NotNull(drawn);
        Assert.NotNull(drawnSlow);
        Assert.Contains("fast", drawn, StringComparison.Ordinal);
        Assert.Contains("Runs at once.", drawn, StringComparison.Ordinal);
        Assert.Contains("slow", drawnSlow, StringComparison.Ordinal);
        Assert.Contains("Waits its turn.", drawnSlow, StringComparison.Ordinal);
        Assert.Contains("Edit as text…", drawn, StringComparison.Ordinal);
        Assert.Equal(EnumChosenDoc, Text(session));
    }

    [Fact]
    public void Ctrl_Space_in_an_attribute_value_lists_the_allowed_values_and_choosing_fills_the_field_without_committing()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;
        string? field = null;

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, ItemRow, ModeValuePart);
                using var choice = new DialogWatch(
                    app,
                    "the choice list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        // The last row is Edit as text…, which opens the inline field on the value.
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Enter);
                choice.Finish();
            },
            (app, w) =>
            {
                using var list = new DialogWatch(
                    app,
                    "the suggestions",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Space.WithCtrl);
                list.Finish();
                field = w.Tree.EditorText;
            });

        Assert.NotNull(drawn);
        // The row shows the value and its default mark; the description is in the detail pane, which describes the highlighted row.
        Assert.Contains("fast (default)", drawn, StringComparison.Ordinal);
        Assert.Contains("Runs at once.", drawn, StringComparison.Ordinal);
        Assert.Equal("slow", field);
        Assert.Equal(SiteDoc, Text(session));
    }

    [Fact]
    public void The_live_warning_shows_for_an_attribute_value_as_it_is_typed_and_changes_nothing()
    {
        OpenedFile file = OpenSite(SiteDoc);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            Schema(),
            timers.Schedule,
            200,
            24,
            (_, w) =>
            {
                GoToPart(w, ItemRow, PortValuePart);
                Keys(w, Key.Enter);
            },
            (_, w) =>
            {
                EraseField(w, 2);
                Type(w, "70000");
            },
            (_, w) => timers.Fire(Debounce));

        Assert.StartsWith(
            "! The 'port' attribute is invalid - The value '70000' is invalid according to its datatype 'Int' - The MaxInclusive constraint failed",
            session.Screens[^1].Text(DetailLineRow), StringComparison.Ordinal);
        Assert.Equal(SiteDoc, Text(session));
    }

    [Fact]
    public void Enter_on_an_enumerated_element_text_opens_the_choice_list_and_choosing_writes_the_text()
    {
        OpenedFile file = OpenSite(SiteDoc);
        string? drawn = null;

        Session session = RunSchema(
            file,
            Schema(),
            110,
            24,
            (app, w) =>
            {
                GoToPart(w, FooterRow, 1);
                using var choice = new DialogWatch(
                    app,
                    "the choice list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        drawn = Drawn(TerminalHarness.Snapshot(app, view, 110, 24));
                        ((ListRowsDialog)view).List.SelectedItem = 1;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Enter);
                choice.Finish();
            });

        Assert.NotNull(drawn);
        Assert.Contains("end", drawn, StringComparison.Ordinal);
        Assert.Contains("stop", drawn, StringComparison.Ordinal);
        Assert.Equal(SiteDoc.Replace("<footer>end</footer>", "<footer>stop</footer>", StringComparison.Ordinal), Text(session));
    }

    [Fact]
    public void The_live_warning_shows_for_an_element_text_as_it_is_typed_and_changes_nothing()
    {
        OpenedFile file = OpenSite(SiteDoc);
        var timers = new PendingTimers();

        Session session = RunValues(
            file,
            Schema(),
            timers.Schedule,
            200,
            24,
            (app, w) =>
            {
                // The footer's text has allowed values, so Enter opens the choice list; Edit as text… (its last row) opens the field.
                GoToPart(w, FooterRow, 1);
                using var choice = new DialogWatch(
                    app,
                    "the choice list",
                    view => view is ListRowsDialog,
                    view =>
                    {
                        ((ListRowsDialog)view).List.SelectedItem = 2;
                        view.NewKeyDownEvent(Key.Enter);
                    },
                    null);
                Keys(w, Key.Enter);
                choice.Finish();
            },
            (_, w) =>
            {
                EraseField(w, 3);
                Type(w, "nope");
            },
            (_, w) => timers.Fire(Debounce));

        string detail = session.Screens[^1].Text(DetailLineRow).TrimEnd();
        Assert.StartsWith("! ", detail, StringComparison.Ordinal);
        Assert.Contains("'footer'", detail, StringComparison.Ordinal);
        Assert.Equal(SiteDoc, Text(session));
    }

    // ----- The picker's reference for an XML document -----

    private const string PlainXsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" elementFormDefault="qualified">
          <xs:element name="root">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="a" minOccurs="0"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string NamespacedXsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:main" xmlns="urn:main" elementFormDefault="qualified">
          <xs:element name="root">
            <xs:complexType>
              <xs:sequence>
                <xs:element name="a" minOccurs="0"/>
              </xs:sequence>
            </xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private const string XsiDeclaration = "xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"";

    [Fact]
    public void Writing_the_reference_for_a_schema_with_no_namespace_adds_noNamespaceSchemaLocation_and_xsi_once_then_undo_removes_it()
    {
        const string doc = "<root>\n  <a/>\n</root>";
        OpenedFile file = OpenXmlBeside("site.xml", doc, ("plain.xsd", PlainXsd));
        var questions = new List<string>();
        string? afterWrite = null;

        Session session = PickUrlAndAnswerYes(
            file,
            "plain.xsd",
            questions,
            (_, w) => afterWrite = w.Controller.Document.Source.Text,
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Contains("xsi:noNamespaceSchemaLocation=\"plain.xsd\"", questions.Single(), StringComparison.Ordinal);
        Assert.Equal($"<root {XsiDeclaration} xsi:noNamespaceSchemaLocation=\"plain.xsd\">\n  <a/>\n</root>", afterWrite);
        Assert.Equal(doc, Text(session));
    }

    [Fact]
    public void Writing_the_reference_for_a_namespaced_schema_adds_a_schemaLocation_pair_after_the_existing_attributes_then_undo_removes_it()
    {
        const string doc = "<root xmlns=\"urn:main\">\n  <a/>\n</root>";
        OpenedFile file = OpenXmlBeside("site.xml", doc, ("main.xsd", NamespacedXsd));
        var questions = new List<string>();
        string? afterWrite = null;

        Session session = PickUrlAndAnswerYes(
            file,
            "main.xsd",
            questions,
            (_, w) => afterWrite = w.Controller.Document.Source.Text,
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Contains("xsi:schemaLocation=\"urn:main main.xsd\"", questions.Single(), StringComparison.Ordinal);
        Assert.Equal(
            $"<root xmlns=\"urn:main\" {XsiDeclaration} xsi:schemaLocation=\"urn:main main.xsd\">\n  <a/>\n</root>",
            afterWrite);
        Assert.Equal(doc, Text(session));
    }

    // Opens the URL… prompt of the picker, types the URL, and answers Yes to the reference question. The steps after it run next.
    private static Session PickUrlAndAnswerYes(OpenedFile file, string url, List<string> questions, params Action<IApplication, MainWindow>[] after)
    {
        Action<IApplication, MainWindow> pick = (app, w) =>
        {
            using var prompt = new DialogWatch(app, "the URL prompt", view => view is TextPromptDialog, view =>
            {
                ((TextPromptDialog)view).Field.Text = url;
                PressButton(view, "OK");
            }, null);
            using var question = new DialogWatch(app, "the reference question", IsDialogTitled("Schema reference"), view =>
            {
                questions.Add(Drawn(TerminalHarness.Snapshot(app, view, 150, 24)));
                PressButton(view, "Yes");
            }, null);
            using var picker = new DialogWatch(app, "the picker", IsPicker, view =>
            {
                foreach (char letter in "URL")
                {
                    view.NewKeyDownEvent(new Key(letter));
                }

                view.NewKeyDownEvent(Key.Enter);
            }, null);
            Keys(w, Key.K.WithCtrl);
            picker.Finish();
            prompt.Finish();
            question.Finish();
        };
        return RunSchema(file, PickerSession(SettingsBeside(file)), 150, 24, [pick, .. after]);
    }

    // A document with the given name in a new folder, with other files beside it. The folder is removed with the test.
    private OpenedFile OpenXmlBeside(string name, string text, params (string Name, string Text)[] beside)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-xmlpick-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        foreach ((string fileName, string content) in beside)
        {
            Write(Path.Combine(dir, fileName), content);
        }

        string path = Path.Combine(dir, name);
        Write(path, text);
        return new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath(name)!));
    }

    // ----- Helpers -----

    private OpenedFile OpenSite(string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-xsd-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(Path.Combine(dir, SiteSchemaName), SiteSchema, utf8);
        string path = Path.Combine(dir, SiteFileName);
        File.WriteAllText(path, text, utf8);
        return new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath(SiteFileName)!));
    }

    // Moves the cursor to a part of a row: g to the top row, Home to its first part (Home alone is the current row's first part), down to the
    // row, then right to the part.
    private static void GoToPart(MainWindow window, int row, int part) => Keys(window, GoToPartKeys(row, part));

    private static Key[] GoToPartKeys(int row, int part)
    {
        var keys = new List<Key> { new('g'), Key.Home };
        keys.AddRange(Enumerable.Repeat(Key.CursorDown, row));
        keys.AddRange(Enumerable.Repeat(Key.CursorRight, part));
        return keys.ToArray();
    }
}
