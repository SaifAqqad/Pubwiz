using Pubwiz.Tool.Rendering;
using Spectre.Console.Rendering;

namespace Pubwiz.Tool.Prompts;

/// <summary>
/// The result of a <see cref="MultiSelectPrompt{T}"/>.
/// </summary>
/// <param name="Selected">The items toggled with Space, in list order. Empty when Enter was pressed without selecting.</param>
/// <param name="Highlighted">The item under the cursor when Enter was pressed.</param>
public sealed record MultiSelectResult<T>(IReadOnlyList<T> Selected, T Highlighted);

/// <summary>
/// A searchable multi-select list that also reports the highlighted item.
/// </summary>
/// <remarks>
/// Spectre's <see cref="MultiSelectionPrompt{T}"/> can't say which item was highlighted when Enter is pressed
/// with nothing selected, and can't search. Pubwiz uses that case to mean "just this one", so it needs its own prompt.
/// Selected items move to a section above the list, and the cursor stays on the next item.
/// Keys: ↑/↓ move, PgUp/PgDn/Home/End jump, Space toggles, Ctrl+A toggles all (or all matches), Tab moves between
/// the list and the selected items, Enter confirms, typing searches, Backspace edits the search,
/// Esc clears the search, then leaves the selected items, then exits or cancels.
/// </remarks>
public sealed class MultiSelectPrompt<T>(string title, IReadOnlyList<T> items, Func<T, IReadOnlyList<string>> columns) : IPrompt<MultiSelectResult<T>?>
    where T : notnull
{
    /// <summary>Rows used by the title, search, footer and hint, subtracted from the terminal height to get the page size.</summary>
    private const int ChromeHeight = 8;

    /// <summary>Lines below the list explaining extra behavior.</summary>
    public string? Hint { get; init; }

    /// <summary>
    /// A line of markup above the title that stays visible while choosing (e.g. the git branch), followed by a blank line.
    /// The page size counts it as one line, so it should fit the terminal's width.
    /// </summary>
    public string? Header { get; init; }

    /// <summary>Items that can't be selected are shown dimmed. All items are selectable by default.</summary>
    public Func<T, bool> IsSelectable { get; init; } = _ => true;

    /// <summary>
    /// Items that are actions (e.g. "Repeat last publish") rather than things to select: put them first in the list. They're
    /// drawn as one line (the first column, then the second dimmed), Enter chooses them when nothing is selected,
    /// Space and Ctrl+A skip them, and they're hidden while searching.
    /// </summary>
    public Func<T, bool> IsAction { get; init; } = _ => false;

    /// <summary>Items that start selected, e.g. when coming back to the list. None by default.</summary>
    public Func<T, bool> IsInitiallySelected { get; init; } = _ => false;

    /// <summary>The item the cursor starts on (the first match); the first row by default.</summary>
    public Func<T, bool> IsInitialCursor { get; init; } = _ => false;

    /// <summary>
    /// Adds a row with this label after the items. Choosing it (or pressing Esc, see <see cref="EscapeChoosesExitRow"/>)
    /// returns <c>null</c>. Without it, Esc throws <see cref="PromptCancelledException"/>.
    /// </summary>
    public string? ExitLabel { get; init; }

    /// <summary>The icon of the exit row (✕ by default; plain-text fallback for terminals without Unicode).</summary>
    public (string Unicode, string Ascii) ExitIcon { get; init; } = ("✕", "x");

    /// <summary>
    /// <c>true</c> (the default): Esc picks the exit row. <c>false</c>: Esc throws <see cref="PromptCancelledException"/>
    /// even with an exit row, for rows that aren't a way out (e.g. "Refresh").
    /// </summary>
    public bool EscapeChoosesExitRow { get; init; } = true;

    /// <summary>
    /// Pick one item: no checkboxes, Space and Ctrl+A don't select, and Space can be part of the search.
    /// The answer is <see cref="MultiSelectResult{T}.Highlighted"/>.
    /// </summary>
    public bool SingleSelect { get; init; }

    /// <summary>
    /// A newer <see cref="Header"/>, drawn as soon as it's ready while the list stays open (e.g. the git line once a
    /// background fetch is done). <c>null</c> or a failed task keeps the current header.
    /// </summary>
    public Task<string?>? HeaderUpdate { get; init; }

    /// <summary>The header being shown: <see cref="Header"/>, then <see cref="HeaderUpdate"/>'s result.</summary>
    private string? _header;

    public MultiSelectResult<T>? Show(IAnsiConsole console) => ShowAsync(console, CancellationToken.None).GetAwaiter().GetResult();

    /// <returns>The chosen items, or <c>null</c> when the exit row was chosen.</returns>
    public async Task<MultiSelectResult<T>?> ShowAsync(IAnsiConsole console, CancellationToken cancellationToken)
    {
        // Actions have no text to search, so a search hides them.
        var searchTexts = items.Select(item => IsAction(item) ? string.Empty : string.Join(' ', columns(item))).ToList();
        var headerHeight = Header is null && HeaderUpdate is null ? 0 : 2;

        // ChromeHeight counts the hint as one line; on a narrow terminal it wraps onto more.
        var extraHintLines = Hint is null ? 0 : (Markup.Remove(Hint).Length - 1) / Math.Max(console.Profile.Width, 1);
        var pageSize = console.Profile.Height - ChromeHeight - headerHeight - extraHintLines;
        var state = new MultiSelectState(searchTexts, items.Select(item => !IsAction(item) && IsSelectable(item)).ToList(), pageSize,
            hasExitRow: ExitLabel is not null, alwaysShowSelected: !SingleSelect,
            selected: Enumerable.Range(0, items.Count).Where(i => IsInitiallySelected(items[i])),
            cursorItem: Enumerable.Range(0, items.Count).Cast<int?>().FirstOrDefault(i => IsInitialCursor(items[i!.Value])));
        _header = Header;

        console.Cursor.Hide();
        try
        {
            return await console.Live(Render(state, console)).AutoClear(true).StartAsync(async context =>
            {
                // A live display draws nothing until it's refreshed, so show the list before waiting for a key.
                context.Refresh();

                var headerUpdate = HeaderUpdate;
                Task<ConsoleKeyInfo?>? keyRead = null;
                while (true)
                {
                    // The same key read is kept while waiting for the header, so no key press is lost.
                    keyRead ??= console.Input.ReadKeyAsync(intercept: true, cancellationToken);
                    if (headerUpdate is not null && (headerUpdate.IsCompleted || await Task.WhenAny(keyRead, headerUpdate) == headerUpdate))
                    {
                        if (headerUpdate.IsCompletedSuccessfully && headerUpdate.Result is { } newHeader)
                        {
                            _header = newHeader;
                            context.UpdateTarget(Render(state, console));
                        }

                        headerUpdate = null;
                        continue;
                    }

                    var key = await keyRead;
                    keyRead = null;
                    if (key is not null && HandleKey(key.Value, state, out var result))
                    {
                        return result;
                    }

                    context.UpdateTarget(Render(state, console));
                }
            });
        }
        finally
        {
            console.Cursor.Show();
        }
    }

    /// <returns><c>true</c> when the prompt is done; <paramref name="result"/> is then the answer (<c>null</c> for the exit row).</returns>
    private bool HandleKey(ConsoleKeyInfo key, MultiSelectState state, out MultiSelectResult<T>? result)
    {
        result = null;
        switch (key.Key)
        {
            case ConsoleKey.UpArrow:
                state.Move(-1);
                break;
            case ConsoleKey.DownArrow:
                state.Move(1);
                break;
            case ConsoleKey.PageUp:
                state.MovePage(-1);
                break;
            case ConsoleKey.PageDown:
                state.MovePage(1);
                break;
            case ConsoleKey.Home:
                state.MoveTo(0);
                break;
            case ConsoleKey.End:
                state.MoveToEnd();
                break;
            case ConsoleKey.Tab:
                state.SwitchSection();
                break;
            case ConsoleKey.Spacebar when SingleSelect:
                state.SetSearch(state.Search + ' ');
                break;
            case ConsoleKey.Spacebar:
                state.ToggleCursor();
                break;
            case ConsoleKey.A when key.Modifiers.HasFlag(ConsoleModifiers.Control):
                if (!SingleSelect)
                {
                    state.ToggleAll();
                }

                break;
            case ConsoleKey.Backspace when state.Search.Length > 0:
                state.SetSearch(state.Search[..^1]);
                break;
            case ConsoleKey.Enter:
                return TryConfirm(state, out result);
            case ConsoleKey.Escape when state.Search.Length > 0:
                state.SetSearch(string.Empty);
                break;
            case ConsoleKey.Escape when state.Focus == MultiSelectSection.Selected:
                state.SwitchSection();
                break;
            case ConsoleKey.Escape when state.HasExitRow && EscapeChoosesExitRow:
                return true;
            case ConsoleKey.Escape:
                throw new PromptCancelledException();
            default:
                if (IsSearchCharacter(key))
                {
                    state.SetSearch(state.Search + key.KeyChar);
                }

                break;
        }

        return false;
    }

    /// <summary>
    /// Enter returns the selection, or just the highlighted item when nothing is selected.
    /// It does nothing on an item that can't be selected, or when nothing matches the search and nothing is selected.
    /// </summary>
    private bool TryConfirm(MultiSelectState state, out MultiSelectResult<T>? result)
    {
        result = null;
        if (state.IsOnExitRow)
        {
            return true;
        }

        var selected = state.Selected.Select(i => items[i]).ToList();
        if (selected.Count > 0)
        {
            result = new MultiSelectResult<T>(selected, state.CursorItem is { } cursor ? items[cursor] : selected[0]);
            return true;
        }

        if (state.CursorItem is { } item && (state.IsSelectable(item) || IsAction(items[item])))
        {
            result = new MultiSelectResult<T>([], items[item]);
            return true;
        }

        return false;
    }

    /// <summary>Printable characters search, except Space (which selects) and shortcuts such as Ctrl+A.</summary>
    private static bool IsSearchCharacter(ConsoleKeyInfo key) =>
        !char.IsControl(key.KeyChar)
        && key.KeyChar != ' '
        && (key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) == 0;

    private IRenderable Render(MultiSelectState state, IAnsiConsole console)
    {
        var unicode = console.Profile.Capabilities.Unicode;
        var width = console.Profile.Width;

        // The sections are separate grids with the same fixed column widths, so they line up, and the lines between
        // them (headings, "more", messages) are drawn outside the grids, so a long message can't stretch a column.
        var pointerWidth = SingleSelect ? 1 : unicode ? 3 : 5; // "❯", "❯ ◉" or "> [x]"
        var widths = ListColumns.Fit(ColumnWidths(console, unicode), available: width - pointerWidth - 1);
        var body = new List<IRenderable>();
        Grid? grid = null;

        if (state.ShowsSelected)
        {
            var lastSelected = state.SelectedOffset + state.SelectedPageSize;
            var heading = $"Selected ({state.Selected.Count})"
                + (state.SelectedOffset > 0 ? " ↑" : "")
                + (lastSelected < state.Selected.Count ? " ↓" : "");
            var headingStyle = state.Focus == MultiSelectSection.Selected ? $"{Widgets.PrimaryColorMarkup} bold" : "bold";

            AddLine(string.Empty);
            AddLine($"[{headingStyle}]{heading}[/]");
            if (state.Selected.Count == 0)
            {
                AddLine("[dim]Nothing selected yet, press space to select[/]");
            }

            for (var row = state.SelectedOffset; row < lastSelected; row++)
            {
                var isCursor = state.Focus == MultiSelectSection.Selected && row == state.SelectedCursor;
                AddRow(RenderItem(state.Selected[row], state, isCursor, widths, unicode));
            }
        }

        AddLine(state.Offset > 0 ? "[dim]↑ more[/]" : string.Empty);
        if (state.VisibleItems.Count == 0)
        {
            var empty = state.Search.Length == 0
                ? "Everything is selected"
                : $"Nothing {(state.Selected.Count > 0 ? "else " : "")}matches '{state.Search.EscapeMarkup()}'";
            AddLine($"[dim]{empty}[/]");
        }

        var listFocused = state.Focus == MultiSelectSection.List;
        var lastRow = Math.Min(state.Offset + state.ListPageSize, state.RowCount);
        for (var row = state.Offset; row < lastRow; row++)
        {
            var isCursor = listFocused && row == state.Cursor;
            if (row < state.VisibleItems.Count && IsAction(items[state.VisibleItems[row]]))
            {
                grid = null;
                body.Add(RenderAction(items[state.VisibleItems[row]], isCursor, pointerWidth, width, unicode));
                continue;
            }

            AddRow(row < state.VisibleItems.Count
                ? RenderItem(state.VisibleItems[row], state, isCursor, widths, unicode)
                : RenderExitRow(isCursor, widths, unicode));
        }

        AddLine(lastRow < state.RowCount ? "[dim]↓ more[/]" : string.Empty);

        var rows = new List<IRenderable>();
        if (_header is not null)
        {
            rows.Add(new Markup(_header));
            rows.Add(new Text(string.Empty));
        }

        rows.AddRange([new Markup(title), RenderSearch(state), .. body, RenderKeys(state, width)]);
        if (Hint is not null)
        {
            rows.Add(new Markup($"[dim]{Hint}[/]"));
        }

        return new Rows(rows);

        void AddRow(IRenderable[] cells)
        {
            if (grid is null)
            {
                // The pointer, then the visible columns with a gap between them (none after the last one).
                grid = new Grid();
                grid.AddColumn(new GridColumn().NoWrap().Width(pointerWidth).PadRight(1));

                var visible = widths.Where(w => w > 0).ToList();
                for (var i = 0; i < visible.Count; i++)
                {
                    grid.AddColumn(new GridColumn().NoWrap().Width(visible[i]).PadRight(i < visible.Count - 1 ? ListColumns.Gap : 0));
                }

                body.Add(grid);
            }

            grid.AddRow(cells);
        }

        // A line of markup lined up with the names and cut to the width (empty for a blank line); the next item row starts a new grid.
        void AddLine(string markup)
        {
            grid = null;
            var line = DisplayText.TruncateMarkup(console, new string(' ', pointerWidth + 1) + markup, width);
            body.Add(markup.Length == 0 ? Text.Empty : new Markup(line));
        }
    }

    /// <summary>
    /// The widest text of each column over all the items (and the exit row), so the columns don't move while searching
    /// or selecting. <see cref="ListColumns.Fit"/> then makes them fit the terminal.
    /// </summary>
    private int[] ColumnWidths(IAnsiConsole console, bool unicode)
    {
        var options = RenderOptions.Create(console);
        int Measure(string text) => ((IRenderable)new Text(text)).Measure(options, int.MaxValue).Max;

        var widths = new int[columns(items[0]).Count];
        foreach (var item in items.Where(item => !IsAction(item)))
        {
            var cells = columns(item);
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = Math.Max(widths[i], Measure(cells[i]));
            }
        }

        if (ExitLabel is not null)
        {
            var icon = unicode ? ExitIcon.Unicode : ExitIcon.Ascii;
            widths[0] = Math.Max(widths[0], Measure(SingleSelect ? $"{icon} {ExitLabel}" : ExitLabel));
        }

        // Empty columns stay hidden; the first one is kept so the rows have something to show.
        widths[0] = Math.Max(widths[0], 1);
        return widths;
    }

    private static Markup RenderSearch(MultiSelectState state) => state.Search.Length == 0
        ? new Markup("[dim]  Type to search[/]")
        : new Markup($"  [bold]Search:[/] [{Widgets.PrimaryColorMarkup}]{state.Search.EscapeMarkup()}[/]");

    /// <param name="widths">The fitted column widths: each text is cut to its column, and hidden columns (0) are left out.</param>
    private Markup[] RenderItem(int index, MultiSelectState state, bool isCursor, int[] widths, bool unicode)
    {
        var selectable = state.IsSelectable(index);

        // The row under the cursor shows its name as a bar (grey when it can't be picked); other names are plain.
        var nameStyle = (isCursor, selectable) switch
        {
            (true, true) => Widgets.HighlightMarkup,
            (true, false) => "black on grey bold",
            (false, true) => "default",
            (false, false) => "grey"
        };

        // The other columns stay dim to keep the list calm, except on the cursor's row.
        var detailStyle = !selectable ? "grey" : isCursor ? "default" : "dim";

        var pointer = isCursor ? $"[{Widgets.PrimaryColorMarkup} bold]{(unicode ? "❯" : ">")}[/]" : " ";
        var cells = columns(items[index])
            .Select((text, column) => (Text: DisplayText.Truncate(text, widths[column]), Style: column == 0 ? nameStyle : detailStyle))
            .Where((_, column) => widths[column] > 0)
            .Select(cell => new Markup($"[{cell.Style}]{HighlightSearch(cell.Text, state.Search)}[/]"));

        if (SingleSelect)
        {
            return [new Markup(pointer), .. cells];
        }

        var checkbox = state.IsSelected(index)
            ? $"[{Widgets.PrimaryColorMarkup}]{(unicode ? "◉" : "[[x]]")}[/]"
            : $"[{(selectable ? "default" : "grey")}]{(unicode ? "○" : "[[ ]]")}[/]";

        return [new Markup($"{pointer} {checkbox}"), .. cells];
    }

    /// <summary>An action row: its label lined up with the names, then its detail, cut to the terminal's width.</summary>
    private Markup RenderAction(T item, bool isCursor, int pointerWidth, int consoleWidth, bool unicode)
    {
        var cells = columns(item);
        var pointer = isCursor ? $"[{Widgets.PrimaryColorMarkup} bold]{(unicode ? "❯" : ">")}[/]" : " ";

        // The pointer, the space after the pointer column, the label and two spaces before the detail.
        var label = DisplayText.Truncate(cells[0], consoleWidth - 1 - pointerWidth);
        var detail = cells.Count > 1 ? cells[1] : string.Empty;
        var room = consoleWidth - 1 - pointerWidth - label.Length - 2;
        detail = room > 3 ? DisplayText.Truncate(detail, room) : string.Empty;

        var labelStyle = isCursor ? Widgets.HighlightMarkup : $"{Widgets.PrimaryColorMarkup}";
        var line = $"{pointer}{new string(' ', pointerWidth)}[{labelStyle}]{label.EscapeMarkup()}[/]";
        return new Markup(detail.Length > 0 ? $"{line}  [dim]{detail.EscapeMarkup()}[/]" : line);
    }

    private Markup[] RenderExitRow(bool isCursor, int[] widths, bool unicode)
    {
        var pointer = isCursor ? $"[{Widgets.PrimaryColorMarkup} bold]{(unicode ? "❯" : ">")}[/]" : " ";
        var style = isCursor ? Widgets.HighlightMarkup : "dim";
        var icon = unicode ? ExitIcon.Unicode : ExitIcon.Ascii;

        // The label goes in the names column; the other visible columns are empty.
        var empty = widths.Skip(1).Where(width => width > 0).Select(_ => new Markup(string.Empty));
        if (SingleSelect)
        {
            var text = DisplayText.Truncate($"{icon} {ExitLabel}", widths[0]);
            return [new Markup(pointer), new Markup($"[{style}]{text.EscapeMarkup()}[/]"), .. empty];
        }

        var label = DisplayText.Truncate(ExitLabel!, widths[0]);
        return [new Markup($"{pointer} [{(isCursor ? Widgets.PrimaryColorMarkup : "dim")}]{icon.EscapeMarkup()}[/]"), new Markup($"[{style}]{label.EscapeMarkup()}[/]"), .. empty];
    }

    /// <summary>
    /// The key hints, with the keys in bold: <c>↑/↓ move · space select · ...</c>. When they don't fit on one line, the
    /// least needed ones are left out (ctrl+a, tab, then ↑/↓), so the line doesn't wrap.
    /// </summary>
    private Markup RenderKeys(MultiSelectState state, int width)
    {
        var escape = state.Search.Length > 0 ? "clear search" : state.HasExitRow && EscapeChoosesExitRow ? "exit" : SingleSelect ? "back" : "cancel";
        var inSelected = state.Focus == MultiSelectSection.Selected;
        if (inSelected && state.Search.Length == 0)
        {
            escape = "back to list";
        }

        (string Key, string Action)[] keys = SingleSelect
            ? [("↑/↓", "move"), ("enter", "choose"), ("esc", escape)]
            :
        [
            ("↑/↓", "move"),
            ("space", inSelected ? "unselect" : "select"),
            ("ctrl+a", state.Search.Length > 0 ? "select matches" : "select all"),
            .. state.Selected.Count > 0 ? [("tab", inSelected ? "back to list" : "go to selected")] : Array.Empty<(string, string)>(),
            ("enter", "confirm"),
            ("esc", escape)
        ];

        return new Markup(KeyHints.ToMarkup(keys, width, "ctrl+a", "tab", "↑/↓"));
    }

    /// <summary>Underlines the first match of the search in <paramref name="text"/> and escapes the rest.</summary>
    private static string HighlightSearch(string text, string search)
    {
        var start = search.Length == 0 ? -1 : text.IndexOf(search, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return text.EscapeMarkup();
        }

        var before = text[..start].EscapeMarkup();
        var match = text.Substring(start, search.Length).EscapeMarkup();
        var after = text[(start + search.Length)..].EscapeMarkup();
        return $"{before}[underline]{match}[/]{after}";
    }
}
