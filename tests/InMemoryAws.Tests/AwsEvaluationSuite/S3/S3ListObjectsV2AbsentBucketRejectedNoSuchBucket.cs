// Translated from behavioral/s3/check_s3_list_objects_v2_absent_bucket_rejected_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-list-objects-v2-absent-bucket-rejected-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ListObjectsV2AbsentBucketRejectedNoSuchBucket
{
    private static readonly (string, string) NoSuchBucket = ("NoSuchBucket", "The specified bucket does not exist");

    /// <summary>
    /// A never-created bucket rejects ListObjectsV2 NoSuchBucket, not an empty listing. A real but
    /// EMPTY bucket lists zero keys successfully (the control); an absent one raises NoSuchBucket on
    /// ListObjectsV2 and the bare 404 on HeadObject.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-list-objects-v2-absent-bucket-rejected-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var empty = await Bucket(ctx, "sim2real-scn-empty-");
        var resp = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = empty });
        Ensure(
            resp.KeyCount == 0 && (resp.S3Objects ?? []).Count == 0,
            $"an existing empty bucket lists zero keys and no Contents; got KeyCount={Py.Repr(resp.KeyCount)}");

        var absent = FidelityContext.UniqueName("sim2real-scn-absent-");
        var err = await S3Fidelity.ClientError(
            () => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = absent }),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            err == NoSuchBucket,
            $"listing the never-created bucket {Py.Repr(absent)} must fail NoSuchBucket with {Py.Repr(NoSuchBucket.Item2)}; got {Py.Repr(err)}");
        var (code, _) = await S3Fidelity.ClientError(
            () => S3Fidelity.HeadObject(s3, absent, Dir1 + Leaf),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(code == "404", $"HeadObject in an absent bucket must fail with the bare 404; got {Py.Repr(code)}");
    }
}
