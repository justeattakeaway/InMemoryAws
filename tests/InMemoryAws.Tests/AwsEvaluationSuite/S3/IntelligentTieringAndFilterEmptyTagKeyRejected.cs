// Translated from behavioral/s3/check_intelligent_tiering_and_filter_empty_tag_key_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.intelligent-tiering-and-filter-empty-tag-key-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class IntelligentTieringAndFilterEmptyTagKeyRejected
{
    private const string ConfigId = "cold-reports";

    /// <summary>
    /// PutBucketIntelligentTieringConfiguration refuses an And filter whose tag key is empty and
    /// stores nothing, while a one-character tag key, the shortest allowed, is stored and read back.
    /// </summary>
    [Test]
    [DisplayName("s3.intelligent-tiering-and-filter-empty-tag-key-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // boto3 refuses an empty Key before sending, so the check turns its validation off; the .NET SDK
        // sends it as given.
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-itckey-");
        var refusal = await S3Fidelity.Error(
            () => S3Fidelity.PutTiering(s3, bucket, Document(string.Empty)),
            "the call was expected to be refused but succeeded");
        var got = (refusal.Code, refusal.Message);
        Ensure(got == ("InvalidTag", "Tag Key cannot be null or empty."), $"an empty tag key was refused with {Py.Repr(got)}");
        // The .NET SDK answers GetBucketIntelligentTieringConfiguration's 404 as an empty success; the refusal is read off the wire.
        var unstored = await S3Fidelity.TieringGetError(ctx, bucket, ConfigId);
        Ensure(
            unstored.Code == "NoSuchConfiguration",
            $"after the refused put, GetBucketIntelligentTieringConfiguration gave {Py.Repr((unstored.Code, unstored.Message))}");
        await S3Fidelity.PutTiering(s3, bucket, Document("k"));
        ctx.OnCleanup(() => s3.DeleteBucketIntelligentTieringConfigurationAsync(
            new DeleteBucketIntelligentTieringConfigurationRequest { BucketName = bucket, IntelligentTieringId = ConfigId }));
        var stored = S3Fidelity.Boto(await S3Fidelity.GetTiering(s3, bucket, ConfigId));
        var conj = S3Fidelity.Dig(stored, "Filter", "And");
        Ensure(Equals(conj.GetValueOrDefault("Prefix"), "reports/"), $"stored And filter prefix is {Py.Repr(conj.GetValueOrDefault("Prefix"))}");
        Ensure(
            Py.Equal(conj.GetValueOrDefault("Tags"), new[] { new Dictionary<string, object?> { ["Key"] = "k", ["Value"] = "cold" } }),
            $"stored And filter tags are {Py.Repr(conj.GetValueOrDefault("Tags"))}, expected the one-character key 'k'");
        var ids = (await s3.ListBucketIntelligentTieringConfigurationsAsync(new ListBucketIntelligentTieringConfigurationsRequest { BucketName = bucket }))
            .IntelligentTieringConfigurationList?.Select(c => c.IntelligentTieringId).ToList() ?? [];
        Ensure(ids.SequenceEqual([ConfigId]), $"the bucket lists configurations {Py.Repr(ids)}, expected only {Py.Repr(ConfigId)}");
    }

    private static IntelligentTieringConfiguration Document(string tagKey) =>
        S3Fidelity.Tiering(ConfigId, "Enabled", S3Fidelity.TieringAndFilter("reports/", (tagKey, "cold")), (90, "ARCHIVE_ACCESS"));
}
