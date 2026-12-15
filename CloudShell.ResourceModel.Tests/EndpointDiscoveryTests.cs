using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Providers;
using ResourceState = CloudShell.ResourceModel.ResourceState;

namespace CloudShell.ResourceModel.Tests;

public sealed class EndpointDiscoveryTests
{
    [Theory]
    [InlineData("javascript")]
    [InlineData("java")]
    [InlineData("go")]
    [InlineData("python")]
    [InlineData("dotnet")]
    public async Task ResolversUseSelectedObservedUrlWithoutResourceReferences(string language)
    {
        var source = new Observations();
        var resource = CreateResource(language);
        var variables = language switch
        {
            "javascript" => await new JavaScriptAppServiceDiscoveryEnvironmentResolver(endpointObservations: [source]).ResolveAsync(resource),
            "java" => await new JavaAppServiceDiscoveryEnvironmentResolver(endpointObservations: [source]).ResolveAsync(resource),
            "go" => await new GoAppServiceDiscoveryEnvironmentResolver(endpointObservations: [source]).ResolveAsync(resource),
            "python" => await new PythonAppServiceDiscoveryEnvironmentResolver(endpointObservations: [source]).ResolveAsync(resource),
            _ => await new AspNetCoreProjectServiceDiscoveryEnvironmentResolver(endpointObservations: [source]).ResolveAsync(resource)
        };
        Assert.Equal("https://test.devtunnels.ms/", variables["services__remote-api__https__0"]);
        Assert.Single(variables);
    }

    [Fact]
    public void MissingObservationAndDuplicateAliasesDoNotFallBack()
    {
        var resource = CreateResource();
        Assert.Throws<InvalidOperationException>(() => EndpointDiscovery.AddVariables(resource, [], []));
        var variables = new Dictionary<string, string> { ["services__remote-api__https__0"] = "http://localhost:5000" };
        Assert.Throws<InvalidOperationException>(() => EndpointDiscovery.AddVariables(resource, variables, [new Observations()]));
        Assert.Equal("http://localhost:5000", variables["services__remote-api__https__0"]);
    }

    [Fact]
    public void BuilderEmitsPortableReferenceAndRejectsDuplicateAlias()
    {
        var consumer = new JavaScriptAppResourceDefinitionBuilder("consumer");
        var network = new NetworkResourceDefinitionBuilder("sharing");
        var target = NetworkingEndpointReferenceValue.ForResource("app:api", "http");
        consumer.WithEndpointReference(target, network, "public-api", "remote-api");
        var reference = Assert.Single(new ResourceAttributeValueMap(consumer.AttributeValues).GetObject<EndpointDiscoveryReference[]>(EndpointDiscovery.References)!);
        Assert.Equal(network.EffectiveResourceId, reference.Network.Value);
        Assert.Equal(target, reference.Target);
        Assert.Throws<ArgumentException>(() => consumer.WithEndpointReference(target, network, "other", "remote-api"));
        Assert.Throws<ArgumentException>(() => consumer.WithEndpointReference(target, network, "other", "invalid__alias"));
    }

    private static Resource CreateResource(string language = "javascript")
    {
        IResourceTypeProvider provider = language switch
        {
            "java" => new JavaAppResourceTypeProvider(),
            "go" => new GoAppResourceTypeProvider(),
            "python" => new PythonAppResourceTypeProvider(),
            "dotnet" => new AspNetCoreProjectResourceTypeProvider(),
            _ => new JavaScriptAppResourceTypeProvider()
        };
        var state = new ResourceState("consumer", provider.TypeId,
            Attributes: new Dictionary<ResourceAttributeId, ResourceAttributeValue>
            {
                [EndpointDiscovery.References] = ResourceAttributeValue.FromObject(new[]
                {
                    new EndpointDiscoveryReference("remote-api",
                        NetworkingEndpointReferenceValue.ForResource("app:api", "http"),
                        ResourceReference.ReferenceResourceId("network:sharing"), "public-api")
                })
            });
        return new ResourceResolver([new ResourceClassDefinition(provider.TypeDefinition.ClassId)],
            [provider.TypeDefinition],
            attributeValueShapeProviders: [new NetworkingEndpointShapeProvider()]).Resolve(state);
    }

    private sealed class Observations : IResourceEndpointMappingObservationSource
    {
        public IReadOnlyList<ResourceEndpointNetworkMapping> GetEndpointMappings() =>
        [new("public-api", "Public API", new("app:api", "http"), "https://test.devtunnels.ms/",
            ResourceExposureScope.Public, "network:sharing", "provider:tunnel")];
    }
}
