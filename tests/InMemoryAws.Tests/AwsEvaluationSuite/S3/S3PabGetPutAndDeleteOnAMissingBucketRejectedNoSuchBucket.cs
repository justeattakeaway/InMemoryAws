// Translated from behavioral/s3/check_s3_pab_get_put_and_delete_on_a_missing_bucket_rejected_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-get-put-and-delete-on-a-missing-bucket-rejected-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabGetPutAndDeleteOnAMissingBucketRejectedNoSuchBucket
{
    /// <summary>
    /// Get, Put and Delete of the public access block on a never-created bucket are all NoSuchBucket.
    /// The positive control reads back a full block on a bucket that does exist, so the ghost's
    /// rejection is known to mean "gone", not "this target rejects everything".
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-get-put-and-delete-on-a-missing-bucket-rejected-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var real = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-real-", _ => { });
        var ghost = FidelityContext.UniqueName("sim2real-scn-pab-ghost-");
        const string succeeded = "the call succeeded where real AWS rejects it";

        var errors = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal)
        {
            ["get"] = await S3Fidelity.ErrorPair(() => s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = ghost }), succeeded),
            ["put"] = await S3Fidelity.ErrorPair(() => S3Fidelity.PutPab(s3, ghost, acls: true, ignoreAcls: true, policy: true, restrict: true), succeeded),
            ["delete"] = await S3Fidelity.ErrorPair(() => s3.DeletePublicAccessBlockAsync(new DeletePublicAccessBlockRequest { BucketName = ghost }), succeeded),
        };
        foreach (var (op, err) in errors)
        {
            Ensure(
                err == ("NoSuchBucket", "The specified bucket does not exist"),
                $"{op}PublicAccessBlock on a bucket that was never created must raise NoSuchBucket with S3's own message; got {S3Fidelity.Repr(err)}");
        }

        Ensure(
            S3Fidelity.SamePab(await S3Fidelity.PabDocument(s3, real), S3Fidelity.PabDict(true, true, true, true)),
            "the positive control must read a full block on the bucket that does exist");
    }
}
