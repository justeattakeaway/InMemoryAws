// Translated from behavioral/s3/check_s3_itc_restore_rejected_for_an_object_in_the_frequent_access_tier.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-restore-rejected-for-an-object-in-the-frequent-access-tier</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcRestoreRejectedForAnObjectInTheFrequentAccessTier
{
    /// <summary>
    /// RestoreObject on a non-archived Intelligent-Tiering object is InvalidObjectState (403).
    /// Only archive-tier objects can be restored; the refused object stays INTELLIGENT_TIERING with no
    /// Restore header.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-restore-rejected-for-an-object-in-the-frequent-access-tier")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-rst-");
        await S3Fidelity.PutWithClass(s3, bucket, Key, "hot"u8.ToArray(), "INTELLIGENT_TIERING");
        var control = await S3Fidelity.GetBytes(s3, bucket, Key);
        Ensure(control.SequenceEqual("hot"u8.ToArray()), $"the positive control read must return the bytes; got {Py.Repr(control)}");
        var error = await S3Fidelity.Error(() => S3Fidelity.Restore(s3, bucket, Key, 1), "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            error.Code == "InvalidObjectState",
            $"restoring a non-archived Intelligent-Tiering object must be InvalidObjectState; got {Py.Repr(error.Code)}");
        Ensure((int)error.StatusCode == 403, $"InvalidObjectState must carry HTTP 403; got {Py.Repr((int)error.StatusCode)}");
        Ensure(
            error.Message == "Restore is not allowed for the object's current storage class",
            $"InvalidObjectState must carry S3's own message; got {Py.Repr(error.Message)}");
        var (head, restore) = await S3Fidelity.HeadWithRestore(s3, bucket, Key);
        Ensure(
            restore is null && head.StorageClass?.Value == "INTELLIGENT_TIERING",
            $"a refused restore must leave the object unchanged; Head reports Restore={Py.Repr(restore)}, " +
            $"StorageClass={Py.Repr(head.StorageClass?.Value)}");
    }

    private const string Key = "documents/hot.txt";
}
