using FluentAssertions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Tests.Helpers;
using Xunit;

namespace SpazaSure.Tests.Features;

/// <summary>The app build numbers admins set so older apps are asked to update.</summary>
public class AppUpdateSettingsTests
{
    [Fact]
    public async Task BuildNumbers_AreSavedAndLoaded()
    {
        using var db = DbContextHelper.CreateInMemoryDb();
        await PlatformSettingsStore.SaveAsync(db, new PlatformRules { LatestAppBuild = 32, MinimumAppBuild = 28, AppUpdateMessage = " Kwazi got smarter " });

        var rules = await PlatformSettingsStore.LoadAsync(db);

        rules.LatestAppBuild.Should().Be(32);
        rules.MinimumAppBuild.Should().Be(28);
        rules.AppUpdateMessage.Should().Be("Kwazi got smarter");
    }

    [Fact]
    public void TheMinimum_CantBeNewerThanTheLatest() =>
        new PlatformRules { LatestAppBuild = 30, MinimumAppBuild = 31 }.Validate().Should().Contain("minimum");

    [Fact]
    public void ByDefault_NobodyIsAskedToUpdate()
    {
        var rules = new PlatformRules();
        rules.LatestAppBuild.Should().Be(0);
        rules.MinimumAppBuild.Should().Be(0);
        rules.Validate().Should().BeNull();
    }
}
