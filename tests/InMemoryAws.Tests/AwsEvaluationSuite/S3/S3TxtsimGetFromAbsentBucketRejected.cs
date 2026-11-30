// Translated from behavioral/s3/check_s3_txtsim_get_from_absent_bucket_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3TxtSimEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-txtsim-get-from-absent-bucket-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3TxtsimGetFromAbsentBucketRejected
{
    private static byte[] Body => "sample text file uploaded to S3."u8.ToArray();

    /// <summary>
    /// GetObject, ListObjectsV2 and GetBucketLocation against a bucket name nobody created are each
    /// rejected with NoSuchBucket — never NoSuchKey, AccessDenied or an empty listing — while the same
    /// calls against the real bucket succeed.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-txtsim-get-from-absent-bucket-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var estate = FidelityContext.UniqueName("sim2real-txtsim-");
        var real = await MakeBucket(ctx, $"{estate}-target");
        var ghost = $"{estate}-never-created";
        var s3 = ctx.S3;
        await Put(s3, real, "dev_data.txt", Body);

        var codes = new Dictionary<string, string?>
        {
            ["GetObject"] = await ErrorCode(() => S3Fidelity.GetObject(s3, ghost, "dev_data.txt")),
            ["ListObjectsV2"] = await ErrorCode(() => s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = ghost })),
            ["GetBucketLocation"] = await ErrorCode(() => s3.GetBucketLocationAsync(new GetBucketLocationRequest { BucketName = ghost })),
        };
        Ensure(
            codes.Values.All(c => c == "NoSuchBucket"),
            $"every read against a bucket that does not exist must be NoSuchBucket; got {Py.Repr(codes)}");
        Ensure(!(await AllBucketNames(s3, estate)).Contains(ghost), $"the rejected reads must not create {Py.Repr(ghost)}");

        Ensure((await Keys(s3, real)).SequenceEqual(["dev_data.txt"]), "control: the real bucket must list its one key");
        var body = await S3Fidelity.GetBytes(s3, real, "dev_data.txt");
        Ensure(body.AsSpan().SequenceEqual(Body), $"control: the real bucket's object must read back {Py.Repr(Body)}; got {Py.Repr(body)}");
    }
}
