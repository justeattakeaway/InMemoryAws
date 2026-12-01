using System.Net;
using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// Inventory configurations, kept as sent and answered back. The cloud never writes an inventory
/// report to the destination.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>The optional fields an inventory of a directory bucket may list.</summary>
    private static readonly HashSet<string> DirectoryInventoryFields = new(StringComparer.Ordinal)
    {
        "Size", "LastModifiedDate", "StorageClass", "ETag", "IsMultipartUploaded", "EncryptionStatus",
        "BucketKeyStatus", "ChecksumAlgorithm", "LifecycleExpirationDate",
    };

    public override Task<PutBucketInventoryConfigurationOutput> PutBucketInventoryConfigurationAsync(PutBucketInventoryConfigurationRequest request, CancellationToken cancellationToken)
    {
        var configuration = request.InventoryConfiguration ?? throw S3Errors.MalformedXml();
        if (configuration.Id is null || configuration.IsEnabled is null || configuration.IncludedObjectVersions is null
            || configuration.Schedule?.Frequency is not ("Daily" or "Weekly") || configuration.Destination?.S3BucketDestination is not { Bucket: not null, Format: not null })
        {
            throw S3Errors.MalformedXml();
        }

        if (!string.Equals(configuration.Id, request.Id, StringComparison.Ordinal))
        {
            throw new S3Exception("IdMismatch", "Document ID does not match the specified configuration ID.", HttpStatusCode.BadRequest);
        }

        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);

            // A directory bucket's schema takes fewer optional fields: one it lacks doesn't validate.
            if (bucket.IsDirectory && configuration.OptionalFields?.Any(f => !DirectoryInventoryFields.Contains(f)) == true)
            {
                throw S3Errors.MalformedXml();
            }

            bucket.Inventory[configuration.Id] = configuration;
            return Task.FromResult(new PutBucketInventoryConfigurationOutput());
        }
    }

    public override Task<GetBucketInventoryConfigurationOutput> GetBucketInventoryConfigurationAsync(GetBucketInventoryConfigurationRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return Task.FromResult(new GetBucketInventoryConfigurationOutput { InventoryConfiguration = Inventory(bucket, request.Id) });
        }
    }

    /// <summary>
    /// Lists the bucket's inventory configurations, by id; S3 answers up to 100 a page, and a token
    /// works only on the bucket that minted it.
    /// </summary>
    public override Task<ListBucketInventoryConfigurationsOutput> ListBucketInventoryConfigurationsAsync(ListBucketInventoryConfigurationsRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var after = DecodeConfigurationToken(bucket, request.ContinuationToken);
            var page = bucket.Inventory.Values
                .Where(c => after is null || string.CompareOrdinal(c.Id, after) > 0)
                .Take(101)
                .ToList();
            var truncated = page.Count > 100;
            if (truncated)
            {
                page.RemoveAt(100);
            }

            return Task.FromResult(new ListBucketInventoryConfigurationsOutput
            {
                ContinuationToken = request.ContinuationToken,
                InventoryConfigurationList = page.Count == 0 ? null : page,
                IsTruncated = truncated,
                NextContinuationToken = truncated ? EncodeConfigurationToken(bucket, page[^1].Id!) : null,
            });
        }
    }

    /// <summary>Deletes an inventory configuration; one that isn't there is <c>NoSuchConfiguration</c>.</summary>
    public override Task<DeleteBucketInventoryConfigurationOutput> DeleteBucketInventoryConfigurationAsync(DeleteBucketInventoryConfigurationRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            Inventory(bucket, request.Id);
            bucket.Inventory.Remove(request.Id!);
            return Task.FromResult(new DeleteBucketInventoryConfigurationOutput());
        }
    }

    private static InventoryConfiguration Inventory(S3Bucket bucket, string? id) =>
        id is not null && bucket.Inventory.TryGetValue(id, out var configuration)
            ? configuration
            : throw new S3Exception("NoSuchConfiguration", "The specified configuration does not exist.", HttpStatusCode.NotFound);
}
