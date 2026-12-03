using System.Diagnostics;

namespace CloudShell.ControlPlane.Providers;

public interface IApplicationDevelopmentRuntime
{
    bool CanBuild(Resource resource);
    ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> RebuildAsync(Resource resource, bool restart, CancellationToken cancellationToken);
}

public static class ApplicationDevelopmentBuild
{
    internal static readonly SemaphoreSlim DotNetBuildLock = new(1, 1);
    public const string Rebuild = CloudShell.Abstractions.ResourceManager.ResourceActionIds.Rebuild;
    public const string RebuildAndRestart = CloudShell.Abstractions.ResourceManager.ResourceActionIds.RebuildAndRestart;
    public const string BuildScript = "development.buildScript";
    public const string BuildModule = "development.buildModule";

    public static bool CanBuild(Resource resource)
    {
        if (ApplicationArtifactResourceValidation.UsesUploadedArtifact(resource.Attributes)) return false;
        var attributes = resource.Attributes;
        if (resource.Type.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId)
            return !string.IsNullOrWhiteSpace(attributes.GetString(AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath)) &&
                string.IsNullOrWhiteSpace(attributes.GetString(AspNetCoreProjectResourceTypeProvider.Attributes.ExecutablePath));
        if (resource.Type.TypeId == JavaAppResourceTypeProvider.ResourceTypeId)
            return !string.IsNullOrWhiteSpace(attributes.GetString(JavaAppResourceTypeProvider.Attributes.BuildTool));
        if (resource.Type.TypeId == GoAppResourceTypeProvider.ResourceTypeId)
            return string.IsNullOrWhiteSpace(attributes.GetString(GoAppResourceTypeProvider.Attributes.BinaryPath));
        if (resource.Type.TypeId == JavaScriptAppResourceTypeProvider.ResourceTypeId)
            return !string.IsNullOrWhiteSpace(attributes.GetString(BuildScript));
        return resource.Type.TypeId == PythonAppResourceTypeProvider.ResourceTypeId &&
            !string.IsNullOrWhiteSpace(attributes.GetString(BuildModule));
    }

    public static ProcessStartInfo CreateCommand(Resource resource)
    {
        if (!CanBuild(resource)) throw new InvalidOperationException("This application has no supported source build configuration.");
        var a = resource.Attributes;
        ProcessStartInfo info;
        if (resource.Type.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId)
        {
            var path = Path.GetFullPath(a.GetString(AspNetCoreProjectResourceTypeProvider.Attributes.ProjectPath)!);
            info = new("dotnet") { WorkingDirectory = Path.GetDirectoryName(path)! };
            foreach (var argument in new[] { "build", path, "--nologo", "--disable-build-servers" }) info.ArgumentList.Add(argument);
        }
        else if (resource.Type.TypeId == JavaAppResourceTypeProvider.ResourceTypeId)
            info = new JavaAppProcessCommandFactory().CreateBuildStartInfo(resource,
                Path.GetFullPath(a.GetString(JavaAppResourceTypeProvider.Attributes.ProjectPath)!))!;
        else if (resource.Type.TypeId == GoAppResourceTypeProvider.ResourceTypeId)
        {
            info = new GoAppProcessCommandFactory().CreateStartInfo(resource, Path.GetFullPath(a.GetString(GoAppResourceTypeProvider.Attributes.ProjectPath)!));
            info.ArgumentList.Clear();
            info.ArgumentList.Add("build");
            info.ArgumentList.Add(a.GetString(GoAppResourceTypeProvider.Attributes.PackagePath) ?? ".");
        }
        else if (resource.Type.TypeId == JavaScriptAppResourceTypeProvider.ResourceTypeId)
        {
            info = new JavaScriptAppProcessCommandFactory().CreateStartInfo(resource, Path.GetFullPath(a.GetString(JavaScriptAppResourceTypeProvider.Attributes.ProjectPath)!));
            info.ArgumentList.Clear();
            info.ArgumentList.Add("run");
            info.ArgumentList.Add(a.GetString(BuildScript)!);
        }
        else
        {
            info = new PythonAppProcessCommandFactory().CreateStartInfo(resource, Path.GetFullPath(a.GetString(PythonAppResourceTypeProvider.Attributes.ProjectPath)!));
            info.ArgumentList.Clear();
            info.ArgumentList.Add("-m");
            info.ArgumentList.Add(a.GetString(BuildModule)!);
        }
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.CreateNoWindow = true;
        return info;
    }

    internal static async ValueTask<IReadOnlyList<ResourceDefinitionDiagnostic>> BuildAsync(Resource resource,
        Action<string?, string> output, CancellationToken cancellationToken)
    {
        var serializeDotNet = resource.Type.TypeId == AspNetCoreProjectResourceTypeProvider.ResourceTypeId;
        if (serializeDotNet) await DotNetBuildLock.WaitAsync(cancellationToken);
        try
        {
            using var process = new Process { StartInfo = CreateCommand(resource) };
            process.OutputDataReceived += (_, e) => output(e.Data, "Information");
            process.ErrorDataReceived += (_, e) => output(e.Data, "Error");
            if (!process.Start()) throw new InvalidOperationException();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try { await process.WaitForExitAsync(cancellationToken); }
            catch (OperationCanceledException)
            {
                await ProcessRuntimeSupervision.StopProcessAsync(process, TimeSpan.Zero);
                throw;
            }
            return process.ExitCode == 0 ? [] :
                [ResourceDefinitionDiagnostic.Error("application.buildFailed", "Application build failed. Inspect the resource build output.", resource.EffectiveResourceId)];
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return [ResourceDefinitionDiagnostic.Error("application.buildUnavailable", "Application build could not run. Check its source path, toolchain and build configuration.", resource.EffectiveResourceId)];
        }
        finally { if (serializeDotNet) DotNetBuildLock.Release(); }
    }
}
