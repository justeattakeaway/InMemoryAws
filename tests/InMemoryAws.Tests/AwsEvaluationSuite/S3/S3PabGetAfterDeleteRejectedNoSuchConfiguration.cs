// Translated from behavioral/s3/check_s3_pab_get_after_delete_rejected_no_such_configuration.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-get-after-delete-rejected-no-such-configuration</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabGetAfterDeleteRejectedNoSuchConfiguration
{
    /// <summary>
    /// After DeletePublicAccessBlock a read raises NoSuchPublicAccessBlockConfiguration, not four
    /// Falses, and a put/delete cycle returns to that same boundary every time, not just once.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-get-after-delete-rejected-no-such-configuration")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-del-", _ => { });

        await s3.DeletePublicAccessBlockAsync(new DeletePublicAccessBlockRequest { BucketName = bucket });
        var first = await S3Fidelity.ErrorPair(
            () => s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            first == NoSuchPab,
            $"reading the block of a bucket whose block was deleted must raise NoSuchPublicAccessBlockConfiguration; got {S3Fidelity.Repr(first)}");

        var status = (int)(await s3.DeletePublicAccessBlockAsync(new DeletePublicAccessBlockRequest { BucketName = bucket })).HttpStatusCode;
        Ensure(status == 204, $"deleting an already-absent block must still succeed with 204; got {Py.Repr(status)}");

        await S3Fidelity.PutPab(s3, bucket, ignoreAcls: true, policy: true, restrict: true);
        var restored = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(
            S3Fidelity.SamePab(restored, S3Fidelity.PabDict(false, true, true, true)),
            $"the control must re-create the block and read it back before the cycle is repeated; got {Py.Repr(restored)}");

        await s3.DeletePublicAccessBlockAsync(new DeletePublicAccessBlockRequest { BucketName = bucket });
        var second = await S3Fidelity.ErrorPair(
            () => s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            second == NoSuchPab,
            $"a second put/delete cycle must return to the same not-configured boundary, not a leftover partial document; got {S3Fidelity.Repr(second)}");
    }

    /// <summary>S3's refusal of a bucket with no public access block document, exact code and message.</summary>
    private static readonly (string? Code, string? Message) NoSuchPab =
        ("NoSuchPublicAccessBlockConfiguration", "The public access block configuration was not found");
}
