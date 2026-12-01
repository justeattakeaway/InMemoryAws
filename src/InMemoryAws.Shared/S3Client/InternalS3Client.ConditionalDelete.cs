using InMemoryAws.S3.Model;

namespace InMemoryAws.S3;

/// <summary>Conditional deletes.</summary>
internal sealed partial class InternalS3Client
{
    /// <summary>
    /// A DeleteObjects entry's own conditions (<c>ETag</c>, <c>LastModifiedTime</c>, <c>Size</c>), each
    /// checked against the version the entry deletes: one that fails is <c>PreconditionFailed</c> for that
    /// entry alone, and an entry with conditions on a key with no object is <c>NoSuchKey</c>.
    /// </summary>
    private static void CheckDeleteConditions(S3Bucket bucket, string key, ObjectIdentifier item)
    {
        if (item.ETag is null && item.LastModifiedTime is null && item.Size is null)
        {
            return;
        }

        var target = item.VersionId is { } versionId ? bucket.Version(key, versionId) : bucket.Current(key);
        if (target is null || target.IsDeleteMarker)
        {
            throw S3Errors.NoSuchKey(key);
        }

        if ((item.ETag is { } etag && !ETagMatches(etag, target.ETag))
            || (item.LastModifiedTime is { } lastModified && lastModified.ToUniversalTime() != target.LastModified)
            || (item.Size is { } size && size != target.Size))
        {
            throw S3Errors.PreconditionFailed("If-Match");
        }
    }

    /// <summary>
    /// DeleteObject's conditions: <c>If-Match</c> (the current version's ETag), and
    /// <c>x-amz-if-match-last-modified-time</c> and <c>x-amz-if-match-size</c> (its last-modified time and
    /// size). One that fails is <c>PreconditionFailed</c>, and a key with no current version is
    /// <c>NoSuchKey</c>. <c>x-amz-if-match-size</c> is a directory bucket's: a general purpose bucket
    /// refuses it as <c>NotImplemented</c>, whatever the size.
    /// </summary>
    private static void CheckDeleteIfMatch(S3Bucket bucket, string key, DeleteObjectRequest request)
    {
        if (request.IfMatchSize is not null && !bucket.IsDirectory)
        {
            throw S3Errors.NotImplemented();
        }

        if (request.IfMatch is null && request.IfMatchLastModifiedTime is null && request.IfMatchSize is null)
        {
            return;
        }

        if (bucket.Current(key) is not { IsDeleteMarker: false } current)
        {
            throw S3Errors.NoSuchKey(key);
        }

        if ((request.IfMatch is { } ifMatch && ifMatch.Trim() != "*" && !string.Equals(ifMatch.Trim().Trim('"'), current.ETag.Trim('"'), StringComparison.Ordinal))
            || (request.IfMatchLastModifiedTime is { } lastModified && lastModified.ToUniversalTime() != current.LastModified)
            || (request.IfMatchSize is { } size && size != current.Size))
        {
            throw S3Errors.PreconditionFailed("If-Match");
        }
    }
}
