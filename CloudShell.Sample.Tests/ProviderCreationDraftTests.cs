using System.Text.Json;
using CloudShell.ControlPlane.Providers;
using CloudShell.ResourceModel;
using Resource = CloudShell.Abstractions.ResourceManager.Resource;
using CloudShell.ControlPlane.Providers.UI.Shared.Pages;
using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Sample.Tests;

public sealed class ProviderCreationDraftTests
{
    private static readonly Resource Host = new("host", "Host", "Docker", "docker", "local", null, [], "1", DateTimeOffset.UtcNow, [], TypeId: "docker.host");
    private static readonly Resource Server = Host with { Id = "server", Name = "SQL", TypeId = "application.sql-server" };
    private static readonly Resource[] Resources = [Host, Server];

    [Theory]
    [InlineData("application.container-app")]
    [InlineData("docker.container")]
    [InlineData("application.sql-server")]
    [InlineData("application.sql-database")]
    [InlineData("application.rabbitmq")]
    [InlineData("docker.host")]
    [InlineData("cloudshell.container-host")]
    public void DraftRoundTripProducesTypedDefinitionAndRetainsDeferredGroup(string type)
    {
        var draft = ValidDraft(type);
        draft.Group.CreateNew = true;
        draft.Group.Name = "Production";
        var restored = JsonSerializer.Deserialize<ProviderCreationDraft>(JsonSerializer.Serialize(draft))!;
        Assert.Null(restored.ValidateBasics());
        Assert.Null(restored.ValidateRuntime(type, Resources));
        Assert.True(restored.Group.CreateNew);
        Assert.Null(restored.Group.CreatedGroupId);
        var definition = restored.BuildDefinition(type, Resources);
        Assert.Equal(type, definition.TypeId.ToString());
        Assert.Equal($"{type}:example", definition.EffectiveResourceId);
        Assert.Equal(draft.Name, definition.Name);
        if (ProviderCreationDraft.IsHost(type))
        {
            Assert.Empty(definition.StartupDependencies);
            Assert.Equal("false", definition.ResourceAttributes["container.host.default"]);
        }
        else Assert.Equal(draft.RuntimeResourceId, Assert.Single(definition.StartupDependencyIds));
        if (type == "application.sql-database")
        {
            Assert.False(definition.ResourceAttributes.ContainsKey("database.server"));
            Assert.Equal("false", definition.ResourceAttributes["database.ensureCreated"]);
        }
        if (type == "application.rabbitmq")
        {
            Assert.Equal("true", definition.ResourceAttributes["user.managed"]);
            Assert.False(definition.ResourceAttributes.ContainsKey("user.password"));
        }
    }

    [Theory]
    [InlineData("application.container-app")]
    [InlineData("docker.container")]
    [InlineData("application.sql-server")]
    [InlineData("application.sql-database")]
    [InlineData("application.rabbitmq")]
    [InlineData("docker.host")]
    [InlineData("cloudshell.container-host")]
    public async Task DefinitionsPassOwningProviderValidation(string type)
    {
        IResourceTypeProvider provider = type switch
        {
            "application.container-app" => new ContainerApplicationResourceTypeProvider(),
            "docker.container" => new DockerContainerResourceTypeProvider(),
            "application.sql-server" => new SqlServerResourceTypeProvider(),
            "application.sql-database" => new SqlDatabaseResourceTypeProvider(),
            "application.rabbitmq" => new RabbitMQResourceTypeProvider(),
            "docker.host" => new DockerHostResourceTypeProvider(),
            _ => new ContainerHostResourceTypeProvider()
        };
        var resolver = new ResourceResolver([new(provider.TypeDefinition.ClassId)], [provider.TypeDefinition]);
        var resource = resolver.Resolve(ValidDraft(type).BuildDefinition(type, Resources));
        Assert.DoesNotContain(resource.Diagnostics, diagnostic => diagnostic.Severity == ResourceDefinitionDiagnosticSeverity.Error);
        var result = await provider.ValidateAsync(resource, new ResourceProviderContext("test", "reviewer"));
        Assert.False(result.HasErrors, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
    }

    [Fact]
    public void MissingOrWrongRuntimeCannotCreateWorkload()
    {
        var draft = ValidDraft("application.sql-database");
        draft.RuntimeResourceId = Host.Id;
        Assert.NotNull(draft.ValidateRuntime("application.sql-database", Resources));
        draft.RuntimeResourceId = Server.Id;
        Assert.NotNull(draft.ValidateRuntime("application.sql-database", []));
    }

    [Fact]
    public void CriticalValuesAreRequired()
    {
        var draft = new ProviderCreationDraft { RuntimeResourceId = Host.Id };
        Assert.NotNull(draft.ValidateBasics());
        Assert.NotNull(draft.ValidateRuntime("application.container-app", Resources));
        draft.Image = "example/app:1";
        draft.Replicas = 0;
        Assert.NotNull(draft.ValidateRuntime("application.container-app", Resources));
        draft.Version = "2022";
        Assert.NotNull(draft.ValidateRuntime("application.sql-server", Resources));
        draft.RuntimeResourceId = Server.Id;
        Assert.NotNull(draft.ValidateRuntime("application.sql-database", Resources));
    }

    [Theory]
    [InlineData("")]
    [InlineData("docker.sock")]
    [InlineData("https://user:password@host")]
    [InlineData("https://host?token=secret")]
    [InlineData("file:///tmp/docker.sock")]
    [InlineData("unix:///")]
    public void HostRejectsMissingInvalidOrCredentialBearingEndpoints(string endpoint)
    {
        var draft = ValidDraft("docker.host");
        draft.Endpoint = endpoint;
        Assert.NotNull(draft.ValidateRuntime("docker.host", Resources));
    }
    private static ProviderCreationDraft ValidDraft(string type) => new()
    {
        Name = "example", RuntimeResourceId = type == "application.sql-database" ? Server.Id : Host.Id,
        Image = "example/app:1", Version = "2022", Edition = "Standard", DatabaseName = "Orders",
        Endpoint = "unix:///var/run/docker.sock", ServiceHost = "containers.example.test", PortBindAddress = "127.0.0.1"
    };
}
