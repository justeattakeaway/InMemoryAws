// Translated from behavioral/s3/check_default_retention_mode_outside_governance_and_compliance_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.default-retention-mode-outside-governance-and-compliance-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DefaultRetentionModeOutsideGovernanceAndComplianceRejected
{
    private const string Check = "default-retention-mode-outside-governance-and-compliance-rejected";

    /// <summary>
    /// A bucket's default retention mode takes GOVERNANCE or COMPLIANCE, either replacing the other;
    /// a lower-case mode is refused and the stored default stays as it was. No object is written.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_DefaultRetention.html
    /// </summary>
    [Test]
    [DisplayName("s3.default-retention-mode-outside-governance-and-compliance-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // boto3 sends the mode as written; the .NET SDK corrects "governance" to its constant
        // "GOVERNANCE", so while `asWritten` is set the hook puts the lower-case mode back.
        var asWritten = false;
        var s3 = ctx.S3ClientBeforeSign(request =>
        {
            if (asWritten && request.OriginalRequest is PutObjectLockConfigurationRequest)
            {
                S3Fidelity.ReplaceInRequestBody(request, ">GOVERNANCE<", ">governance<");
            }
        });
        var bucket = await S3Fidelity.TaggedObjectLockBucket(ctx, "sim2real-rmode-", Check);

        await S3Fidelity.PutDefaultRetention(s3, bucket, "GOVERNANCE", days: 1);
        var first = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(first, Expected("GOVERNANCE")), $"the GOVERNANCE default read back as {Py.Repr(first)}");

        await S3Fidelity.PutDefaultRetention(s3, bucket, "COMPLIANCE", days: 1);
        var second = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(second, Expected("COMPLIANCE")), $"replacing GOVERNANCE with COMPLIANCE read back as {Py.Repr(second)}");

        asWritten = true;
        (string? Code, string? Message) got;
        try
        {
            got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutDefaultRetention(s3, bucket, "governance", days: 1), "the request was accepted");
        }
        finally
        {
            asWritten = false;
        }

        Ensure(got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"the lower-case mode 'governance' answered {S3Fidelity.Repr(got)}");
        var kept = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(kept, Expected("COMPLIANCE")), $"the refused mode changed the stored default to {Py.Repr(kept)}");

        await S3Fidelity.PutDefaultRetention(s3, bucket, "GOVERNANCE", days: 1);
        var back = await S3Fidelity.DefaultRetentionDict(s3, bucket);
        Ensure(Py.Equal(back, Expected("GOVERNANCE")), $"the legal neighbour GOVERNANCE, sent after the refusal, read back as {Py.Repr(back)}");
    }

    private static Dictionary<string, object?> Expected(string mode) => new() { ["Mode"] = mode, ["Days"] = 1 };
}
