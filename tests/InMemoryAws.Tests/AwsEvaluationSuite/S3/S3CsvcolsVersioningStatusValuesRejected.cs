// Translated from behavioral/s3/check_s3_csvcols_versioning_status_values_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3CsvColsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-csvcols-versioning-status-values-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3CsvcolsVersioningStatusValuesRejected
{
    private const string Check = "s3-csvcols-versioning-status-values-rejected";

    /// <summary>
    /// PutBucketVersioning rejects "Disabled" and the lowercase "enabled" alike as MalformedXML.
    ///
    /// Wire grades the error envelope alone; this grades that the enum match is case-sensitive and
    /// that Suspended is the one legal next state, which the positive control confirms.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-csvcols-versioning-status-values-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var (bucket, _) = await Carve(ctx, seed: false, tags: [("sim2real", Check)]);
        foreach (var badStatus in new[] { "Disabled", "enabled" })
        {
            var (code, status, message) = await S3Fidelity.BotoError(() => S3Fidelity.PutVersioning(s3, bucket, badStatus));
            Ensure(
                (code, status) == ("MalformedXML", 400),
                $"Status={Py.Repr(badStatus)} must be rejected MalformedXML/400; got {Py.Repr(code)}/{status}");
            Ensure(
                message == MalformedXmlMessage,
                $"Status={Py.Repr(badStatus)} must carry the schema-validation message; got {Py.Repr(message)}");
            var still = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
            Ensure(still == "Enabled", $"the refused write must leave versioning Enabled; got {Py.Repr(still)}");
        }

        await S3Fidelity.PutVersioning(s3, bucket, "Suspended");
        var now = (await s3.GetBucketVersioningAsync(new GetBucketVersioningRequest { BucketName = bucket })).VersioningConfig?.Status?.Value;
        Ensure(now == "Suspended", $"positive control: Suspended is the legal transition; got {Py.Repr(now)}");
    }

    private const string MalformedXmlMessage =
        "The XML you provided was not well-formed or did not validate against our published schema";
}
