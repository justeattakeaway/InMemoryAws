// Translated from behavioral/s3/check_s3_get_object_if_match_foreign_etag_rejected_precondition_failed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3BucketCompare;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-get-object-if-match-foreign-etag-rejected-precondition-failed</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3GetObjectIfMatchForeignEtagRejectedPreconditionFailed
{
    private const string Check = "s3-get-object-if-match-foreign-etag-rejected-precondition-failed";
    private const string Unexpected = "the call succeeded; real AWS rejects it, so there is no error code";

    /// <summary>
    /// GetObject's If-Match compares the literal stored ETag value, not the identity of whatever
    /// object it came from: a value equal to it from an unrelated, different-bucket object succeeds,
    /// a different-content object's ETag is PreconditionFailed, and If-None-Match on it is 304.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-get-object-if-match-foreign-etag-rejected-precondition-failed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        (string, string)[] tags = [("sim2real", Check)];
        var b1 = await Bucket(ctx, "sim2real-scn-ifm1-", tags: tags);
        var b2 = await Bucket(ctx, "sim2real-scn-ifm2-", tags: tags);
        await Put(s3, b1, Dir1 + Leaf, Body);
        var same = (await Put(s3, b2, Dir2 + Leaf, Body)).ETag;
        var foreign = (await Put(s3, b2, Dir2 + "other.txt", "Goodbye world!"u8.ToArray())).ETag;
        Ensure(foreign != same, $"the foreign body must hash differently; both are {Py.Repr(same)}");

        using (var response = await S3Fidelity.GetObject(s3, b1, Dir1 + Leaf, r => r.EtagToMatch = same))
        {
            var ok = await S3Fidelity.ReadBody(response);
            Ensure(ok.AsSpan().SequenceEqual(Body), $"If-Match with the identical object's ETag must return the body; got {Py.Repr(ok)}");
        }

        var got = await S3Fidelity.ClientError(() => S3Fidelity.GetObject(s3, b1, Dir1 + Leaf, r => r.EtagToMatch = foreign), Unexpected);
        Ensure(
            got == ("PreconditionFailed", "At least one of the pre-conditions you specified did not hold"),
            $"If-Match {Py.Repr(foreign)} does not match the stored {Py.Repr(same)}; expected PreconditionFailed with the pre-condition message; got {Py.Repr(got)}");
        var (code, _) = await S3Fidelity.ClientError(() => S3Fidelity.GetObject(s3, b1, Dir1 + Leaf, r => r.EtagToNotMatch = same), Unexpected);
        Ensure(code == "304", $"If-None-Match on the equal ETag must answer 304; got {Py.Repr(code)}");
    }
}
