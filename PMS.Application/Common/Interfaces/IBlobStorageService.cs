namespace PMS.Application.Common.Interfaces;

/// <summary>
/// Azure Blob Storage access for large binary content. Downloads go through a short-lived SAS URL;
/// DownloadAsync is for the in-app document preview, which has to read the bytes without opening
/// the storage account to browser cross-origin reads.
/// </summary>
public interface IBlobStorageService
{
    /// <summary>Uploads content and returns the blob's path within the container.</summary>
    Task<string> UploadAsync(string blobPath, byte[] content, string contentType, CancellationToken ct = default);

    /// <summary>The blob's bytes, or null when the blob is not there.</summary>
    Task<byte[]?> DownloadAsync(string blobPath, CancellationToken ct = default);

    /// <summary>A read-only URL for the blob that expires after <paramref name="validFor"/>.</summary>
    string GetReadSasUrl(string blobPath, TimeSpan validFor, string? downloadFileName = null, string? contentType = null);
}
