using CloudShell.Abstractions.ControlPlane;
using CloudShell.Cli;
using CloudShell.ResourceModel;

namespace CloudShell.Cli.Tests;

public sealed class CommandLineParserTests
{
    [Fact]
    public void LifecycleHistoryIncludesEarlierFailuresAndKeepsLatestAttemptFirst()
    {
        var list = Assert.IsType<LifecycleCommand>(CommandLineParser.Parse(["lifecycle", "list", "--history"]));
        Assert.True(list.History);
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(["lifecycle", "retry", Guid.NewGuid().ToString(), "--history"]));
        var now = DateTimeOffset.UtcNow;
        PreparationAttempt[] attempts =
        [
            new(Guid.NewGuid(), 3, PreparationTrigger.Retry, now, now, PreparationOutcome.Succeeded, 0)
                { RetryAudit = new(new string('A', 64), Guid.NewGuid()) },
            new(Guid.NewGuid(), 2, PreparationTrigger.Registration, now, null, PreparationOutcome.Unconfirmed, null),
            new(Guid.NewGuid(), 1, PreparationTrigger.Registration, now, now, PreparationOutcome.NonZeroExit, 42)
        ];
        var summary = string.Join("\n", LifecycleCommand.DescribeAttempts(attempts, false));
        Assert.Contains("manual retry", summary);
        Assert.Contains($"Initiator fingerprint {attempts[0].RetryAudit!.Actor}", summary);
        Assert.Contains($"Access audit event {attempts[0].RetryAudit!.AuditEventId:D}", summary);
        Assert.DoesNotContain("Initiator not recorded", summary);
        var legacy = attempts[0] with { RetryAudit = null };
        Assert.Contains("  Initiator not recorded", LifecycleCommand.DescribeAttempts([legacy], true));
        Assert.DoesNotContain("exit code 42", summary);
        var history = string.Join("\n", LifecycleCommand.DescribeAttempts(attempts, true));
        Assert.Contains(attempts[2].AttemptId.ToString("N"), history);
        Assert.Contains("registration retry", history);
        Assert.Contains("unconfirmed", history);
        Assert.Contains("exit code 42", history);
        Assert.True(history.IndexOf("#3", StringComparison.Ordinal) < history.IndexOf("#1", StringComparison.Ordinal));
    }

    [Fact]
    public void LifecycleCommandsBindOneEventAtTheSelectedDestination()
    {
        var id = Guid.NewGuid();
        var list = Assert.IsType<LifecycleCommand>(CommandLineParser.Parse(["lifecycle", "list"]));
        Assert.Null(list.EventId);
        var retry = Assert.IsType<LifecycleCommand>(CommandLineParser.Parse(
            ["lifecycle", "retry", id.ToString("N"), "--control-plane", "https://team.example"]));
        Assert.Equal(id, retry.EventId);
        Assert.Equal("team.example", retry.Destination!.Host);
    }

    [Theory]
    [InlineData("retry")]
    [InlineData("retry tenant")]
    [InlineData("retry 00000000-0000-0000-0000-000000000000")]
    [InlineData("list --script external")]
    [InlineData("list --control-plane http://example.test")]
    [InlineData("list --control-plane https://user@example.test")]
    public void LifecycleRejectsUnsafeRequests(string args) =>
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(("lifecycle " + args).Split(' ')));

    [Theory]
    [InlineData("blob list orders")]
    [InlineData("blob list orders --endpoint http://storage.example.test")]
    [InlineData("blob list orders --endpoint https://user@storage.example.test")]
    [InlineData("blob delete orders key --endpoint https://storage.example.test --if-match *")]
    [InlineData("blob upload orders key --endpoint https://storage.example.test")]
    [InlineData("blob list orders --endpoint https://storage.example.test --bearer-token bad")]
    public void BlobCommandsRequireAnExplicitSafeDestination(string arguments) =>
        Assert.Throws<CliUsageException>(() => CommandLineParser.Parse(arguments.Split(' ')));


    [Theory]
    [InlineData("run --help")]
    [InlineData("run app.yaml -h")]
    [InlineData("resource show --help")]
    [InlineData("resource action execute app:test start -h")]
    [InlineData("host names add --help")]
    public void Parse_HelpFlagAfterCommand_ReturnsHelpWithoutExecuting(string arguments)
    {
        Assert.IsType<HelpCommand>(CommandLineParser.Parse(arguments.Split(' ')));
    }

    [Fact]
    public void Parse_HelpAsResourceId_RemainsPositional()
    {
        var command = Assert.IsType<ResourceShowCommand>(CommandLineParser.Parse(["resource", "show", "help"]));
        Assert.Equal("help", command.ResourceId);
    }

    [Fact]
    public void Parse_Run_UsesYamlAndForegroundDevelopmentHostDefaults()
    {
        var command = Assert.IsType<RunCommand>(
            CommandLineParser.Parse(["run"]));

        Assert.Equal("cloudshell.yaml", command.TemplatePath);
        Assert.Equal(".cloudshell", command.DataDirectory);
        Assert.Equal(new Uri("http://127.0.0.1:5112"), command.Url);
        Assert.Null(command.HostProject);
        Assert.Null(command.HostSettingsPath);
        Assert.Equal(ResourceDefinitionApplyMode.CreateOrUpdate, command.Mode);
    }

    [Fact]
    public void Parse_Run_ReadsTemplateAndHostOptions()
    {
        var command = Assert.IsType<RunCommand>(
            CommandLineParser.Parse(
            [
                "run",
                "app.yaml",
                "--host-project",
                "Host/Host.csproj",
                "--data-dir",
                ".state",
                "--host-settings",
                "hostsettings.json",
                "--url",
                "http://localhost:5200",
                "--mode",
                "create-only"
            ]));

        Assert.Equal("app.yaml", command.TemplatePath);
        Assert.Equal("Host/Host.csproj", command.HostProject);
        Assert.Equal(".state", command.DataDirectory);
        Assert.Equal("hostsettings.json", command.HostSettingsPath);
        Assert.Equal(new Uri("http://localhost:5200"), command.Url);
        Assert.Equal(ResourceDefinitionApplyMode.CreateOnly, command.Mode);
    }

    [Fact]
    public void Parse_ControlPlaneStart_UsesDefaults()
    {
        var command = Assert.IsType<ControlPlaneStartCommand>(
            CommandLineParser.Parse(["control-plane", "start"]));

        Assert.Equal(".cloudshell", command.StateDirectory);
        Assert.Equal(new Uri("http://127.0.0.1:5097"), command.Url);
        Assert.Null(command.HostProject);
        Assert.Null(command.DataDirectory);
        Assert.Null(command.BearerToken);
        Assert.False(command.NoBuild);
        Assert.Equal(60, command.TimeoutSeconds);
    }

    [Fact]
    public void Parse_TemplateApply_UsesRecordedDaemonByDefault()
    {
        var command = Assert.IsType<TemplateApplyCommand>(
            CommandLineParser.Parse(["template", "apply", "template.yaml"]));

        Assert.Equal("template.yaml", command.TemplatePath);
        Assert.Equal(".cloudshell", command.StateDirectory);
        Assert.Null(command.ControlPlaneUrl);
        Assert.Null(command.BearerToken);
        Assert.False(command.StartControlPlane);
        Assert.Null(command.DataDirectory);
        Assert.Equal(ResourceDefinitionApplyMode.CreateOrUpdate, command.Mode);
    }

    [Fact]
    public void Parse_ControlPlaneStart_ReadsDataDirectory()
    {
        var command = Assert.IsType<ControlPlaneStartCommand>(
            CommandLineParser.Parse(
            [
                "control-plane",
                "start",
                "--host-project",
                "Host/CloudShell.Host.csproj",
                "--data-dir",
                ".cloudshell/data"
            ]));

        Assert.Equal("Host/CloudShell.Host.csproj", command.HostProject);
        Assert.Equal(".cloudshell/data", command.DataDirectory);
    }

    [Fact]
    public void Parse_TemplateApply_SupportsRemoteControlPlaneAndMode()
    {
        var command = Assert.IsType<TemplateApplyCommand>(
            CommandLineParser.Parse(
            [
                "template",
                "apply",
                "template.yaml",
                "--control-plane",
                "https://control-plane.example.com",
                "--bearer-token",
                "token-value",
                "--data-dir",
                ".cloudshell/data",
                "--mode",
                "update-existing"
            ]));

        Assert.Equal(new Uri("https://control-plane.example.com"), command.ControlPlaneUrl);
        Assert.Equal("token-value", command.BearerToken);
        Assert.Equal(".cloudshell/data", command.DataDirectory);
        Assert.Equal(ResourceDefinitionApplyMode.UpdateExisting, command.Mode);
    }

    [Fact]
    public void Parse_UnknownOption_ThrowsUsageException()
    {
        Assert.Throws<CliUsageException>(() =>
            CommandLineParser.Parse(["control-plane", "status", "--wat"]));
    }

    [Fact]
    public void Parse_ResourceActionExecute_ReadsActionOptions()
    {
        var command = Assert.IsType<ResourceActionExecuteCommand>(
            CommandLineParser.Parse(
            [
                "resource",
                "action",
                "execute",
                "application:api",
                "start",
                "--start-dependencies"
            ]));

        Assert.Equal("application:api", command.ResourceId);
        Assert.Equal("start", command.ActionId);
        Assert.True(command.StartDependencies);
    }

    [Fact]
    public void Parse_ResourceShow_ReadsTargetOptions()
    {
        var command = Assert.IsType<ResourceShowCommand>(
            CommandLineParser.Parse(
            [
                "resource",
                "show",
                "application:api",
                "--control-plane",
                "https://control-plane.example.com",
                "--bearer-token",
                "token-value"
            ]));

        Assert.Equal("application:api", command.ResourceId);
        Assert.Equal(new Uri("https://control-plane.example.com"), command.ControlPlaneUrl);
        Assert.Equal("token-value", command.BearerToken);
    }

    [Fact]
    public void Parse_HostNamesAdd_ReadsHostsFileAndDryRun()
    {
        var command = Assert.IsType<HostNameAddCommand>(
            CommandLineParser.Parse(
            [
                "host",
                "names",
                "add",
                "api.local.test",
                "127.0.0.1",
                "--hosts-file",
                "hosts",
                "--dry-run"
            ]));

        Assert.Equal("api.local.test", command.HostName);
        Assert.Equal("127.0.0.1", command.Address);
        Assert.Equal("hosts", command.HostsFile);
        Assert.True(command.DryRun);
    }

    [Fact]
    public void Parse_UiOpen_ReadsExplicitUrl()
    {
        var command = Assert.IsType<UiOpenCommand>(
            CommandLineParser.Parse(
            [
                "ui",
                "open",
                "--url",
                "http://127.0.0.1:5096"
            ]));

        Assert.Equal(new Uri("http://127.0.0.1:5096"), command.Url);
    }
}
