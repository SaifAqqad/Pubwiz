using Pubwiz.Core.Profiles;
using Pubwiz.Core.Tests.TestHelpers;

namespace Pubwiz.Core.Tests.Profiles;

public sealed class PublishProfileStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    [Fact]
    public void SaveThenList_RoundTripsProfiles()
    {
        var profile = new PublishProfile("Production");
        profile[ProfileProperties.WebPublishMethod] = "ZipDeploy";

        var saved = PublishProfileStore.Save(_temp.Path, profile);
        var listed = PublishProfileStore.List(_temp.Path);

        Assert.Equal(Path.Combine(_temp.Path, "Properties", "PublishProfiles", "Production.pubxml"), saved.FilePath);
        Assert.Equal(["Production"], listed.Select(p => p.Name));
        Assert.Equal(PublishMethod.ZipDeploy, listed[0].Method);
    }

    [Fact]
    public void Save_RefusesToOverwriteByDefault()
    {
        var profile = new PublishProfile("Production");
        PublishProfileStore.Save(_temp.Path, profile);

        Assert.Throws<IOException>(() => PublishProfileStore.Save(_temp.Path, profile));
        PublishProfileStore.Save(_temp.Path, profile, overwrite: true);
    }

    [Fact]
    public void List_SkipsInvalidFiles()
    {
        _temp.CreateFile("Properties/PublishProfiles/Broken.pubxml", "<Project>");

        Assert.Empty(PublishProfileStore.List(_temp.Path));
    }

    [Fact]
    public void Rename_MovesTheProfileAndItsUserFile()
    {
        var profile = new PublishProfile("Staging");
        profile[ProfileProperties.WebPublishMethod] = "ZipDeploy";
        var saved = PublishProfileStore.Save(_temp.Path, profile);
        File.WriteAllText(saved.FilePath + ".user", "<Project />");

        var renamed = PublishProfileStore.Rename(saved, "Pre/production");

        var folder = PublishProfileStore.GetProfilesFolder(_temp.Path);
        Assert.Equal("Pre_production", renamed.Name);
        Assert.Equal(Path.Combine(folder, "Pre_production.pubxml"), renamed.FilePath);
        Assert.Equal(["Pre_production.pubxml", "Pre_production.pubxml.user"], Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        Assert.Equal(PublishMethod.ZipDeploy, PublishProfileStore.List(_temp.Path).Single().Method);
    }

    [Fact]
    public void Rename_RefusesTheNameOfAnotherProfile()
    {
        var staging = PublishProfileStore.Save(_temp.Path, new PublishProfile("Staging"));
        PublishProfileStore.Save(_temp.Path, new PublishProfile("Production"));

        Assert.Throws<IOException>(() => PublishProfileStore.Rename(staging, "Production"));
        Assert.Equal(["Production", "Staging"], PublishProfileStore.List(_temp.Path).Select(p => p.Name));
    }

    [Fact]
    public void Rename_CanChangeOnlyTheCase()
    {
        var saved = PublishProfileStore.Save(_temp.Path, new PublishProfile("staging"));

        PublishProfileStore.Rename(saved, "Staging");

        Assert.Equal(["Staging"], PublishProfileStore.List(_temp.Path).Select(p => p.Name));
    }

    [Fact]
    public void Delete_RemovesTheProfileAndItsUserFile()
    {
        var saved = PublishProfileStore.Save(_temp.Path, new PublishProfile("Staging"));
        PublishProfileStore.Save(_temp.Path, new PublishProfile("Production"));
        File.WriteAllText(saved.FilePath + ".user", "<Project />");

        PublishProfileStore.Delete(saved);

        Assert.Equal(["Production.pubxml"], Directory.GetFiles(PublishProfileStore.GetProfilesFolder(_temp.Path)).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("my-site - Web Deploy", "my-site - Web Deploy")]
    [InlineData("a/b:c", "a_b_c")]
    [InlineData("  ", "Profile")]
    public void ToValidName_ReplacesInvalidCharacters(string name, string expected)
    {
        Assert.Equal(expected, PublishProfileStore.ToValidName(name));
    }

    public void Dispose() => _temp.Dispose();
}
