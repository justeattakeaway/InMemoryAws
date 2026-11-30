// Translated from behavioral/s3/check_s3_itc_deleting_the_last_configuration_omits_the_list_key_again.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-itc-deleting-the-last-configuration-omits-the-list-key-again</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ItcDeletingTheLastConfigurationOmitsTheListKeyAgain
{
    /// <summary>
    /// Deleting a bucket's only Intelligent-Tiering configuration answers 204, the list key is gone
    /// again as on a never-configured bucket, and Get is NoSuchConfiguration.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-itc-deleting-the-last-configuration-omits-the-list-key-again")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-itc-del-");
        await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering("only", "Enabled", null, (90, "ARCHIVE_ACCESS")));
        var before = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket));
        Ensure(
            (before.GetValueOrDefault("IntelligentTieringConfigurationList") as List<object?> ?? []).Count == 1,
            $"the configuration must be listed before it is deleted; got {Py.Repr(before)}");
        var status = (int)(await S3Fidelity.DeleteTiering(s3, bucket, "only")).HttpStatusCode;
        Ensure(status == 204, $"DeleteBucketIntelligentTieringConfiguration must answer 204; got {Py.Repr(status)}");
        var after = S3Fidelity.Boto(await S3Fidelity.ListTieringPage(s3, bucket));
        Ensure(
            Py.Equal(after, S3Fidelity.Dict(("IsTruncated", false))),
            $"after the last configuration is deleted the list key must be absent again; got {Py.Repr(after)}");
        // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
        var error = await S3Fidelity.TieringGetError(ctx, bucket, "only");
        Ensure(error.Code == "NoSuchConfiguration", $"Get of the deleted Id must be NoSuchConfiguration; got {Py.Repr(error.Code)}");
        Ensure(
            error.Message == "The specified configuration does not exist.",
            $"NoSuchConfiguration must carry S3's own message; got {Py.Repr(error.Message)}");
    }
}
