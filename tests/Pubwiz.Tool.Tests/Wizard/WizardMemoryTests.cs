using Pubwiz.Core.Discovery;
using Pubwiz.Core.Profiles;
using Pubwiz.Tool.Wizard;

namespace Pubwiz.Tool.Tests.Wizard;

public class WizardMemoryTests
{
    private static ProjectInfo Project(string name) =>
        new() { Name = name, FilePath = Path.Combine(Path.GetTempPath(), name, $"{name}.csproj"), Kind = ProjectKind.Web };

    [Fact]
    public void RemembersTheLastAnswerOfTheProjectList()
    {
        var memory = new WizardMemory();

        memory.RememberProjects([Project("Api"), Project("Web")], Project("Web"));
        memory.RememberProjects([Project("Api")], Project("Worker"));

        Assert.True(memory.WasSelected(Project("Api")));
        Assert.False(memory.WasSelected(Project("Web")));
        Assert.True(memory.WasHighlighted(Project("Worker")));
    }

    [Fact]
    public void RemembersProfilesAndOrders_AndNewProjectsStartInTheFirstStep()
    {
        var memory = new WizardMemory();
        var profile = new PublishProfile("Prod");
        memory.RememberProfile(Project("Api"), profile);
        memory.RememberOrders(new PublishBatch([
            new PublishSelection(Project("Api"), profile) { Order = 2 },
            new PublishSelection(Project("Web"), profile) { Order = 1 }
        ]));

        Assert.Same(profile, memory.ProfileOf(Project("Api")));
        Assert.Null(memory.ProfileOf(Project("Worker")));
        Assert.Equal([2, 1, 1], new[] { "Api", "Web", "Worker" }.Select(name => memory.OrderOf(Project(name))));
    }
}
