// Translated from behavioral/s3/check_s3_objver_get_by_version_id_returns_the_noncurrent_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-get-by-version-id-returns-the-noncurrent-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverGetByVersionIdReturnsTheNoncurrentBytes
{
    /// <summary>
    /// A version id is a handle: GetObject with it returns THAT version's bytes.
    ///
    /// After an overwrite, a VersionId-qualified GetObject must return the original body with its own
    /// ETag and Content-Type, while the unqualified read returns the overwrite.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-get-by-version-id-returns-the-noncurrent-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-getv-");
        var puts = await SeedEstate(ctx, bucket);
        var body2 = "v2 production data"u8.ToArray();
        var second = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = ProdKey, InputStream = new MemoryStream(body2), ContentType = "application/json" });

        using var old = await S3Fidelity.GetObject(s3, bucket, ProdKey, r => r.VersionId = puts.Prod.VersionId);
        var oldBody = await S3Fidelity.ReadBody(old);
        Ensure(oldBody.AsSpan().SequenceEqual(ProdBody), $"the first version's bytes must be {Py.Repr(ProdBody)}; got {Py.Repr(oldBody)}");
        var oldShape = (old.VersionId, old.ETag, old.Headers.ContentType);
        Ensure(
            oldShape == (puts.Prod.VersionId, puts.Prod.ETag, "text/plain"),
            $"the noncurrent version keeps its own id, ETag and Content-Type; got {Py.Repr(oldShape)}");
        using var cur = await s3.GetObjectAsync(bucket, ProdKey);
        var curBody = await S3Fidelity.ReadBody(cur);
        var curShape = (curBody, cur.VersionId, cur.Headers.ContentType);
        Ensure(
            Py.Equal(curShape, (body2, second.VersionId, "application/json")),
            $"the unqualified read must return the overwrite; got {Py.Repr(curShape)}");
    }
}
