using Microsoft.FluentUI.AspNetCore.Components;

namespace CloudShell.Components;

/// <summary>A navigable resource view, shared by full and compact navigation.</summary>
public sealed record ResourceViewLink(string Title, string Href, bool IsCurrent, Icon? Icon = null);
