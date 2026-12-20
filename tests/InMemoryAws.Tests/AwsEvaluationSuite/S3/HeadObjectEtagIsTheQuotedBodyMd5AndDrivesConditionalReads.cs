// Translated from behavioral/s3/check_head_object_etag_is_the_quoted_body_md5_and_drives_conditional_reads.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.head-object-etag-is-the-quoted-body-md5-and-drives-conditional-reads</summary>
[Category("AwsEvaluationSuite")]
public sealed class HeadObjectEtagIsTheQuotedBodyMd5AndDrivesConditionalReads
{
    private const string Check = "head-object-etag-is-the-quoted-body-md5-and-drives-conditional-reads";

#pragma warning disable CA5351 // S3's ETag, not security.
    private static string QuotedMd5(byte[] body) => "\"" + Convert.ToHexStringLower(MD5.HashData(body)) + "\"";
#pragma warning restore CA5351

    /// <summary>
    /// HeadObject's ETag for a plain PutObject is the body's MD5 hex inside double quotes, the same
    /// string GetObject and ListObjectsV2 carry, and that quoted value gates If-Match/If-None-Match.
    /// </summary>
    [Test]
    [DisplayName("s3.head-object-etag-is-the-quoted-body-md5-and-drives-conditional-reads")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-etagq-");
        const string key = "reports/daily.csv";
        var first = Encoding.UTF8.GetBytes($"day,total\n{bucket},17\n");
        var second = Encoding.UTF8.GetBytes($"day,total\n{bucket},18\n");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var put = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(first) });
        var want = QuotedMd5(first);
        Ensure(put.ETag == want, $"PutObject ETag {Py.Repr(put.ETag)}, expected {Py.Repr(want)}");
        var (head, headers) = await S3Fidelity.WithHeaders(s3, () => s3.GetObjectMetadataAsync(bucket, key));
        var raw = headers.GetValueOrDefault("etag");
        Ensure(raw == want, $"HeadObject ETag header {Py.Repr(raw)}, expected the quoted MD5 {Py.Repr(want)}");
        Ensure(head.ETag == want, $"HeadObject ETag {Py.Repr(head.ETag)}, expected {Py.Repr(want)}");
        using (var got = await s3.GetObjectAsync(bucket, key))
        {
            var body = await S3Fidelity.ReadBody(got);
            Ensure(body.SequenceEqual(first), $"GetObject returned {body.Length} bytes not matching the upload");
            Ensure(got.ETag == head.ETag, $"GetObject ETag {Py.Repr(got.ETag)} differs from HeadObject's {Py.Repr(head.ETag)}");
        }

        var listed = new List<string>();
        string? token = null;
        do
        {
            var page = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, ContinuationToken = token });
            listed.AddRange((page.S3Objects ?? []).Where(o => o.Key == key).Select(o => o.ETag));
            token = page.IsTruncated == true ? page.NextContinuationToken : null;
        }
        while (token is not null);
        Ensure(listed.SequenceEqual([want]), $"ListObjectsV2 carried ETags {Py.Repr(listed)}, expected [{Py.Repr(want)}]");

        // The quoted ETag is the conditional token: If-Match passes, If-None-Match answers 304.
        var matched = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, EtagToMatch = want });
        Ensure(matched.ContentLength == first.Length, $"If-Match head gave ContentLength {matched.ContentLength}");
        var unchanged = S3Fidelity.HeadError(await S3Fidelity.Error(
            () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, EtagToNotMatch = want }),
            "expected a refusal, but the call succeeded"));
        Ensure(unchanged == ("304", "Not Modified"), $"If-None-Match with the current quoted ETag gave {S3Fidelity.Repr(unchanged)}");

        // Overwriting moves the ETag to the new body's quoted MD5; the old one now fails If-Match.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(second) });
        var after = await s3.GetObjectMetadataAsync(bucket, key);
        Ensure(after.ETag == QuotedMd5(second), $"after overwrite HeadObject ETag {Py.Repr(after.ETag)}, expected {Py.Repr(QuotedMd5(second))}");
        var stale = S3Fidelity.HeadError(await S3Fidelity.Error(
            () => s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key, EtagToMatch = want }),
            "expected a refusal, but the call succeeded"));
        Ensure(stale == ("412", "Precondition Failed"), $"If-Match with the superseded ETag gave {S3Fidelity.Repr(stale)}");
        Ensure((await S3Fidelity.GetBytes(s3, bucket, key)).SequenceEqual(second), "GetObject after the overwrite did not serve the second body");
    }
}
