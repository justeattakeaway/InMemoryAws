// Translated from behavioral/s3/check_s3_oc_put_unknown_object_ownership_rejected_malformed_xml.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-oc-put-unknown-object-ownership-rejected-malformed-xml</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OcPutUnknownObjectOwnershipRejectedMalformedXml
{
    /// <summary>
    /// PutBucketOwnershipControls checks the caller's identity before the body: a foreign
    /// ExpectedBucketOwner is AccessDenied even with a malformed ObjectOwnership value too, and only a
    /// matching owner lets the malformed value surface as MalformedXML; neither changes the rule.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-oc-put-unknown-object-ownership-rejected-malformed-xml")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.NewBucket(ctx, "sim2real-oc-enum-", r => r.ObjectOwnership = ObjectOwnership.ObjectWriter);
        var mine = ctx.Account;
        const string foreign = "111122223333";

        var (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerOnly", foreign), "the call succeeded; real AWS rejects it");
        Ensure(code == "AccessDenied", $"a foreign ExpectedBucketOwner must win over a malformed ObjectOwnership value; got {Py.Repr(code)}");
        Ensure(message == AccessDeniedMessage, $"got {Py.Repr(message)}");
        var rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"the refused put must leave the rule unchanged; got {Py.Repr(rules)}");

        (code, message) = await S3Fidelity.ErrorPair(() => S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerOnly", mine), "the call succeeded; real AWS rejects it");
        Ensure(code == "MalformedXML", $"once the owner matches, a malformed ObjectOwnership value must be MalformedXML; got {Py.Repr(code)}");
        Ensure(message == MalformedMessage, $"got {Py.Repr(message)}");
        rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["ObjectWriter"]), $"the malformed-xml put must also leave the rule unchanged; got {Py.Repr(rules)}");

        await S3Fidelity.PutOwnership(s3, bucket, "BucketOwnerPreferred");
        rules = await S3Fidelity.OwnershipRules(s3, bucket);
        Ensure(rules.SequenceEqual(["BucketOwnerPreferred"]), $"positive control: an unguarded valid value lands; got {Py.Repr(rules)}");
    }

    /// <summary>The exact message real AWS returns for an ObjectOwnership value outside the enum.</summary>
    private const string MalformedMessage = "The XML you provided was not well-formed or did not validate against our published schema";

    /// <summary>The exact message real AWS returns when ExpectedBucketOwner names another account.</summary>
    private const string AccessDeniedMessage = "Access Denied";
}
