// Translated from behavioral/s3/check_s3_objver_disabling_versioning_rejected_malformed_xml.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3ObjVerEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-objver-disabling-versioning-rejected-malformed-xml</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjverDisablingVersioningRejectedMalformedXml
{
    /// <summary>
    /// Versioning cannot be turned off: the schema has no Disabled value, so Status=Disabled is
    /// refused MalformedXML (400) and versioning stays Enabled; Suspended is accepted and reads
    /// back.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-objver-disabling-versioning-rejected-malformed-xml")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewVersionedBucket(ctx, "sim2real-scn-objver-dis-");

        var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.PutVersioning(s3, bucket, "Disabled"));
        Ensure((code, status) == ("MalformedXML", 400), $"Status=Disabled must be refused MalformedXML/400; got {Py.Repr((code, status))}");
        Ensure(
            message == "The XML you provided was not well-formed or did not validate against our published schema",
            $"MalformedXML must carry S3's own message; got {Py.Repr(message)}");
        var after = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(after == "Enabled", $"the refused call must leave versioning Enabled; it reads {Py.Repr(after)}");
        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        Ensure(
            (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value == "Suspended",
            "positive control: Suspended is the legal way down and must read back");
    }
}
