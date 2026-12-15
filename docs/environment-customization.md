# Customize an environment's theme and branding

Use checked-in launcher configuration to give everyone running a development
launcher the same environment name, colors, logo, and optional custom stylesheet.
This first implementation configures one UI host. It does not require tenant
membership or an environment switcher and does not change resource identities,
permissions, or the ASP.NET Core hosting environment.

## Theme versus color scheme

The **theme** is the administrator-owned branding configuration: logo, colors,
style tokens, and custom CSS. Users do not choose or edit themes in CloudShell.
The **color scheme** is the user's choice of Light, Dark, or System within that
same theme. System follows the operating system's light/dark preference.
Administrators can define both schemes through the theme's `Light` and `Dark`
values. Changing color scheme never changes the environment's branding settings.
The shell and account controls are labeled **Color scheme** and implemented as
`ColorSchemeSelector` and `AccountColorSchemeSelector`. A future administrator
theme selector is a separate component and is not exposed as a user preference. Existing internal
`ThemeMode` and `cloudshell.theme` preference keys remain for compatibility; they
store the color-scheme choice, not administrator theme configuration.

## Configure a C# launcher

```csharp
using CloudShell.AppHost.Launcher;

var app = CloudShellDistributedApplication.CreateBuilder("team-app", args);
app.ConfigureEnvironment(environment =>
{
    environment.DisplayName = "Team development";
    environment.Theme.ApplicationName = "Contoso Platform";
    environment.Theme.AccentColor = "#007878";
    environment.Theme.LogoPath = "/branding/logo.svg";
    environment.Theme.StyleSheetPath = "/branding/team.css";
    environment.Theme.Light["topbar-background"] = "#164e63";
    environment.Theme.Light["topbar-foreground"] = "#ffffff";
    environment.Theme.Dark["topbar-background"] = "#083344";
    environment.Theme.Dark["topbar-foreground"] = "#ffffff";
    environment.Settings["contoso.help-path"] = "/help/team";
});
// Add the application's resource declarations as usual.
return await app.LaunchAsync();
```

Run the launcher with `--run` and its normal host-project/URL configuration.
The launcher passes environment values to the foreground host as individual
configuration arguments. Explicit `CloudShellHostLauncherOptions.Environment`
replaces the builder's environment options. Neither template export nor template
apply changes a destination's appearance. Applying builder environment options
with `--apply`/`--start` is rejected: configure that destination through its host
settings instead. The internal apply performed after `--run` starts the host
retains only resource settings.

Check the launcher and branding assets into source control. Place the logo and
stylesheet in the **UI host project's** `wwwroot/branding/` directory, not just
beside the launcher. The host must serve these static files. Asset paths are
same-origin and root-relative; the launcher does not upload or copy assets.
For a UI hosted under a path base, include that public prefix in asset paths.

An embedded C# host can configure the same contract before adding CloudShell:

```csharp
using CloudShell.Hosting;

var builder = WebApplication.CreateBuilder(args);
builder.ConfigureCloudShellEnvironment(environment =>
{
    environment.DisplayName = "Team development";
    environment.Theme.Light["topbar-background"] = "#164e63";
    environment.Theme.Light["topbar-foreground"] = "#ffffff";
});
// Continue normal CloudShell host registration.
```

The host builder adds only explicitly supplied values to configuration. Existing
settings remain unless overridden. Call it after adding configuration sources
whose values it should override, and before registering the CloudShell UI.

## Configure through a host settings file

The equivalent host configuration section is:

```json
{
  "CloudShell": {
    "Environment": {
      "DisplayName": "Team development",
      "Theme": {
        "ApplicationName": "Contoso Platform",
        "AccentColor": "#007878",
        "LogoPath": "/branding/logo.svg",
        "StyleSheetPath": "/branding/team.css",
        "Light": {
          "topbar-background": "#164e63",
          "topbar-foreground": "#ffffff"
        },
        "Dark": {
          "topbar-background": "#083344",
          "topbar-foreground": "#ffffff"
        }
      },
      "Settings": { "contoso.help-path": "/help/team" }
    }
  }
}
```

Use the existing launcher `--host-settings` option to load a checked-in file.
See [Hosting](hosting-model.md) for host-settings loading and precedence.
This is also the configuration path for launchers without typed theme helpers.
The new fluent helper is currently C# only; dedicated TypeScript/Java helpers are
follow-up work. UI-only deployments configure the UI host, not the remote Control
Plane. Existing `Shell:ApplicationName` and `Shell:EnvironmentName` remain
fallbacks when the new fields are omitted.

## Supported theme settings

