// Translated from behavioral/s3/check_s3_pab_empty_configuration_put_rejected_invalid_request.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-pab-empty-configuration-put-rejected-invalid-request</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3PabEmptyConfigurationPutRejectedInvalidRequest
{
    /// <summary>
    /// A PutPublicAccessBlock naming no member at all is refused InvalidRequest, not accepted as four
    /// Falses that would unblock the bucket, and the stored block survives unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-pab-empty-configuration-put-rejected-invalid-request")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-scn-pab-empty-", _ => { });

        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutPab(s3, bucket), "the call succeeded; real AWS rejects it");
        Ensure(code == "InvalidRequest", $"a PublicAccessBlockConfiguration with no member must be refused InvalidRequest; got {Py.Repr(code)}");
        Ensure(message == "Must specify at least one configuration.", $"expected the exact refusal message; got {Py.Repr(message)}");
        var after = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(
            S3Fidelity.SamePab(after, S3Fidelity.PabDict(true, true, true, true)),
            $"the refused put must leave the creation default in place, all four True; got {Py.Repr(after)}");

        // Positive control: one member is enough, and it replaces the document.
        await S3Fidelity.PutPab(s3, bucket, policy: true);
        var one = await S3Fidelity.PabDocument(s3, bucket);
        Ensure(
            S3Fidelity.SamePab(one, S3Fidelity.PabDict(false, false, true, false)),
            $"a single-member put must be accepted and read back with the other three False; got {Py.Repr(one)}");
    }
}
