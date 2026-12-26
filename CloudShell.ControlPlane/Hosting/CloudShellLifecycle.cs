using CloudShell.Abstractions.ControlPlane;
using CloudShell.Abstractions.ResourceManager;
using CloudShell.ControlPlane.Api;
using CloudShell.ControlPlane.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CloudShell.ControlPlane.Hosting;

/// <summary>Local administrative operations on the configured assignment, without starting a server.</summary>
public static class CloudShellLifecycle
{
    /// <summary>Serve only authenticated recovery operations before destination storage is ready.</summary>
    public static WebApplication BuildRecoveryHost(WebApplicationBuilder builder)
    {
        if (!builder.Configuration.GetSection("CloudShell:Lifecycle").Exists() &&
            !builder.Configuration.GetSection("CloudShell:ResourceStorage:Preparation").Exists())
            throw new InvalidOperationException("Recovery requires lifecycle configuration.");

        // Do not open the normal identity database, accept cookies or expose token issuance.
        builder.Configuration["Authentication:Mode"] = "External";
        var services = builder.Services;
        services.TryAddSingleton(new InMemoryIdentitySetupOptions());
        var auth = services.AddCloudShellAuthentication(builder.Configuration);
        if (!auth.Enabled || !auth.ServiceBearer.Enabled || string.IsNullOrWhiteSpace(auth.ServiceBearer.Issuer)
            || string.IsNullOrWhiteSpace(auth.ServiceBearer.Audience))
            throw new InvalidOperationException("Lifecycle recovery requires a trusted service bearer issuer and audience.");
        services.PostConfigure<CloudShellAuthenticationOptions>(o => o.BuiltInAuthority.Enabled = false);
        EnvironmentAdmission.Register(services, builder.Configuration, auth);
        CloudShellDataDirectory.Configure(builder, recovery: true);
        services.TryAddSingleton(ResourceEnvironmentScope.Create(builder.Environment.ContentRootPath,
            builder.Environment.EnvironmentName, builder.Configuration["CloudShell:InstanceId"], builder.Configuration["CloudShell:EnvironmentId"]));
        services.TryAddSingleton<IAccessAuditSink, FileAccessAuditSink>();
        services.TryAddSingleton<AccessAudit>();
        services.AddScoped<ILifecycleEventManager, LifecycleEventManager>();

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseCloudShellServiceBearerAuthentication();
        app.Use(async (http, next) =>
        {
            if (!ReferenceEquals(http.User, http.Items[BuiltInAuthorityEndpointExtensions.ValidatedBearer]))
                http.Response.StatusCode = 401;
            else if (http.RequestServices.GetService<EnvironmentAdmission>() is { } admission && !admission.Allows(http.User))
                http.Response.StatusCode = 403;
            else await next();
        });
        app.UseAuthorization();
        app.MapLifecycleRecovery();
        return app;
    }

    /// <summary>Register the configured tenant without assigning an environment.</summary>
    public static void CreateTenant(IHostApplicationBuilder builder) =>
        ResourceStorage.Prepare(builder.Configuration, builder.Environment, AssignmentOperation.CreateTenant);

    /// <summary>Register the configured environment and its tenant, if present.</summary>
    public static void CreateEnvironment(IHostApplicationBuilder builder) =>
        ResourceStorage.Prepare(builder.Configuration, builder.Environment, AssignmentOperation.CreateEnvironment);
}

internal enum AssignmentOperation { Startup, CreateTenant, CreateEnvironment, Recovery }
