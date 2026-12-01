// Translated from behavioral/s3/check_s3_oc_put_zero_rules_rejected_malformed_xml.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-put-zero-rules-rejected-malformed-xml</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPutZeroRulesRejectedMalformedXml
{
    /// <summary>
    /// An OwnershipControls document with an empty Rules list is MalformedXML, not a clear. An empty
    /// list could plausibly be read as 'clear the controls'; the follow-up read proves the rule was
    /// neither cleared nor replaced.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-put-zero-rules-rejected-malformed-xml")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-zero-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        var (code, message) = await S3Fidelity.ErrorPair(
            () => s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest { BucketName = bucket, OwnershipControls = new OwnershipControls { Rules = [] } }),
            "the call succeeded; real AWS rejects it");
        Ensure(code == "MalformedXML", $"an empty Rules list must be MalformedXML; got {Py.Repr(code)}");
        Ensure(
            message == MalformedXmlMessage,
            $"the MalformedXML refusal must carry the exact message {Py.Repr(MalformedXmlMessage)}; got {Py.Repr(message)}");
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(
            rules.SequenceEqual(["ObjectWriter"]),
            $"the refused empty document must not clear the controls; GetBucketOwnershipControls reports {Py.Repr(rules)}");
    }

    /// <summary>The exact message real AWS returns with this refusal.</summary>
    private const string MalformedXmlMessage = "The XML you provided was not well-formed or did not validate against our published schema";
}
