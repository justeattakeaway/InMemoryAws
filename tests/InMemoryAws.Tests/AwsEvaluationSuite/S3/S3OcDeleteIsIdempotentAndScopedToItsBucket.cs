// Translated from behavioral/s3/check_s3_oc_delete_is_idempotent_and_scoped_to_its_bucket.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-delete-is-idempotent-and-scoped-to-its-bucket</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcDeleteIsIdempotentAndScopedToItsBucket
{
    private const string NotFoundMessage = "The bucket ownership controls were not found";

    /// <summary>
    /// DeleteBucketOwnershipControls answers an empty body twice and spares a sibling's rule. The target
    /// then reads OwnershipControlsNotFoundError while the sibling keeps ObjectWriter.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-delete-is-idempotent-and-scoped-to-its-bucket")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var target = await S3Fidelity.NewBucket(ctx, "sim2real-oc-del-", _ => { });
        var sibling = await S3Fidelity.NewBucket(ctx, "sim2real-oc-sib-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);

        // _body(resp): the response minus ResponseMetadata. DeleteBucketOwnershipControls has no output
        // members, so its body is {} exactly when it answers 204 No Content.
        var first = await s3.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = target });
        var second = await s3.DeleteBucketOwnershipControlsAsync(new DeleteBucketOwnershipControlsRequest { BucketName = target });
        Ensure(
            first.HttpStatusCode == HttpStatusCode.NoContent && second.HttpStatusCode == HttpStatusCode.NoContent,
            $"both deletes must answer an empty body (204), the repeat included; got {(int)first.HttpStatusCode} then {(int)second.HttpStatusCode}");
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.GetBucketOwnershipControlsAsync(new GetBucketOwnershipControlsRequest { BucketName = target }),
            "the call succeeded; real AWS rejects it");
        Ensure(
            code == "OwnershipControlsNotFoundError",
            "after the deletes the target must have no ownership controls; GetBucketOwnershipControls " +
            $"answered {Py.Repr(code)}");
        Ensure(
            message == NotFoundMessage,
            $"the not-found answer must carry the exact message {Py.Repr(NotFoundMessage)}; got {Py.Repr(message)}");
        var rules = await S3Fidelity.OwnershipRules(s3, sibling);
        Ensure(
            rules.SequenceEqual(["ObjectWriter"]),
            $"deleting {Py.Repr(target)}'s controls must not touch {Py.Repr(sibling)}; it now reads {Py.Repr(rules)}");
    }
}
