using CloudShell.Abstractions.ResourceManager;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceEndpointSelectionTests
{
    private static readonly ResourceEndpointReference Target = new("app:api", "http");
    private static readonly ResourceEndpointSelection Selection = new(Target, "network:sharing", "public-api");
    private static ResourceEndpointNetworkMapping Mapping(string address = "https://example.devtunnels.ms/") =>
        new("public-api", "Public API", Target, address, ResourceExposureScope.Public, "network:sharing", "provider:tunnel");

    [Fact]
    public void SelectsExactTopologyWithoutChangingLocalMappings()
    {
        var local = Mapping("http://localhost:5000") with { NetworkResourceId = "network:host" };
        var selected = Mapping();
        var result = ResourceEndpointSelectionResolver.Resolve(Selection, [local, selected]);
        Assert.Equal(ResourceEndpointSelectionStatus.Resolved, result.Status);
        Assert.Same(selected, result.Mapping);
        Assert.Equal("http://localhost:5000", local.Address);
    }

    [Fact]
    public void MissingMappingDoesNotFallBackToLocalOrAnotherTarget()
    {
        Assert.Equal(ResourceEndpointSelectionStatus.Unavailable,
            ResourceEndpointSelectionResolver.Resolve(Selection,
            [
                Mapping() with { NetworkResourceId = "network:host" },
                Mapping() with { Target = new("app:other", "http") },
                Mapping() with { Id = "another-public-mapping" }
            ]).Status);
    }

    [Fact]
    public void ConflictingObservationsAreRejected()
    {
        Assert.Equal(ResourceEndpointSelectionStatus.Ambiguous,
            ResourceEndpointSelectionResolver.Resolve(Selection, [Mapping(), Mapping("https://other.example/")]).Status);
    }

    [Fact]
    public void NewObservationChangesAddressAndWithdrawalMakesSelectionUnavailable()
    {
        Assert.Equal("https://replacement.example/",
            ResourceEndpointSelectionResolver.Resolve(Selection, [Mapping("https://replacement.example/")]).Mapping?.Address);
        Assert.Equal(ResourceEndpointSelectionStatus.Unavailable,
            ResourceEndpointSelectionResolver.Resolve(Selection, []).Status);
    }

    [Theory]
    [InlineData("https://user:secret@example.com/")]
    [InlineData("https://example.com/?token=secret")]
    [InlineData("https://example.com/#secret")]
    [InlineData("file:///tmp/test")]
    [InlineData("relative")]
    public void InvalidAddressesAreNotReturnedOrIncludedInDiagnostics(string address)
    {
        var result = ResourceEndpointSelectionResolver.Resolve(Selection, [Mapping(address)]);
        Assert.Equal(ResourceEndpointSelectionStatus.Invalid, result.Status);
        Assert.Null(result.Mapping);
        Assert.DoesNotContain(address, result.Reason!);
    }
}
