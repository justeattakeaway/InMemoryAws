// Translated from behavioral/s3/check_get_object_attributes_directory_bucket_non_null_version_id_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-attributes-directory-bucket-non-null-version-id-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectAttributesDirectoryBucketNonNullVersionIdRejected
{
    private const string Key = "reports/attributes.txt";

    /// <summary>A general-purpose-bucket-shaped version id: directory buckets accept only the literal "null".</summary>
    private const string ForeignVersion = "3sL4kqtJlcpXroDTDmJ.rmSpXd3dIbrHY";

    private static readonly byte[] Body = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("object whose attributes are read back\n", 25)));

    /// <summary>
    /// GetObjectAttributes on a directory bucket answers for VersionId "null" exactly as for no
    /// version, and refuses any other version id because directory buckets keep no versions.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-attributes-directory-bucket-non-null-version-id-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.DirectoryBucket(ctx, ctx.S3Control, "sim2real-dbattr");
        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) });

        // A directory bucket's GetObjectAttributes ETag is the quoted value PutObject returned.
        (string?, long?, string?) want = (put.ETag, Body.Length, "EXPRESS_ONEZONE");
        var plain = await Attributes(s3, bucket);
        Ensure(plain == want, $"GetObjectAttributes without a version returned {Repr(plain)}, want {Repr(want)}");
        var withNull = await Attributes(s3, bucket, "null");
        Ensure(withNull == want, $"GetObjectAttributes with VersionId \"null\" returned {Repr(withNull)}, want {Repr(want)}");

        var got = await S3Fidelity.ErrorPair(() => Attributes(s3, bucket, ForeignVersion), "a non-null version id on a directory bucket answered");
        (string?, string?) wantErr = ("InvalidArgument", "Invalid version id specified");
        Ensure(got == wantErr, $"GetObjectAttributes with a version id raised {S3Fidelity.Repr(got)}, want {S3Fidelity.Repr(wantErr)}");
        var head = await s3.GetObjectMetadataAsync(bucket, Key);
        Ensure(head.ContentLength == Body.Length, $"the object read back as {head.ContentLength} bytes after the refusal, want {Body.Length}");
    }

    private static async Task<(string? ETag, long? ObjectSize, string? StorageClass)> Attributes(IAmazonS3 s3, string bucket, string? versionId = null)
    {
        var r = await s3.GetObjectAttributesAsync(new GetObjectAttributesRequest
        {
            BucketName = bucket,
            Key = Key,
            VersionId = versionId,
            ObjectAttributes = [ObjectAttributes.ETag, ObjectAttributes.ObjectSize, ObjectAttributes.StorageClass],
        });
        return (r.ETag, r.ObjectSize, r.StorageClass?.Value);
    }

    private static string Repr((string? ETag, long? ObjectSize, string? StorageClass) a) =>
        $"{{'ETag': {Py.Repr(a.ETag)}, 'ObjectSize': {Py.Repr(a.ObjectSize)}, 'StorageClass': {Py.Repr(a.StorageClass)}}}";
}
