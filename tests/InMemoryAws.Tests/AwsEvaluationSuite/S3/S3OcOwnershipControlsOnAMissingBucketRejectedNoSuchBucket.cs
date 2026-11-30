// Translated from behavioral/s3/check_s3_oc_ownership_controls_on_a_missing_bucket_rejected_no_such_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-ownership-controls-on-a-missing-bucket-rejected-no-such-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcOwnershipControlsOnAMissingBucketRejectedNoSuchBucket
{
    /// <summary>
    /// Get, Put and Delete of ownership controls on a missing bucket are all NoSuchBucket. Both that
    /// and OwnershipControlsNotFoundError are 404s; the control reads an existing bucket.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-ownership-controls-on-a-missing-bucket-rejected-no-such-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var present = await S3Fidelity.NewBucket(ctx, "sim2real-oc-here-", _ => { });
        var missing = FidelityContext.UniqueName("sim2real-oc-gone-");
        const string succeeded = "the call succeeded where real AWS rejects it";
        var errors = new Dictionary<string, (string? Code, string? Message)>(StringComparer.Ordinal)
        {
            ["get"] = await S3Fidelity.ErrorPair(() => s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = missing }), succeeded),
            ["put"] = await S3Fidelity.ErrorPair(() => S3Fidelity.PutOwnership(s3, missing, "ObjectWriter"), succeeded),
            ["delete"] = await S3Fidelity.ErrorPair(() => s3.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = missing }), succeeded),
        };
        var codes = errors.ToDictionary(p => p.Key, p => p.Value.Code, StringComparer.Ordinal);
        Ensure(
            codes.Values.All(c => c == "NoSuchBucket"),
            $"every ownership-controls op on a missing bucket must be NoSuchBucket; got {Py.Repr(codes)}");
        foreach (var (op, (_, message)) in errors)
        {
            Ensure(
                message == "The specified bucket does not exist",
                $"{op}: NoSuchBucket must carry S3's own message; got {Py.Repr(message)}");
        }

        var rules = await S3Fidelity.OwnershipRules(s3, present);
        Ensure(rules.SequenceEqual(["BucketOwnerEnforced"]), $"control: the existing bucket reads its rule; got {Py.Repr(rules)}");
    }
}
