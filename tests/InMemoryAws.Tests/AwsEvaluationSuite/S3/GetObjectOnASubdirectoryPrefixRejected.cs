// Translated from behavioral/s3/check_get_object_on_a_subdirectory_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.get-object-on-a-subdirectory-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetObjectOnASubdirectoryPrefixRejected
{
    private const string EstateKey = "documents/sample.txt";

    private static readonly byte[] EstateBody = "Hello world!!."u8.ToArray();

    /// <summary>
    /// GetObject and HeadObject on a listed CommonPrefix fail NoSuchKey/404: the prefix is derived
    /// from a real key, not a stored object, so reading it as a key must fail while the object under
    /// it, and a later listing, both still read correctly with nothing newly materialized.
    /// </summary>
    [Test]
    [DisplayName("s3.get-object-on-a-subdirectory-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-subdir-");

        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = EstateKey, InputStream = new MemoryStream(EstateBody) });
        var listed = (await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Delimiter = "/" })).CommonPrefixes ?? [];
        Ensure(listed.SequenceEqual(["documents/"]), $"the listing should derive ['documents/'], got {Py.Repr(listed)}");

        var got = await S3Fidelity.ErrorPair(() => s3.GetObjectAsync(bucket, listed[0]), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            got == ("NoSuchKey", "The specified key does not exist."),
            $"GetObject on the derived prefix returned {S3Fidelity.Repr(got)}, expected ('NoSuchKey', 'The specified key does not exist.')");

        var (_, headError) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, listed[0]));
        var headStatus = headError is null ? 200 : (int)headError.StatusCode;
        Ensure(headStatus == 404, $"HeadObject on the derived prefix answered HTTP {headStatus}, expected 404");

        var body = await S3Fidelity.GetBytes(s3, bucket, EstateKey);
        Ensure(body.SequenceEqual(EstateBody), $"positive control: the object reads {Py.Repr(body)}, expected {Py.Repr(EstateBody)}");
        var keys = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket })).S3Objects ?? []).Select(o => o.Key).ToList();
        Ensure(keys.SequenceEqual([EstateKey]), $"the failed reads must not have created a marker; keys are {Py.Repr(keys)}");
    }
}
