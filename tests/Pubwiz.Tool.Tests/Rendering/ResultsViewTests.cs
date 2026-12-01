using Pubwiz.Core.Discovery;
using Pubwiz.Core.Presets;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Tool.Rendering;
using Pubwiz.Tool.Wizard;
using Spectre.Console.Testing;

namespace Pubwiz.Tool.Tests.Rendering;

public sealed class ResultsViewTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pubwiz-tests").FullName;

    private string PresetPath => Path.Combine(_folder, PresetFile.FileName);

    private static readonly ConsoleKeyInfo Down = new('\0', ConsoleKey.DownArrow, shift: false, alt: false, control: false);

    [Fact]
    public void ShowMenu_SavesWhatWasPublishedAsAPreset_Once()
    {
        var console = new TestConsole().Interactive();
        console.Input.PushKey(Down); // Save as a preset
        console.Input.PushKey(ConsoleKey.Enter);
        console.Input.PushTextWithEnter("release");
        console.Input.PushKey(ConsoleKey.Enter); // Exit

        Show(console, Batch());

        var preset = PresetFile.Load(PresetPath).Presets["release"];
        Assert.Equal([2, 1], preset.Projects.Select(p => p.Order!.Value));
        Assert.Equal(("Debug", 2, "linux", "arm64"), (preset.Configuration, preset.Parallel!.Value, preset.Os, preset.Arch));
        Assert.Equal("Api/Api.csproj", preset.Projects[0].Path.Replace('\\', '/'));
    }

    [Fact]
    public void ShowMenu_ForAPreset_DoesntOfferToSaveIt()
    {
        var console = new TestConsole().Interactive();
        console.Input.PushKey(ConsoleKey.Enter); // Exit

        Show(console, Batch() with { Preset = new PresetSource("release", PresetPath) });

        Assert.Contains("Export the full logs", console.Output);
        Assert.DoesNotContain("Save as a preset", console.Output);
    }

    [Fact]
    public void ShowMenu_WithAnInvalidPresetFile_SaysSoAndStaysOpen()
    {
        File.WriteAllText(PresetPath, "not json");
        var console = new TestConsole().Interactive();
        console.Input.PushKey(Down);
        console.Input.PushKey(ConsoleKey.Enter);
        console.Input.PushKey(ConsoleKey.Enter); // Exit

        Show(console, Batch());

        Assert.Contains("not a valid preset file", console.Output);
    }

    private void Show(TestConsole console, PublishBatch batch) =>
        new ResultsView(console, new PresetPage(console, null!)).ShowMenu([], batch, PresetPath);

    private PublishBatch Batch() => new(
        [
            new PublishSelection(Project("Api"), new PublishProfile("Prod")) { Order = 2 },
            new PublishSelection(Project("Web"), new PublishProfile("Prod")) { Order = 1 }
        ], Configuration: "Debug", Parallel: 2, Os: PublishOs.Linux, Architecture: "arm64");

    private ProjectInfo Project(string name) => new() { Name = name, FilePath = Path.Combine(_folder, name, $"{name}.csproj"), Kind = ProjectKind.Web };

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