`AccentColor` feeds Fluent UI's accent palette. Colors use six-digit hex notation
(`#RRGGBB`). `Light` and `Dark` accept these exact token names:

| Token | Surface |
| --- | --- |
| `topbar-background`, `topbar-foreground` | Desktop top bar and navigation brand header, including the compact header |
| `navigation-background`, `navigation-foreground` | Navigation container background and inherited text |
| `page` | Page background |
| `surface` | Shared shell surface background |
| `text`, `text-muted` | Shell text and secondary text |
| `stroke` | Shell borders |

If only one mode specifies a token, that color applies in both modes. Unspecified
tokens retain CloudShell defaults. The user's Light/Dark/System color-scheme preference is
preserved. Supply both foreground and background colors together and check
contrast in both modes. Fluent controls retain their own semantic states and
palette; a container foreground does not recolor every control or status icon.

The logo replaces the navigation's CS mark. Its accessible text is the configured
application name. Provide an asset readable against both modes; automatic
light/dark logo variants are not implemented yet. Account pages retain their
existing identity treatment in this first slice; a host stylesheet is global,
so authors must deliberately scope custom selectors if account pages should
remain untouched.

## Add custom styles

The custom stylesheet loads after CloudShell's styles and generated theme tokens.
Use it for finer control, for example:

```css
:root {
    --cloudshell-control-radius: 8px;
    --cloudshell-panel-radius: 12px;
}

/* The supported shell hooks include .shell-topbar and .brand-logo. */
.shell .shell-topbar {
    border-bottom-width: 3px;
}
```

### CSS token reference

Prefer variables for changes shared across components. The structured color
settings above generate the corresponding `--cloudshell-*` properties. Custom
stylesheets may also override these documented variables:

| Variables | Purpose and guidance |
| --- | --- |
| `--cloudshell-topbar-background`, `--cloudshell-topbar-foreground` | Header branding; set a readable pair. |
| `--cloudshell-navigation-background`, `--cloudshell-navigation-foreground` | Navigation container colors; individual controls can have their own foreground. |
| `--cloudshell-page`, `--cloudshell-surface`, `--cloudshell-surface-muted` | Page, main surfaces, and inset/secondary surfaces. |
| `--cloudshell-text`, `--cloudshell-text-muted`, `--cloudshell-text-subtle` | Primary and secondary shell text. |
| `--cloudshell-stroke`, `--cloudshell-divider` | Borders and separators. |
| `--cloudshell-hover`, `--cloudshell-selected` | Hovered and selected shell surfaces; preserve a visible state difference. |
| `--cloudshell-accent`, `--cloudshell-accent-foreground`, `--cloudshell-on-accent` | Shell accent colors. Prefer `AccentColor` for a coordinated Fluent palette; CSS overrides alone do not reconfigure Fluent controls. |
| `--cloudshell-focus-ring` | Keyboard focus; retain visible contrast. |
| `--cloudshell-control-radius`, `--cloudshell-panel-radius` | Control and panel corner shapes where consumed. |
| `--cloudshell-panel-background`, `--cloudshell-panel-border`, `--cloudshell-panel-shadow`, `--cloudshell-panel-padding` | Shared panel and summary-card appearance. |
| `--cloudshell-space-xs`, `--cloudshell-space-sm`, `--cloudshell-space-md`, `--cloudshell-space-lg` | Shared spacing; individual layouts can still impose responsive gaps. |
| `--cloudshell-panel-content-width`, `--cloudshell-tab-content-width` | Panel/workspace width limits; retain usable mobile and large-screen behavior. |
| `--cloudshell-table-row-padding` | Resource table density; avoid undersized interactive targets. |

Use `light-dark()` for CSS values that differ by color scheme. The shell sets the
active color scheme according to the user's Light/Dark/System choice, so a custom
stylesheet should not force `color-scheme: light` or replace that choice.

```css
:root {
    --cloudshell-panel-background: light-dark(#ffffff, #172b35);
    --cloudshell-panel-border: light-dark(#d5e4e9, #355361);
    --cloudshell-panel-shadow: 0 2px 6px light-dark(#102a4314, #00000033);
    --cloudshell-panel-radius: 12px;
}
```

### Common shell and CloudShell component classes

These are supported styling hooks. Their names are the contract; their child
markup, generated scope attributes, and exact nesting are not. Prefer decorative
changes over replacing structural layout rules.

