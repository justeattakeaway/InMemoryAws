// Translated from behavioral/s3/check_s3_oc_create_bucket_unknown_object_ownership_rejected_invalid_argument.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-create-bucket-unknown-object-ownership-rejected-invalid-argument</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcCreateBucketUnknownObjectOwnershipRejectedInvalidArgument
{
    private const string OwnershipMessage = "Invalid x-amz-object-ownership header: BucketOwnerOnly";

    /// <summary>
    /// CreateBucket with an unknown x-amz-object-ownership is InvalidArgument and creates nothing.
    /// Creating the same name with a valid value right after proves no half-created bucket remained.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-create-bucket-unknown-object-ownership-rejected-invalid-argument")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-oc-cbenum-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectOwnership = new ObjectOwnership("BucketOwnerOnly")),
            "the call succeeded; real AWS rejects it, so there is no error code");
        Ensure(
            code == "InvalidArgument",
            $"an unknown x-amz-object-ownership header on CreateBucket must be InvalidArgument; got {Py.Repr(code)}");
        Ensure(
            message == OwnershipMessage,
            $"the InvalidArgument refusal must carry the exact message {Py.Repr(OwnershipMessage)}; got {Py.Repr(message)}");
        await S3Fidelity.CreateNamedBucket(ctx, bucket, r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["ObjectWriter"]),
            $"positive control: the same name created with a valid value must carry it; got {Py.Repr(rules)}");
    }
}
