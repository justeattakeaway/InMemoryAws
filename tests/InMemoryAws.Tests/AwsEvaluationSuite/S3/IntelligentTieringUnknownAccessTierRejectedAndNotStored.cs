// Translated from behavioral/s3/check_intelligent_tiering_unknown_access_tier_rejected_and_not_stored.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.intelligent-tiering-unknown-access-tier-rejected-and-not-stored</summary>
[Category("AwsEvaluationSuite")]
public sealed class IntelligentTieringUnknownAccessTierRejectedAndNotStored
{
    private const string Check = "intelligent-tiering-unknown-access-tier-rejected-and-not-stored";

    private static readonly (string?, string?) Schema = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    private static readonly (string?, string?) Want = ("NoSuchConfiguration", "The specified configuration does not exist.");

    /// <summary>
    /// An Intelligent-Tiering tier other than ARCHIVE_ACCESS or DEEP_ARCHIVE_ACCESS fails schema
    /// validation and stores nothing, while the same configuration naming a real tier is kept.
    /// </summary>
    [Test]
    [DisplayName("s3.intelligent-tiering-unknown-access-tier-rejected-and-not-stored")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-ittier-");
        var refusal = await S3Fidelity.Error(
            () => S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering("bogus-tier", "Enabled", null, (90, "GLACIER_ACCESS"))),
            "the call was expected to be refused but succeeded");
        var got = (refusal.Code, refusal.Message);
        Ensure(got == Schema, $"tier GLACIER_ACCESS gave {Py.Repr(got)}, expected {Py.Repr(Schema)}");
        // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
        var missing = await S3Fidelity.TieringGetError(ctx, bucket, "bogus-tier");
        Ensure((missing.Code, missing.Message) == Want, $"reading the refused configuration gave {Py.Repr((missing.Code, missing.Message))}, expected {Py.Repr(Want)}");
        await S3Fidelity.PutTiering(s3, bucket, S3Fidelity.Tiering("real-tier", "Enabled", null, (90, "ARCHIVE_ACCESS")));
        var kept = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, "real-tier"));
        Ensure(
            Py.Equal(kept.GetValueOrDefault("Tierings"), new[] { new Dictionary<string, object?> { ["Days"] = 90, ["AccessTier"] = "ARCHIVE_ACCESS" } }),
            $"the ARCHIVE_ACCESS tiering read back as {Py.Repr(kept.GetValueOrDefault("Tierings"))}");
        Ensure(Equals(kept.GetValueOrDefault("Status"), "Enabled"), $"status read back as {Py.Repr(kept.GetValueOrDefault("Status"))}");
        var ids = (await S3Fidelity.TieringConfigs(s3, bucket)).Select(c => c.IntelligentTieringId).ToHashSet(StringComparer.Ordinal);
        Ensure(ids.SetEquals(["real-tier"]), $"the bucket lists configurations {Py.Repr(ids.Order(StringComparer.Ordinal).ToList())}, expected only real-tier");
        await s3.DeleteBucketIntelligentTieringConfigurationAsync(new DeleteBucketIntelligentTieringConfigurationRequest { BucketName = bucket, IntelligentTieringId = "real-tier" });
        var after = await S3Fidelity.TieringGetError(ctx, bucket, "real-tier");
        Ensure((after.Code, after.Message) == Want, $"reading the deleted configuration gave {Py.Repr((after.Code, after.Message))}, expected {Py.Repr(Want)}");
    }
}