| Classes | What they identify |
| --- | --- |
| `.shell` | Main shell scope; useful for limiting overrides to signed-in/workspace surfaces. |
| `.shell-sidebar`, `.shell-topbar`, `.shell-content` | Navigation, desktop header, and main content. Preserve scrolling, positioning, and compact navigation behavior. |
| `.brand`, `.brand-logo`, `.brand-name`, `.brand-subtitle` | Navigation/compact header identity. Keep the environment subtitle legible and logos bounded. |
| `.page-heading`, `.resource-page-title` | Page and resource headings. |
| `.eyebrow`, `.muted` | Section labels and secondary explanatory text. |
| `.heading-actions`, `.command-surface` | Action groups; retain wrapping and keyboard access. |
| `.panel`, `.panel-header` | Common page panels and their headings. |
| `.resource-panel`, `.resource-panel-heading`, `.resource-panel-actions` | Reusable `ResourcePanel` surfaces and sections. The `.resource-panel-embedded` variant intentionally omits an extra surface. |
| `.metric-card`, `.metric-summary-card`, `.metric-summary-grid` | `SummaryMetricCard` normal/compact cards and `SummaryMetricGrid`. Preserve responsive container behavior and status indicators. |
| `.resource-table`, `.table-wrap` | Reusable resource tables and their scrolling container. Do not remove overflow containment. |
| `.empty-state` | Empty-state explanations and their action area. |
| `.color-scheme-selector` | Light/Dark/System preference control, not an administrator theme picker. |

For example, style common headings without changing each page individually:

```css
.shell .page-heading h1 {
    font-weight: 700;
    letter-spacing: -.015em;
}

.shell .resource-panel {
    border-inline-start: 3px solid var(--cloudshell-accent);
}

.shell .resource-panel.resource-panel-embedded {
    border-inline-start: 0;
}
```

Typography can be set on `body` for inherited text, with appropriate fallbacks,
and refined through the heading hooks. Fonts must be available on every machine
or served as checked-in host assets; an installed font on one developer's machine
is not a reproducible theme. Check Fluent controls separately when changing fonts.

### Fluent UI, CSS isolation, and override order

CloudShell uses Fluent UI Blazor. Prefer CloudShell's theme configuration and the
component library's documented design tokens and styling APIs for Fluent controls.
Do not treat Fluent implementation classes or shadow-DOM internals as CloudShell
contracts. Target a `::part(...)` only when that component documents the part as
public; there is no universal part name for every control.

Styles load in this order: built-in styles, generated environment tokens, custom
stylesheet. Normal CSS specificity still applies. Blazor isolated styles add
generated scope attributes, so `.shell .resource-panel` can be needed to override
a scoped `.resource-panel` rule. Never copy generated `[b-...]` attributes into a
theme: they can change between builds. A standalone stylesheet does not use
Blazor's `::deep` compilation directive. Avoid broad `!important` rules.

Keep custom selectors scoped to the intended surface. `.shell` does not contain
all account pages, dialogs, popovers, or other portal-rendered components; global
variables are the preferred way to keep those surfaces consistent. Avoid global
`button`, `input`, `div`, or universal selector rules that unintentionally alter
Fluent controls or extension views. Preserve focus rings, error/warning/success
meaning, labels, contrast, and content at zoomed text sizes. Other undocumented
selectors remain implementation details and can change between releases.

Stylesheets are trusted host assets, not sandboxed tenant input. They can affect
the entire UI and load other assets. No arbitrary HTML or JavaScript is accepted
through the theme settings. To recover from a broken stylesheet, remove
`StyleSheetPath` from the checked-in configuration and restart the host. Changes
are startup configuration; live theme editing and persisted administration are
not implemented.

## Additional environment settings

`Settings` is a namespaced dictionary for non-secret, extension-owned settings.
Keys use letters, digits, dots, hyphens, or underscores. Use an organization or
extension prefix to avoid collisions. These values have no built-in behavior;
the extension consuming them defines their meaning and validation.

Host-side consumers can inject
`IOptions<CloudShell.Configuration.CloudShellEnvironmentOptions>` and read
`Value.Settings`. Do not put credentials here: launcher configuration can appear
in process arguments, and these settings are intended to be checked in. This is
not a replacement for secret stores, resource attributes, or user preferences.

## Verify a shared theme

1. Run the same launcher from a fresh checkout with its documented prerequisites.
2. Check the environment name, logo, and top-bar colors in light and dark mode.
3. Resize to a narrow screen and collapse navigation; check readable text and
   keyboard focus, including menus and dialogs.
4. Check asset requests return successfully and inspect the theme with the custom
   stylesheet disabled if something is unreadable.
5. Confirm another user's personal color-scheme choice does not change the checked-in
   environment settings.

Tenant inheritance, destination-bound switching, an administrator theme editor, asset uploads,
and additional launcher helpers remain in the
[tenant environment proposal](proposals/core/tenant-environments.md#tenant-branding-and-environment-indicators).
