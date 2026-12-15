using System.Reflection;
using CloudShell.Abstractions.ControlPlane;
using CloudShell.Hosting.Components.Operations;
using Microsoft.AspNetCore.Components;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.Hosting.ResourceManager;
using CloudShell.ResourceModel;
using Resource = CloudShell.Abstractions.ResourceManager.Resource;
using ResourceState = CloudShell.Abstractions.ResourceManager.ResourceState;

namespace CloudShell.Abstractions.Tests;

public sealed class ResourceTagsTests
{
    [Fact]
    public void TagColorsAreStableAndRejectArbitraryCss()
    {
        Assert.Equal(ResourceTagColors.Default("team", "payments"), ResourceTagColors.Default("TEAM", "PAYMENTS"));
        Assert.Equal("team: payments", ResourceTagColors.Normalize(" Team:payments "));
        Assert.Contains(ResourceTagColors.Default("production", ""), ResourceTagColors.Palette);
        Assert.Throws<ArgumentException>(() => ResourceTagColors.ValidateColor("url(https://example.test)"));
    }

    [Theory]
    [InlineData("production", "production", "")]
    [InlineData(" team: payments ", "team", "payments")]
    [InlineData("endpoint: https://example.test", "endpoint", "https://example.test")]
    public void TagsRecognizeOptionalKeyValueConvention(string text, string key, string value)
    {
        var parsed = ResourceTags.Parse(text);
        Assert.Equal(value, ResourceTags.FromTags([text])[key]);
        Assert.Equal(key, parsed.Key);
        Assert.Equal(value, parsed.Value);
        var resource = Make("worker") with { Tags = new Dictionary<string, string> { [key] = value } };
        Assert.True(ResourceSystemLabels.Matches(resource, ResourceTags.Format(key, value)));
        Assert.True(ResourceSystemLabels.Matches(resource, $"tag:{key}"));
    }

    [Theory]
    [InlineData("cloudshell.resource.id")]
    [InlineData("CloudShell/owner")]
    [InlineData(" team")]
    [InlineData("team name")]
    [InlineData("")]
    public void TagsRejectReservedOrInvalidKeys(string key) =>
        Assert.Throws<ArgumentException>(() => ResourceTags.Validate(new Dictionary<string, string> { [key] = "value" }));

    [Fact]
    public void ValidatedTagsAreCopiedAndRejectAmbiguousKeys()
    {
        var source = new Dictionary<string, string> { ["team"] = "payments" };
        var tags = ResourceTags.Validate(source);
        source["team"] = "changed";
        Assert.Equal("payments", tags["TEAM"]);
        Assert.Throws<ArgumentException>(() => ResourceTags.Validate(new Dictionary<string, string> { ["Team"] = "a", ["team"] = "b" }));
    }

    [Fact]
    public void SystemLabelsCannotBeSpoofedByProviderAndAreSeparateFromTags()
    {
        var resource = Make("actual") with { SystemLabels = new Dictionary<string,string> { ["cloudshell.resource.id"] = "spoof", ["cloudshell/owner"] = "spoof", ["example.test/role"] = "broker" }, Tags = new Dictionary<string,string> { ["team"] = "payments" } };
        var labels = ResourceSystemLabels.Create(resource, "group");
        Assert.Equal("actual", labels["cloudshell.resource.id"]);
        Assert.Equal("broker", labels["example.test/role"]);
        Assert.Equal("group", labels["cloudshell.resource.group"]);
        Assert.False(labels.ContainsKey("team"));
        Assert.False(labels.ContainsKey("cloudshell/owner"));
    }

    [Theory]
    [InlineData(ResourceTemplateFormat.Yaml)]
    [InlineData(ResourceTemplateFormat.Json)]
    public void TagsRoundTripThroughTemplateAndPersistedRecord(ResourceTemplateFormat format)
    {
        var definition = new ResourceDefinition("worker", "application.test", Tags: new Dictionary<string,string> { ["team"] = "payments", ["cost-center"] = "0012" });
        var template = new ResourceTemplate("tags", [definition]);
        var text = ResourceTemplateSerializer.SerializeTemplate(template, format);
        var restored = ResourceTemplateSerializer.DeserializeTemplate(text, format).Resources.Single();
        var record = ResourceRecord.FromDefinition(restored);
        Assert.Equal("payments", record.ToDefinition().Tags!["team"]);
        Assert.Equal("0012", record.ToState().Tags!["cost-center"]);
    }

    [Fact]
    public void FilteringTagsRetainsAncestorsAndDistinguishesSystemLabels()
    {
        var parent = Make("parent");
        var child = Make("child") with { ParentResourceId = "parent", Tags = new Dictionary<string,string> { ["team"] = "payments" } };
        var rows = OperationsInventoryTree.Create([parent, child, Make("other")], new HashSet<string>(), "tag:team=payments", r => r.Name);
        Assert.Equal(new[] { "parent", "child" }, rows.Select(r => r.Resource.Id));
        Assert.True(ResourceSystemLabels.Matches(child, "system:cloudshell.resource.id=child"));
        Assert.False(ResourceSystemLabels.Matches(child, "tag:cloudshell.resource.id=child"));
        Assert.False(ResourceSystemLabels.Matches(parent, "tag:team"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task MetadataPanelOnlyProjectsCommittedTags(bool readOnly, bool fail)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var manager = DispatchProxy.Create<IResourceManager, ResourceHealthLoadingTests.ManagerProxy>();
        var pending = new TaskCompletionSource();
        var writes = 0;
        ((ResourceHealthLoadingTests.ManagerProxy)(object)manager).Handler = (_, _) =>
        {
            writes++;
            return pending.Task;
        };
        SetResourceTagsCommand? projected = null;
        using var panel = new ResourceMetadataPanel
        {
            Resource = Make("worker"),
            ReadOnly = readOnly,
            OnSaved = EventCallback.Factory.Create<SetResourceTagsCommand>(this, change => { projected = change; })
        };
        var type = typeof(ResourceMetadataPanel);
        type.GetProperty("Manager", flags)!.SetValue(panel, manager);
        type.GetField("CanEdit", flags)!.SetValue(panel, true);
        type.GetMethod("Edit", flags)!.Invoke(panel, null);
        var draft = (Dictionary<string, string>)type.GetField("Draft", flags)!.GetValue(panel)!;
        draft.Add("team", "payments");
        var save = (Task)type.GetMethod("Save", flags)!.Invoke(panel, null)!;
        Assert.Null(projected);
        Assert.Equal(readOnly ? 0 : 1, writes);
        if (fail) pending.SetException(new IOException("internal details"));
        else pending.SetResult();
        await save;
        if (readOnly || fail)
        {
            Assert.Null(projected);
            return;
        }

        Assert.NotNull(projected);
        Assert.Equal("worker", projected.ResourceId);
        Assert.Equal("payments", projected.Tags["team"]);
    }

    private static Resource Make(string id) => new(id, id, "application", "test", "local", ResourceState.Stopped, [], "1", DateTimeOffset.UtcNow, []);
}
