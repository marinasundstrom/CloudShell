using CloudShell.Abstractions.Authorization;
using CloudShell.ControlPlane.Client;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Extensions;

namespace CloudShell.SplitHosting.UI;

public static class EnvironmentHosting
{
    public const string Scheme = "CloudShell.OpenIdConnect";

    public static void AddEnvironmentHosting(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        if (!config.GetValue<bool>("Authentication:Enabled") || config["Authentication:Mode"] != "OpenIdConnect")
            throw new InvalidOperationException("Environment routes require OpenID Connect authentication.");

        var oidc = config.GetRequiredSection("Authentication:OpenIdConnect");
        var authority = new Uri(oidc["Authority"] ?? throw new InvalidOperationException("Missing Keycloak authority."));
        var allowLoopback = authority.IsLoopback && oidc.GetValue<bool?>("RequireHttpsMetadata") == false;
        if (authority.Scheme != "https" && !(allowLoopback && authority.Scheme == "http"))
            throw new InvalidOperationException("Keycloak requires HTTPS.");

        builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = "CloudShell.Cookie";
            options.DefaultChallengeScheme = Scheme;
        }).AddCookie("CloudShell.Cookie", options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always)
          .AddOpenIdConnect(Scheme, options =>
          {
              options.Authority = oidc["Authority"];
              options.RequireHttpsMetadata = !allowLoopback;
              options.ClientId = oidc["ClientId"] ?? throw new InvalidOperationException("Missing client ID.");
              options.ClientSecret = oidc["ClientSecret"] ?? throw new InvalidOperationException("Missing client secret.");
              options.ResponseType = "code";
              options.UsePkce = true;
              options.SaveTokens = true;
          });

        builder.Services.AddControlPlaneEnvironmentCatalog(options =>
                config.GetRequiredSection(ControlPlaneEnvironmentOptions.SectionName).Bind(options))
            .AddKeycloakDelegation(config.GetRequiredSection("CloudShell:EnvironmentAccess").Get<TenantMembershipOptions>()!)
            .AddEnvironmentRoutedControlPlane(config.GetRequiredSection("CloudShell:EnvironmentRoutes").Get<Dictionary<string, string>>()!);

        var destinations = config.GetSection("CloudShell:ServiceAdministration:Destinations");
        if (destinations.Exists())
            builder.Services.AddServiceAdministration(destinations.Get<List<ServiceDestination>>()
                ?? throw new InvalidOperationException("Invalid service destinations."));
    }

    public static void UseEnvironmentOrigins(this WebApplication app)
    {
        var routes = app.Services.GetRequiredService<EnvironmentRoutes>();
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (!request.IsHttps || routes.Resolve(new Uri(UriHelper.BuildAbsolute(request.Scheme, request.Host))) is null)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next();
        });
        app.MapGet("/account/challenge", () => Results.Challenge(
            new AuthenticationProperties { RedirectUri = "/" }, [Scheme])).AllowAnonymous();
    }
}
