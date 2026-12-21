using Azure.Storage.Blobs;

namespace WebAPI;

// Uploaded bill files. Names are random and chosen by WebAPI; ownership is checked before anything here is called.
public interface IBillFileStore
{
    Task SaveAsync(string name, Stream content, CancellationToken ct);
    Task<Stream> OpenAsync(string name, CancellationToken ct); // throws if the file is missing
    Task DeleteAsync(string name, CancellationToken ct);      // no-op if it's already gone
}

public class BlobBillFileStore(BlobContainerClient container) : IBillFileStore
{
    public const string ContainerName = "bill-files";

    public async Task SaveAsync(string name, Stream content, CancellationToken ct)
    {
        await container.CreateIfNotExistsAsync(cancellationToken: ct); // private: no public access unless asked for
        await container.UploadBlobAsync(name, content, ct);            // fails rather than overwrite a blob
    }

    public async Task<Stream> OpenAsync(string name, CancellationToken ct) =>
        await container.GetBlobClient(name).OpenReadAsync(cancellationToken: ct);

    public async Task DeleteAsync(string name, CancellationToken ct) =>
        await container.GetBlobClient(name).DeleteIfExistsAsync(cancellationToken: ct);
}
