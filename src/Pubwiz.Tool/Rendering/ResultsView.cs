using Pubwiz.Core.Publishing;
using Pubwiz.Core.Reporting;
using Pubwiz.Tool.Infrastructure;
using Pubwiz.Tool.Wizard;

namespace Pubwiz.Tool.Rendering;

/// <summary>
/// The table shown after publishing, and the follow-up menu (save as a preset, export logs and reports).
/// </summary>
public sealed class ResultsView(IAnsiConsole console, PresetPage presets)
{
    /// <summary>The options in the menu shown after publishing.</summary>
    private enum MenuChoice
    {
        Exit,
        SaveAsPreset,
        ExportLogs,
        ExportJson,
        ExportCsv
    }

    public void WriteResults(IReadOnlyList<PublishJob> jobs)
    {
        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderStyle(new Style(Widgets.PrimaryColor, decoration: Decoration.Dim))
            .AddColumns("Project", "Profile", "Status", "Duration", "Result");

        foreach (var job in jobs)
        {
            var result = job.Status == JobStatus.Succeeded && job.Result is { } location ? DescribeResult(location) : (job.Error ?? string.Empty).EscapeMarkup();
            table.AddRow(
                job.Request.Project.Name.EscapeMarkup(),
                job.Request.Profile.Name.EscapeMarkup(),
                StatusIcons.JobStatusText(job.Status),
                StatusIcons.FormatDuration(job.Duration),
                result);
        }

        console.Write(table);
    }

    /// <summary>
    /// Output folders, files and site URLs are links. A single produced file (zip, tarball) shows its full path,
    /// so it's clear where it ended up; folders are shortened.
    /// </summary>
    private static string DescribeResult(string location) =>
        File.Exists(location) ? DisplayText.Link(location, text: location) : DisplayText.Link(location);

    /// <summary>Offers to save the batch as a preset (unless it's one already) and to export logs and reports, until the user picks Exit.</summary>
    /// <param name="jobs">The finished jobs.</param>
    /// <param name="batch">What was published.</param>
    /// <param name="presetFilePath">Where a preset is saved.</param>
    public void ShowMenu(IReadOnlyList<PublishJob> jobs, PublishBatch batch, string presetFilePath)
    {
        var canSavePreset = batch.Preset is null;
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");

        while (true)
        {
            var choice = console.Pick(Questions.Menu<MenuChoice>("What next?")
                .AddChoices(Enum.GetValues<MenuChoice>().Where(c => c != MenuChoice.SaveAsPreset || canSavePreset))
                .AddCancelResult(MenuChoice.Exit)
                .UseConverter(Describe));

            switch (choice)
            {
                case MenuChoice.SaveAsPreset:
                    canSavePreset = !TrySavePreset(batch, presetFilePath);
                    break;

                case MenuChoice.ExportLogs:
                    var folder = AskForPath("Folder for the log files", $"pubwiz-logs-{timestamp}");
                    var files = PublishExporter.WriteLogs(jobs, folder);
                    console.MarkupLine($"Wrote {files.Count} log file(s) to [{Widgets.PrimaryColorMarkup}]{DisplayText.Link(folder)}[/]");
                    break;

                case MenuChoice.ExportJson:
                    var jsonPath = AskForPath("Report file", $"pubwiz-report-{timestamp}.json");
                    PublishExporter.WriteJsonReport(jobs, jsonPath);
                    console.MarkupLine($"Wrote [{Widgets.PrimaryColorMarkup}]{DisplayText.Link(jsonPath)}[/]");
                    break;

                case MenuChoice.ExportCsv:
                    var csvPath = AskForPath("Report file", $"pubwiz-report-{timestamp}.csv");
                    PublishExporter.WriteCsvReport(jobs, csvPath);
                    console.MarkupLine($"Wrote [{Widgets.PrimaryColorMarkup}]{DisplayText.Link(csvPath)}[/]");
                    break;

                default:
                    return;
            }
        }
    }

    /// <returns><c>true</c> when it was saved. A file that can't be read or written is reported, so the menu stays open.</returns>
    private bool TrySavePreset(PublishBatch batch, string presetFilePath)
    {
        try
        {
            return presets.Save(batch, presetFilePath) is not null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            console.Write(Widgets.Error(ex.Message));
            console.WriteLine();
            return false;
        }
    }

    private string AskForPath(string question, string defaultValue)
    {
        var answer = console.Ask(question, defaultValue: defaultValue);
        return UserPath.ToFullPath(answer);
    }

    private static string Describe(MenuChoice choice) => choice switch
    {
        MenuChoice.SaveAsPreset => "Save as a preset",
        MenuChoice.ExportLogs => "Export the full logs",
        MenuChoice.ExportJson => "Export a report (JSON)",
        MenuChoice.ExportCsv => "Export a report (CSV)",
        _ => "Exit"
    };
}
