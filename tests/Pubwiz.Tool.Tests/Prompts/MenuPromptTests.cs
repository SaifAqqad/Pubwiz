using Pubwiz.Tool.Prompts;
using Spectre.Console;
using Spectre.Console.Testing;

namespace Pubwiz.Tool.Tests.Prompts;

public class MenuPromptTests
{
    /// <summary>Profiles have "Edit name" and "Delete" options; the other rows have none.</summary>
    private static MenuPrompt<string> CreatePrompt(string? escapeResult = null) =>
        new("Pick a profile", ["Staging", "Production", "Create"], item => item)
        {
            Options = item => item == "Create" ? [] : [$"Edit name {item}", $"Delete {item}"],
            EscapeResult = escapeResult
        };

    private static TestConsole CreateConsole()
    {
        var console = new TestConsole().Interactive();
        console.Profile.Height = 30;
        return console;
    }

    private static Task<string> ShowAsync(TestConsole console, MenuPrompt<string>? prompt = null) =>
        (prompt ?? CreatePrompt()).ShowAsync(console, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Enter_ChoosesTheHighlightedItem()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.DownArrow);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Production", await ShowAsync(console));
    }

    [Fact]
    public async Task RightArrow_MovesToTheItemsOptions()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.DownArrow);
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Delete Production", await ShowAsync(console));
    }

    [Fact]
    public async Task RightArrow_StopsAtTheLastOption()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.LeftArrow);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Edit name Staging", await ShowAsync(console));
    }

    [Fact]
    public async Task RightArrow_DoesNothingOnAnItemWithoutOptions()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.End);
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Create", await ShowAsync(console));
    }

    [Fact]
    public async Task MovingToAnotherItem_ClosesTheOptions()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.DownArrow);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Production", await ShowAsync(console));
    }

    [Fact]
    public async Task Escape_ClosesTheOptionsBeforeGoingBack()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.RightArrow);
        console.Input.PushKey(ConsoleKey.Escape);
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Staging", await ShowAsync(console, CreatePrompt(escapeResult: "Back")));
    }

    [Fact]
    public async Task Escape_PicksTheEscapeResult()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.Escape);

        Assert.Equal("Back", await ShowAsync(console, CreatePrompt(escapeResult: "Back")));
    }

    [Fact]
    public async Task Escape_CancelsWithoutAnEscapeResult()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.Escape);

        await Assert.ThrowsAsync<PromptCancelledException>(() => ShowAsync(console));
    }

    [Fact]
    public async Task Typing_SearchesAndHighlightsTheFirstMatch()
    {
        var console = CreateConsole();
        console.Input.PushText("prod");
        console.Input.PushKey(ConsoleKey.Enter);

        Assert.Equal("Production", await ShowAsync(console));
    }

    [Fact]
    public async Task StartsOnTheInitialCursor()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.Enter);
        var prompt = new MenuPrompt<string>("Pick a profile", ["Staging", "Production"], item => item) { IsInitialCursor = item => item == "Production" };

        Assert.Equal("Production", await ShowAsync(console, prompt));
    }

    [Fact]
    public async Task TheHighlightedItemShowsItsOptions()
    {
        var console = CreateConsole();
        console.Input.PushKey(ConsoleKey.Enter);

        await ShowAsync(console);

        Assert.Contains("Edit name Staging", console.Output);
        Assert.DoesNotContain("Edit name Production", console.Output);
    }
}
