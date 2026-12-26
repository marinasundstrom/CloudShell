namespace CloudShell.Abstractions.Hosting;

/// <summary>Host-owned allocation. Providers supply a stable purpose and optional logical ID, never a path or tenant.</summary>
public interface IResourceStorage
{
    /// <summary>Private local state for databases, credentials and runtime control files.</summary>
    string GetStateDirectory(string purpose, string? resourceId = null);

    /// <summary>Observes an existing state allocation without materializing it.</summary>
    string? FindStateDirectory(string purpose, string? resourceId = null);

    /// <summary>Persistent files, optionally on an administrator-mounted filesystem.</summary>
    string GetFileDirectory(string purpose, string? resourceId = null);

    /// <summary>Observes an existing file allocation without materializing it.</summary>
    string? FindFileDirectory(string purpose, string? resourceId = null);
}

/// <summary>Private files for the authenticated subject of the current Control Plane request.</summary>
public interface IUserStorage
{
    string GetDirectory(string purpose);
}
