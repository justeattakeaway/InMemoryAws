using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>
/// A general purpose bucket's default storage class: the class of objects written to it without an
/// <c>x-amz-storage-class</c> header (PutObject, CopyObject, CreateMultipartUpload, POST uploads).
/// Changing it leaves the objects already stored as they are.
/// </summary>
internal sealed partial class InternalS3Client
{
    /// <summary>
    /// Sets the bucket's default storage class, <c>STANDARD</c> or <c>INTELLIGENT_TIERING</c> as spelled;
    /// a document without one, or with any other value, is <c>MalformedXML</c>. A directory bucket
    /// has no default (<c>NotImplemented</c>, in <see cref="CheckDirectoryOperation"/>).
    /// </summary>
    public override Task<PutBucketDefaultStorageClassOutput> PutBucketDefaultStorageClassAsync(PutBucketDefaultStorageClassRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            var storageClass = request.DefaultStorageClassConfiguration?.DefaultStorageClass;
            if (storageClass is not ("STANDARD" or "INTELLIGENT_TIERING"))
            {
                throw S3Errors.MalformedXml();
            }

            bucket.DefaultStorageClass = storageClass == "STANDARD" ? null : storageClass;
            bucket.DefaultStorageClassSet = true;
            return Task.FromResult(new PutBucketDefaultStorageClassOutput());
        }
    }

    /// <summary>The bucket's default storage class: <c>STANDARD</c> until another is set.</summary>
    public override Task<GetBucketDefaultStorageClassOutput> GetBucketDefaultStorageClassAsync(GetBucketDefaultStorageClassRequest request, CancellationToken cancellationToken)
    {
        lock (Store.Gate)
        {
            var bucket = GetBucket(request.Bucket);
            return Task.FromResult(new GetBucketDefaultStorageClassOutput
            {
                DefaultStorageClassConfiguration = new DefaultStorageClassConfiguration { DefaultStorageClass = bucket.DefaultStorageClass ?? "STANDARD" },
            });
        }
    }

    /// <summary>
    /// The class a write stores: the one <paramref name="requested"/> names (already checked, as
    /// <paramref name="checkedClass"/>), else the bucket's default, else <paramref name="checkedClass"/>
    /// (<c>STANDARD</c>, or a directory bucket's <c>EXPRESS_ONEZONE</c>).
    /// </summary>
    private static string WriteStorageClass(S3Bucket bucket, string? requested, string checkedClass) =>
        requested is null ? bucket.DefaultStorageClass ?? checkedClass : checkedClass;
}

/// <summary>A bucket's default storage class.</summary>
internal sealed partial class S3Bucket
{
    /// <summary>The class set by PutBucketDefaultStorageClass other than <c>STANDARD</c>; null for <c>STANDARD</c>.</summary>
    public string? DefaultStorageClass { get; set; }

    /// <summary>
    /// Whether PutBucketDefaultStorageClass ever set a default (<c>STANDARD</c> included): such a bucket
    /// takes a self-copy with no class header, which applies the default.
    /// </summary>
    public bool DefaultStorageClassSet { get; set; }
}
