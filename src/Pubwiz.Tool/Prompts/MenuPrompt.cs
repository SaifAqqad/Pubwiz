using Pubwiz.Tool.Rendering;
using Spectre.Console.Rendering;

namespace Pubwiz.Tool.Prompts;

/// <summary>
/// A list to pick one item from, like <see cref="Questions.Menu{T}"/>, where an item can have options of its own
/// (e.g. a profile's "Edit name" and "Delete"). The options are shown next to the highlighted item and reached with ←/→.
/// </summary>
/// <remarks>
/// Spectre's <see cref="SelectionPrompt{T}"/> can't react to ←/→, so this is a prompt of its own.
/// Keys: ↑/↓ move, PgUp/PgDn/Home/End jump, →/← move between the item and its options, Enter chooses the item (or the
/// option), typing searches, Backspace edits the search, and Esc clears the search, then leaves the options, then picks
/// <see cref="EscapeResult"/> (or throws <see cref="PromptCancelledException"/> without one).
/// </remarks>
/// <param name="title">The title, as markup.</param>
/// <param name="items">The items, in display order.</param>
/// <param name="describe">How an item (or an option) is listed, as markup on one line.</param>
public sealed class MenuPrompt<T>(string title, IReadOnlyList<T> items, Func<T, string> describe) : IPrompt<T>
    where T : class
{
    /// <summary>Rows used besides the items: the title, the search, "↑ more", "↓ more", the key hints and a free line below.</summary>
    private const int ChromeHeight = 6;

    /// <summary>The most items shown at once; fewer when the terminal is short.</summary>
    public int MaxPageSize { get; init; } = 15;

    /// <summary>
    /// The options of an item, shown after it while it's highlighted. Choosing one returns the option instead of the item.
    /// None by default.
    /// </summary>
    public Func<T, IReadOnlyList<T>> Options { get; init; } = _ => [];

    /// <summary>The item the cursor starts on (the first match); the first one by default.</summary>
    public Func<T, bool> IsInitialCursor { get; init; } = _ => false;

    /// <summary>What Esc picks, e.g. a "Back" item. Without it, Esc throws <see cref="PromptCancelledException"/>.</summary>
    public T? EscapeResult { get; init; }

    /// <summary>Where the cursor is on the highlighted row: 0 on the item itself, 1 on its first option, and so on.</summary>
    private int _option;

    public T Show(IAnsiConsole console) => ShowAsync(console, CancellationToken.None).GetAwaiter().GetResult();

    public async Task<T> ShowAsync(IAnsiConsole console, CancellationToken cancellationToken)
    {
        var searchTexts = items.Select(item => Markup.Remove(describe(item))).ToList();
        var pageSize = Math.Clamp(console.Profile.Height - ChromeHeight, 1, MaxPageSize);
        var state = new MultiSelectState(searchTexts, selectable: items.Select(_ => true).ToList(), pageSize,
            cursorItem: Enumerable.Range(0, items.Count).Cast<int?>().FirstOrDefault(i => IsInitialCursor(items[i!.Value])));
        _option = 0;

        console.Cursor.Hide();
        try
        {
            return await console.Live(Render(state, console)).AutoClear(true).StartAsync(async context =>
            {
                // A live display draws nothing until it's refreshed, so show the list before waiting for a key.
                context.Refresh();

                while (true)
                {
                    if (await console.Input.ReadKeyAsync(intercept: true, cancellationToken) is { } key && HandleKey(key, state) is { } result)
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

    /// <returns>The answer once the prompt is done, otherwise <c>null</c>.</returns>
    private T? HandleKey(ConsoleKeyInfo key, MultiSelectState state)
    {
        var highlighted = state.CursorItem;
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
            case ConsoleKey.RightArrow when highlighted is { } item:
                _option = Math.Min(_option + 1, Options(items[item]).Count);
                break;
            case ConsoleKey.LeftArrow:
                _option = Math.Max(_option - 1, 0);
                break;
            case ConsoleKey.Backspace when state.Search.Length > 0:
                state.SetSearch(state.Search[..^1]);
                break;
            case ConsoleKey.Enter when highlighted is { } item:
                return _option == 0 ? items[item] : Options(items[item])[_option - 1];
            case ConsoleKey.Escape when state.Search.Length > 0:
                state.SetSearch(string.Empty);
                break;
            case ConsoleKey.Escape when _option > 0:
                _option = 0;
                break;
            case ConsoleKey.Escape:
                return EscapeResult ?? throw new PromptCancelledException();
            default:
                if (!char.IsControl(key.KeyChar) && (key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) == 0)
                {
                    state.SetSearch(state.Search + key.KeyChar);
                }

                break;
        }

        // The options belong to the row they were opened on.
        if (state.CursorItem != highlighted)
        {
            _option = 0;
        }

        return null;
    }

    private Rows Render(MultiSelectState state, IAnsiConsole console)
    {
        var width = console.Profile.Width;
        var unicode = console.Profile.Capabilities.Unicode;
        var rows = new List<IRenderable> { new Markup(title), RenderSearch(state) };

        rows.Add(state.Offset > 0 ? new Markup("[dim]  ↑ more[/]") : Text.Empty);
        if (state.VisibleItems.Count == 0)
        {
            rows.Add(new Markup($"[dim]  Nothing matches '{state.Search.EscapeMarkup()}'[/]"));
        }

        var lastRow = Math.Min(state.Offset + state.ListPageSize, state.VisibleItems.Count);
        for (var row = state.Offset; row < lastRow; row++)
        {
            rows.Add(new Markup(RenderItem(state.VisibleItems[row], isCursor: row == state.Cursor, console, width, unicode)));
        }

        rows.Add(lastRow < state.VisibleItems.Count ? new Markup("[dim]  ↓ more[/]") : Text.Empty);
        rows.Add(RenderKeys(state, width));
        return new Rows(rows);
    }

    private static Markup RenderSearch(MultiSelectState state) => state.Search.Length == 0
        ? new Markup("[dim]  Type to search[/]")
        : new Markup($"  [bold]Search:[/] [{Widgets.PrimaryColorMarkup}]{state.Search.EscapeMarkup()}[/]");

    /// <summary>
    /// A row: the pointer, then the item, cut to fit. The highlighted row also shows the item's options after it, each
    /// as a bar while the cursor is on it.
    /// </summary>
    private string RenderItem(int index, bool isCursor, IAnsiConsole console, int width, bool unicode)
    {
        var pointer = isCursor ? $"[{Widgets.PrimaryColorMarkup} bold]{(unicode ? "❯" : ">")}[/] " : "  ";
        var options = isCursor
            ? string.Concat(Options(items[index]).Select((option, i) => "  " + RenderOption(option, isOn: _option == i + 1)))
            : string.Empty;

        // The pointer, the options and the last column, which is left empty so the line never wraps.
        var room = width - 2 - Markup.Remove(options).Length - 1;
        var text = DisplayText.TruncateMarkup(console, describe(items[index]), room);
        if (isCursor && _option == 0)
        {
            text = $"[{Widgets.HighlightMarkup}]{text}[/]";
        }

        return pointer + text + options;
    }

    /// <summary>An option with a space on each side, so it's the same width whether it's a bar or dimmed text.</summary>
    private string RenderOption(T option, bool isOn)
    {
        var text = Markup.Remove(describe(option)).EscapeMarkup();
        return isOn ? $"[{Widgets.HighlightMarkup}] {text} [/]" : $"[dim] {text} [/]";
    }

    /// <summary>The key hints: <c>↑/↓ move · ←/→ options · enter choose · esc back</c>, the options only when the row has some.</summary>
    private Markup RenderKeys(MultiSelectState state, int width)
    {
        var hasOptions = state.CursorItem is { } item && Options(items[item]).Count > 0;
        var escape = state.Search.Length > 0 ? "clear search"
            : _option > 0 ? "close options"
            : EscapeResult is null ? "cancel"
            : "back";

        (string Key, string Action)[] keys =
        [
            ("↑/↓", "move"),
            .. hasOptions ? [("←/→", "options")] : Array.Empty<(string, string)>(),
            ("enter", "choose"),
            ("esc", escape)
        ];

        return new Markup(KeyHints.ToMarkup(keys, width, "↑/↓"));
    }
}
