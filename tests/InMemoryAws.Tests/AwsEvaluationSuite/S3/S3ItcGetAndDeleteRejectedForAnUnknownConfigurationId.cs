// Translated from behavioral/s3/check_s3_itc_get_and_delete_rejected_for_an_unknown_configuration_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-get-and-delete-rejected-for-an-unknown-configuration-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcGetAndDeleteRejectedForAnUnknownConfigurationId
{
    /// <summary>
    /// Get and Delete of an unknown Id are both NoSuchConfiguration/404 with S3's exact message;
    /// the known Id on the same bucket stays readable and the failed Delete does not remove it.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-get-and-delete-rejected-for-an-unknown-configuration-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-unk-");
        var known = S3Fidelity.Tiering("known", "Enabled", null, (90, "ARCHIVE_ACCESS"));
        await S3Fidelity.PutTiering(s3, bucket, known);
        Ensure(
            Py.Equal(S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "known")), S3Fidelity.Boto(known)),
            "the positive control must read back before the probes");
        const string expectedMessage = "The specified configuration does not exist.";

        // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
        var get = await S3Fidelity.TieringGetError(ctx, bucket, "unknown");
        var seen = (get.Code, (int)get.StatusCode, get.Message);
        Ensure(
            seen == ("NoSuchConfiguration", 404, expectedMessage),
            $"Get of an unknown Id must be NoSuchConfiguration/404 with {Py.Repr(expectedMessage)}; got {Py.Repr(seen)}");

        var delete = await S3Fidelity.Error(() => S3Fidelity.DeleteTiering(s3, bucket, "unknown"), "the call succeeded; real AWS rejects it, so there is no error code");
        seen = (delete.Code, (int)delete.StatusCode, delete.Message);
        Ensure(
            seen == ("NoSuchConfiguration", 404, expectedMessage),
            $"Delete of an unknown Id must be NoSuchConfiguration/404 with {Py.Repr(expectedMessage)}, not a " +
            $"quiet no-op; got {Py.Repr(seen)}");

        Ensure(
            Py.Equal(S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "known")), S3Fidelity.Boto(known)),
            "a refused Delete must leave the known configuration intact");
    }
}
