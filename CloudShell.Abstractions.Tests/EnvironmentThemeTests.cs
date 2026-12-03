using CloudShell.Configuration;
using CloudShell.Hosting;
using CloudShell.Hosting.Shell;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;

namespace CloudShell.Abstractions.Tests;

public sealed class EnvironmentThemeTests
{
    [Fact]
    public void ConfigurationRoundTripsSettingsAndIndependentModes()
    {
        var expected = new CloudShellEnvironmentOptions { DisplayName = "Team development" };
        expected.Settings["team.documentation"] = "/team/docs";
        expected.Theme.Light["topbar-background"] = "#123456";
        expected.Theme.Dark["topbar-background"] = "#abcdef";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(expected.ToConfiguration()).Build();
        var actual = configuration.GetSection(CloudShellEnvironmentOptions.SectionName).Get<CloudShellEnvironmentOptions>()!;
        actual.Validate();
        Assert.Equal(expected.DisplayName, actual.DisplayName);
        Assert.Equal("/team/docs", actual.Settings["team.documentation"]);
        Assert.Contains("--cloudshell-topbar-background:light-dark(#123456,#abcdef)", EnvironmentThemeStyles.Create(actual.Theme));
    }

    [Fact]
    public void OneModeColorAppliesToBothWithoutSelfReferentialFallback()
    {
        var theme = new CloudShellEnvironmentTheme();
        theme.Dark["page"] = "#112233";
        Assert.Equal(":root{--cloudshell-page:light-dark(#112233,#112233);}", EnvironmentThemeStyles.Create(theme));
    }

    [Theory]
    [InlineData("topbar-background", "red;display:none")]
    [InlineData("topbar-background", "</style><script>alert(1)</script>")]
    [InlineData("unknown", "#112233")]
    public void RejectsUnsupportedOrUnsafeColorValues(string token, string value)
    {
        var theme = new CloudShellEnvironmentTheme();
        theme.Light[token] = value;
        Assert.Throws<ArgumentException>(() => EnvironmentThemeStyles.Create(theme));
    }

    [Theory]
    [InlineData("https://example.com/theme.css")]
    [InlineData("//example.com/theme.css")]
    [InlineData("/../theme.css")]
    [InlineData("/%2e%2e/theme.css")]
    public void RejectsNonLocalOrAmbiguousAssets(string path) =>
        Assert.Throws<ArgumentException>(() => new CloudShellEnvironmentOptions { Theme = new() { StyleSheetPath = path } }.Validate());

    [Fact]
    public void HostBuilderMergesOnlyExplicitEnvironmentSettings()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CloudShell:Environment:Settings:team.name"] = "Platform",
            ["Shell:ApplicationName"] = "Existing name"
        });
        builder.ConfigureCloudShellEnvironment(environment =>
        {
            environment.DisplayName = "Local";
            environment.Theme.LogoPath = "/branding/logo.svg";
        });
        Assert.Equal("Platform", builder.Configuration["CloudShell:Environment:Settings:team.name"]);
        Assert.Equal("Existing name", builder.Configuration["Shell:ApplicationName"]);
        Assert.Equal("Local", builder.Configuration["CloudShell:Environment:DisplayName"]);
    }
}
