namespace CloudShell.Abstractions.Shell;

/// <summary>Optional managed storage transport on an admitted environment binding.</summary>
public interface IManagedBlobStorageBinding
{
    /// <summary>Opens a caller-owned client limited to one container and operation.</summary>
    HttpClient? ConnectBlobStorage(string resourceId, string endpoint, string permission);
}
