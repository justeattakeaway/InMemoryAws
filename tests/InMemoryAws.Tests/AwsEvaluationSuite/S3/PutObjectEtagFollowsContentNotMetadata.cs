// Translated from behavioral/s3/check_put_object_etag_follows_content_not_metadata.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-etag-follows-content-not-metadata</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectEtagFollowsContentNotMetadata
{
    private const string Check = "put-object-etag-follows-content-not-metadata";
    private static readonly byte[] First = "ledger export, revision one\n"u8.ToArray();
    private static readonly byte[] Second = "ledger export, revision two, with one more line\n"u8.ToArray();

    /// <summary>
    /// An object's ETag reflects its bytes, not its metadata: rewriting the same bytes with new
    /// metadata keeps the ETag while the new metadata is served, and new bytes give a new ETag.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_Object.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-etag-follows-content-not-metadata")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-etagmd-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        const string key = "exports/ledger.txt";

        var first = await s3.PutObjectAsync(Put(bucket, key, First, "text/plain", null, ("revision", "a")));
        Ensure(
            first.ETag == S3Fidelity.Md5ETag(First),
            $"the first write returned ETag {Py.Repr(first.ETag)}, expected the MD5 {Py.Repr(S3Fidelity.Md5ETag(First))}");

        var second = await s3.PutObjectAsync(Put(bucket, key, First, "application/octet-stream", "no-store", ("revision", "b"), ("owner", "finance")));
        Ensure(second.ETag == first.ETag, $"rewriting the same bytes with new metadata changed the ETag from {Py.Repr(first.ETag)} to {Py.Repr(second.ETag)}");
        var metadata = new Dictionary<string, string> { ["revision"] = "b", ["owner"] = "finance" };
        var head = await s3.GetObjectMetadataAsync(bucket, key);
        var served = (head.ETag, head.Headers.ContentType, head.Headers.CacheControl, S3Fidelity.UserMetadata(head.Metadata));
        Ensure(
            Py.Equal(served, (first.ETag, "application/octet-stream", "no-store", metadata)),
            $"after the metadata-only rewrite HeadObject served {Py.Repr(served)}");

        var third = await s3.PutObjectAsync(Put(bucket, key, Second, "application/octet-stream", "no-store", ("revision", "b"), ("owner", "finance")));
        Ensure(
            third.ETag == S3Fidelity.Md5ETag(Second) && third.ETag != first.ETag,
            $"new bytes under the same metadata returned ETag {Py.Repr(third.ETag)}, expected {Py.Repr(S3Fidelity.Md5ETag(Second))}");
        using var got = await s3.GetObjectAsync(bucket, key);
        var state = (await S3Fidelity.ReadBody(got), got.ETag, S3Fidelity.UserMetadata(got.Metadata));
        Ensure(Py.Equal(state, (Second, third.ETag, metadata)), $"GetObject served {Py.Repr(state)} after the content rewrite");
    }

    private static PutObjectRequest Put(string bucket, string key, byte[] body, string contentType, string? cacheControl, params (string Name, string Value)[] metadata)
    {
        var request = new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(body), ContentType = contentType };
        if (cacheControl is not null)
        {
            request.Headers.CacheControl = cacheControl;
        }

        foreach (var (name, value) in metadata)
        {
            request.Metadata.Add(name, value);
        }

        return request;
    }
}
