using Dbx.Core.Catalog;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView : BuiltInTabView
{
    private readonly DataGrid _grid = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(2), AllowsRangeSelection = true, CanFocus = true };
    private readonly TableDesignerGrid _gridModel = new();
    private CellField? _cellField;
    private int _cellRow, _cellColumn;
    private Shared.Tui.CompletionPopup? _choicesPopup;
    private IReadOnlyList<string> _choices = [];
    private int _choiceIndex;
    private int _choiceFirst;
    private bool _choiceExplicit;
    private bool _changingChoice;
    private GridPosition Position => _gridModel.Position;
    internal bool Editing => _cellField is not null;
    private void InitGrid()
    {
        Add(_grid);
        _grid.Active = false;
        _grid.HasFocusChanged += (_, _) => _grid.Active = _grid.HasFocus;
        _grid.Clicked += () => { if (CommitCell()) _grid.SetFocus(); };
        _grid.CellActivated += (r, c) => { FocusCell(r, c); OpenCell(null); };
        _grid.CellRightClicked += ShowCellMenu;
        _grid.PasteRequested += Paste;
        _grid.Scrolled += FollowCell;
        RenderGrid();
    }
    private void FollowCell()
    {
        if (_cellField is not { } field)
            return;
        CloseChoices();
        if (_grid.CellRect(_cellRow, _cellColumn) is { } rect)
        {
            field.Visible = true;
            field.X = rect.X;
            field.Y = rect.Y;
            field.SetFocus();
        }
        else
        {
            CommitCell();
        }
    }

    private void RenderGrid()
    {
        _gridModel.Show(Draft.Columns, Draft.Problems(_context.Connection.Spec.ProviderInfo));
        Position.Row = Math.Clamp(Position.Row, 0, Draft.Columns.Count);
        Position.Column = Math.Clamp(Position.Column, 0, 4);
        _grid.Show(_gridModel);
        _grid.Redraw();
    }
    private void FocusCell(int row, int column)
    {
        Position.Row = Math.Clamp(row, 0, Draft.Columns.Count);
        Position.Column = Math.Clamp(column, 0, 4);
        Position.ClearRange();
        _gridModel.Layout.ScrollToCursor(Position, _grid.Viewport.Width, _grid.Viewport.Height);
        _grid.SetFocus();
        _grid.Redraw();
    }
    private void OpenCell(string? text)
    {
        if (Busy || Editing || _grid.CellRect(Position.Row, Position.Column) is not { } rect)
            return;
        _cellRow = Position.Row;
        _cellColumn = Position.Column;
        var value = text ?? _gridModel.FullText(_cellRow, _cellColumn);
        var field = new CellField(value, rect.Width) { X = rect.X, Y = rect.Y };
        _cellField = field;
        field.KeyHandler = ChoiceKey;
        field.ValueChanged += (_, _) =>
        {
            UpdatePendingCellChange();
            if (!_changingChoice && _cellColumn == 1)
                ShowChoices();
        };
        field.ActionRequested += action =>
        {
            if (action == CellFieldAction.Cancel)
            {
                CancelCell();
                return;
            }
            int row = _cellRow, col = _cellColumn;
            if (!CommitCell())
                return;
            if (action == CellFieldAction.Commit)
                FocusCell(row + 1, col);
            else if (action == CellFieldAction.NextCell)
                FocusCell(row + (col == 4 ? 1 : 0), (col + 1) % 5);
            else if (action == CellFieldAction.PreviousCell)
                FocusCell(row - (col == 0 ? 1 : 0), (col + 4) % 5);
        };
        _grid.Add(field);
        field.SetFocus();
        field.ClearAllSelection();
        field.InsertionPoint = TextWidth.Graphemes(value).Count();
        UpdatePendingCellChange();
        if (_cellColumn == 1)
            ShowChoices();
    }

    private void UpdatePendingCellChange()
    {
        bool wasModified = _tab.IsModified;
        _tab.HasPendingCellChange = _cellField is { } field && field.Text != _gridModel.FullText(_cellRow, _cellColumn);
        if (_tab.IsModified != wasModified)
            _refresh();
    }

    private void CancelCell()
    {
        if (_cellField is not { } field)
            return;
        CloseChoices();
        _cellField = null;
        _grid.Remove(field);
        field.Dispose();
        _grid.SetFocus();
        UpdatePendingCellChange();
    }
    private bool CommitCell()
    {
        if (_cellField is not { } field)
            return true;
        string value = field.Text;
        var columns = Draft.Columns.ToList();
        if (_cellRow == columns.Count && value.Length == 0)
        {
            CancelCell();
            return true;
        }
        if (_cellRow == columns.Count)
            columns.Add(new DraftColumn());
        var c = columns[_cellRow];
        if (_cellColumn == 2 && value != "" && !value.Equals("null", StringComparison.OrdinalIgnoreCase) && !value.Equals("not null", StringComparison.OrdinalIgnoreCase))
        {
            Notice("Use null or not null.");
            return false;
        }
        int keyPosition = 0;
        if (_cellColumn == 3 && value.Length > 0)
        {
            var match = System.Text.RegularExpressions.Regex.Match(value, @"^PK\s+([1-9][0-9]*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out keyPosition) || keyPosition > columns.Count(x => x.Key > 0) + (c.Key == 0 ? 1 : 0))
            {
                Notice("Use PK followed by a valid key position.");
                return false;
            }
            if (c.Key > 0)
                for (int i = 0; i < columns.Count; i++)
                    if (i != _cellRow && columns[i].Key > c.Key)
                        columns[i] = columns[i] with
                        {
                            Key = columns[i].Key - 1
                        };
            for (int i = 0; i < columns.Count; i++)
                if (i != _cellRow && columns[i].Key >= keyPosition)
                    columns[i] = columns[i] with
                    {
                        Key = columns[i].Key + 1
                    };
        }
        c = _cellColumn switch
        {
            0 => c with { Name = value },
            1 => c with { Type = value },
            2 => c with
            {
                Nullable = !value.Equals("not null", StringComparison.OrdinalIgnoreCase),
                Key = value.Equals("not null", StringComparison.OrdinalIgnoreCase) ? c.Key : 0
            },
            3 => c with
            {
                Key = keyPosition,
                Nullable = value.Length == 0 ? c.Nullable : false
            },
            4 => c with { Default = value },
            _ => c
        };
        columns[_cellRow] = c;
        NormalizeKeys(columns);
        CancelCell();
        Apply(Draft with
        {
            Columns = columns
        });
        return true;
    }

    private static void NormalizeKeys(List<DraftColumn> columns)
    {
        int n = 0;
        foreach (int i in Enumerable.Range(0, columns.Count).Where(i => columns[i].Key > 0).OrderBy(i => columns[i].Key))
            columns[i] = columns[i] with
            {
                Key = ++n,
                Nullable = false
            };
    }

    private void ShowChoices()
    {
        if (!Editing)
        {
            OpenCell(null);
            return;
        }
        if (_cellField is null || _cellColumn != 1 || _grid.CellRect(_cellRow, _cellColumn) is not { } rect)
            return;

        CloseChoices();
        string name = _cellRow < Draft.Columns.Count ? Draft.Columns[_cellRow].Name : "";
        string current = _cellRow < Draft.Columns.Count ? Draft.Columns[_cellRow].Type : "";
        string filter = _cellField.Text == current ? "" : _cellField.Text;
        _choices = TypeChoices(name).Where(x => x.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (_choices.Count == 0)
            return;
        _choiceIndex = 0;
        _choiceFirst = 0;
        _choiceExplicit = false;
        _choicesPopup = new Shared.Tui.CompletionPopup
        {
            X = rect.X,
            Y = rect.Y + 1 + Math.Min(8, _choices.Count + 2) <= _grid.Viewport.Height ? rect.Y + 1 : Math.Max(0, rect.Y - Math.Min(8, _choices.Count + 2)),
            Width = Math.Min(Math.Max(rect.Width, _choices.Max(x => x.Length) + 2), Math.Max(4, _grid.Viewport.Width - rect.X)),
            Height = Math.Min(8, _choices.Count + 2),
            Visible = true
        };
        _choicesPopup.ItemClicked += index => { _choiceIndex = _choiceFirst + index; AcceptChoice(); };
        _choicesPopup.Scrolled += delta => MoveChoice(delta);
        _grid.Add(_choicesPopup);
        UpdateChoices();
    }

    private void UpdateChoices()
    {
        if (_choicesPopup is not { } popup)
            return;
        int count = Math.Min(6, _choices.Count);
        _choiceFirst = Math.Clamp(_choiceFirst, 0, Math.Max(0, _choices.Count - count));
        if (_choiceIndex < _choiceFirst)
            _choiceFirst = _choiceIndex;
        if (_choiceIndex >= _choiceFirst + count)
            _choiceFirst = _choiceIndex - count + 1;
        popup.Rows = _choices.Skip(_choiceFirst).Take(count).Select(x => new CompletionRow(x)).ToArray();
        popup.Selected = _choiceExplicit ? _choiceIndex - _choiceFirst : -1;
        popup.Previous = _choiceFirst > 0;
        popup.More = _choiceFirst + count < _choices.Count;
        popup.SetNeedsDraw();
    }

    private void MoveChoice(int delta)
    {
        _choiceIndex = Math.Clamp(_choiceExplicit ? _choiceIndex + delta : (delta > 0 ? 0 : _choices.Count - 1), 0, _choices.Count - 1);
        _choiceExplicit = true;
        UpdateChoices();
    }

    private void AcceptChoice()
    {
        if (_cellField is { } field && _choiceIndex < _choices.Count)
        {
            _changingChoice = true;
            field.Text = _choices[_choiceIndex];
            _changingChoice = false;
            field.InsertionPoint = TextWidth.Graphemes(field.Text).Count();
        }
        CloseChoices();
        _cellField?.SetFocus();
    }

    private void CloseChoices()
    {
        if (_choicesPopup is not { } popup)
            return;
        _choicesPopup = null;
        _grid.Remove(popup);
        popup.Dispose();
        _choices = [];
    }

    private bool ChoiceKey(Key key)
    {
        if (_choicesPopup is null)
        {
            if (key == Key.CursorDown && _cellColumn == 1)
            {
                ShowChoices();
                return true;
            }
            return false;
        }
        if (key == Key.CursorDown)
        {
            MoveChoice(1);
            return true;
        }
        if (key == Key.CursorUp)
        {
            MoveChoice(-1);
            return true;
        }
        if (key == Key.PageDown)
        {
            MoveChoice(6);
            return true;
        }
        if (key == Key.PageUp)
        {
            MoveChoice(-6);
            return true;
        }
        if ((key == Key.Enter || key == Key.Tab) && _choiceExplicit)
        {
            AcceptChoice();
            return true;
        }
        if (key == Key.Esc)
        {
            CloseChoices();
            return true;
        }
        CloseChoices();
        return false;
    }

    private GridRange SelectedCells() => _grid.SelectedRange ?? new GridRange(Position.Row, Position.Column, Position.Row, Position.Column);

    private void CopyCells(GridRange range)
    {
        var lines = new List<string>();
        for (int row = range.FirstRow; row <= range.LastRow; row++)
        {
            var fields = Enumerable.Range(range.FirstColumn, range.ColumnCount)
                .Select(column => _gridModel.FullText(row, column)).ToArray();
            lines.Add(DelimitedText.Format(fields, '\t'));
        }
        Copy(string.Join("\n", lines));
    }

    private void ClearCells(GridRange range)
    {
        var rows = Draft.Columns.ToList();
        for (int row = range.FirstRow; row <= Math.Min(range.LastRow, rows.Count - 1); row++)
        {
            var item = rows[row];
            for (int column = range.FirstColumn; column <= range.LastColumn; column++)
                item = column switch
                {
                    0 => item with { Name = "" },
                    1 => item with { Type = "" },
                    2 => item with { Nullable = true, Key = 0 },
                    3 => item with { Key = 0 },
                    4 => item with { Default = "" },
                    _ => item
                };
            rows[row] = item;
        }
        NormalizeKeys(rows);
        Apply(Draft with
        {
            Columns = rows
        });
    }
    private bool GridKey(Key key)
    {
        if (Editing || Busy)
            return false;
        if (key == Key.C.WithCtrl || key == Key.X.WithCtrl)
        {
            var range = SelectedCells();
            CopyCells(range);
            if (key == Key.X.WithCtrl)
                ClearCells(range);
            return true;
        }
        if (key == Key.Delete)
        {
            ClearCells(SelectedCells());
            return true;
        }
        if (key == Key.CursorUp && Position.Row == 0)
        {
            FocusName();
            return true;
        }
        if (key == Key.Enter || key == Key.F2)
        {
            OpenCell(null);
            return true;
        }
        if (key == Key.Space && (Position.Column == 2 || Position.Column == 3))
        {
            if (Position.Row >= Draft.Columns.Count)
                return true;
            var rows = Draft.Columns.ToList();
            var range = SelectedCells();
            var current = rows[Position.Row];
            bool nullable = !current.Nullable;
            bool addKey = current.Key == 0;
            int lastKey = rows.Max(item => item.Key);
            for (int i = range.FirstRow; i <= Math.Min(range.LastRow, rows.Count - 1); i++)
            {
                var item = rows[i];
                if (Position.Column == 2)
                    rows[i] = item with
                    {
                        Nullable = nullable,
                        Key = nullable ? 0 : item.Key
                    };
                else if (addKey && item.Key == 0)
                    rows[i] = item with
                    {
                        Key = ++lastKey,
                        Nullable = false
                    };
                else if (!addKey)
                    rows[i] = item with
                    {
                        Key = 0
                    };
            }
            NormalizeKeys(rows);
            Apply(Draft with
            {
                Columns = rows
            });
            return true;
        }
        Key insert = InsertKeys.Read(key);
        if (insert == InsertKeys.Row || insert == InsertKeys.RowAbove)
        {
            InsertRow(insert.IsShift);
            return true;
        }
        if (key == Key.Delete.WithAlt)
        {
            RemoveRows();
            return true;
        }
        if (key == Key.CursorUp.WithAlt || key == Key.CursorDown.WithAlt)
        {
            MoveRow(key == Key.CursorUp.WithAlt ? -1 : 1);
            return true;
        }
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            int offset = key.IsShift ? -1 : 1;
            int cell = Math.Clamp(Position.Row * 5 + Position.Column + offset, 0, Draft.Columns.Count * 5 + 4);
            FocusCell(cell / 5, cell % 5);
            return true;
        }
        if (!key.IsCtrl && !key.IsAlt && key.AsRune.Value >= 0x20 && key.AsRune.Value != 0x7f)
        {
            OpenCell(key.AsRune.ToString());
            return true;
        }
        return _grid.HandleKey(key);
    }
    private void InsertRow(bool before)
    {
        var rows = Draft.Columns.ToList();
        var range = SelectedCells();
        int index = Math.Min(before ? range.FirstRow : range.LastRow + 1, rows.Count);
        rows.Insert(index, new DraftColumn());
        Apply(Draft with
        {
            Columns = rows
        });
        FocusCell(index, 0);
    }

    private void RemoveRows()
    {
        var rows = Draft.Columns.ToList();
        var range = SelectedCells();
        int end = Math.Min(range.LastRow, rows.Count - 1);
        if (range.FirstRow > end)
            return;
        rows.RemoveRange(range.FirstRow, end - range.FirstRow + 1);
        NormalizeKeys(rows);
        Apply(Draft with
        {
            Columns = rows
        });
        FocusCell(range.FirstRow, Position.Column);
    }

    private void MoveRow(int direction)
    {
        var rows = Draft.Columns.ToList();
        int from = Position.Row;
        int to = from + direction;
        if (from >= rows.Count || to < 0 || to >= rows.Count)
            return;
        (rows[from], rows[to]) = (rows[to], rows[from]);
        Apply(Draft with
        {
            Columns = rows
        });
        FocusCell(to, Position.Column);
    }

}
