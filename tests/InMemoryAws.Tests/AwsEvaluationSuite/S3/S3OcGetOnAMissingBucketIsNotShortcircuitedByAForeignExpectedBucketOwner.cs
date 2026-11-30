// Translated from behavioral/s3/check_s3_oc_get_on_a_missing_bucket_is_not_shortcircuited_by_a_foreign_expected_bucket_owner.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-get-on-a-missing-bucket-is-not-shortcircuited-by-a-foreign-expected-bucket-owner</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcGetOnAMissingBucketIsNotShortcircuitedByAForeignExpectedBucketOwner
{
    /// <summary>
    /// GetBucketOwnershipControls on a bucket that was never created is NoSuchBucket even when
    /// ExpectedBucketOwner names a foreign account: the existence check is not short-circuited by the
    /// owner guard, so the error never depends on which account id the caller guessed.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-get-on-a-missing-bucket-is-not-shortcircuited-by-a-foreign-expected-bucket-owner")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var mine = ctx.Account;
        const string foreign = "111122223333";
        var missing = FidelityContext.UniqueName("sim2real-oc-ebo-missing-");

        foreach (var owner in new[] { foreign, mine })
        {
            var (code, message) = await S3Fidelity.ErrorPair(
                () => s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = missing, ExpectedBucketOwner = owner }),
                "the call succeeded where real AWS rejects it");
            Ensure(
                code == "NoSuchBucket",
                $"a bucket that was never created must be NoSuchBucket regardless of ExpectedBucketOwner={Py.Repr(owner)}; got {Py.Repr(code)}");
            Ensure(
                message == "The specified bucket does not exist",
                $"NoSuchBucket must carry S3's own message for ExpectedBucketOwner={Py.Repr(owner)}; got {Py.Repr(message)}");
        }

        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-ebo-", _ => { });
        var response = await s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = bucket, ExpectedBucketOwner = mine });
        List<string?> rules = [.. (response.OwnershipControls?.Rules ?? []).Select(r => r.ObjectOwnership?.Value)];
        Ensure(
            rules.SequenceEqual(["BucketOwnerEnforced"]),
            $"positive control: once the bucket exists, the owner's own account id reads its rule; got {Py.Repr(rules)}");
    }
}
