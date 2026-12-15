using CloudShell.ControlPlane.Providers;

namespace CloudShell.ResourceModel.Tests;

public sealed class ContainerCommandDiagnosticsTests
{
    [Theory]
    [InlineData("-e", "IDENTITY_SECRET=credential-value")]
    [InlineData("--env", "IDENTITY_SECRET=credential-value")]
    [InlineData("--env=IDENTITY_SECRET=credential-value", "--rm")]
    public void RedactsEnvironmentValuesInCommandsAndEchoedErrors(string option, string argument)
    {
        string[] arguments = ["run", option, argument, "image"];
        var diagnostic = $"docker {string.Join(' ', arguments)} failed: credential-value";

        var result = ContainerCommandDiagnostics.RedactEnvironmentValues(arguments, diagnostic);

        Assert.DoesNotContain("credential-value", result);
        Assert.Contains("IDENTITY_SECRET=[redacted]", result);
        Assert.EndsWith("failed: [redacted]", result);
    }

    [Fact]
    public void FormattingRetainsArgumentNamesWhenValuesAreShort()
    {
        Assert.Equal("run -e PORT=[redacted] --env=REPLICA=[redacted] image-v1",
            ContainerCommandDiagnostics.FormatArguments(
                ["run", "-e", "PORT=8080", "--env=REPLICA=1", "image-v1"]));
    }

    [Fact]
    public void PreservesDiagnosticsWithoutEnvironmentAssignments()
    {
        Assert.Equal("publish failed", ContainerCommandDiagnostics.RedactEnvironmentValues(
            ["publish", "project.csproj"], "publish failed"));
    }
}
