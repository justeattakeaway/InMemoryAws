// Translated from behavioral/s3/check_restore_top_level_tier_rejected_for_an_archive_restore_even_when_listed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-top-level-tier-rejected-for-an-archive-restore-even-when-listed</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreTopLevelTierRejectedForAnArchiveRestoreEvenWhenListed
{
    private const string Check = "restore-top-level-tier-rejected-for-an-archive-restore-even-when-listed";
    private const double RestoreWaitS = 900;
    private static readonly byte[] Bytes = "top-level tier probe: archived content\n"u8.ToArray();
    private static readonly (string?, string?) SchemaRefusal =
        ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");

    /// <summary>
    /// An archive restore carrying the top-level Tier element is refused for an unlisted value
    /// and for Expedited alike, while Expedited under GlacierJobParameters restores the object.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-top-level-tier-rejected-for-an-archive-restore-even-when-listed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    [KnownFidelityGap(FidelityGap.EmulatorBudget, "the check waits for the Expedited restore at most time_left() - 45 s, about 15 s under the runner's 60-second emulator budget, and an Expedited restore takes 1 minute at the fastest AWS documents (1-5 minutes)")]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-behav-rtop-");
        const string key = "cold/top-level-tier.bin";
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await S3Fidelity.PutArchived(s3, bucket, key, Bytes);
        Ensure(await Header(s3, bucket, key) == "", "a fresh archive already reports a restore");

        foreach (var tier in new[] { "Archive", "Expedited" })
        {
            // The .NET SDK writes RetrievalTier as RestoreRequest's top-level Tier (and its Tier under
            // GlacierJobParameters), so this is boto3's RestoreRequest={"Days": 1, "Tier": tier}.
            var got = await S3Fidelity.ErrorPair(
                () => s3.RestoreObjectAsync(new RestoreObjectRequest { BucketName = bucket, Key = key, Days = 1, RetrievalTier = new GlacierJobTier(tier) }),
                "expected a refusal, but the call succeeded");
            Ensure(got == SchemaRefusal, $"an archive restore with top-level Tier {Py.Repr(tier)} gave {S3Fidelity.Repr(got)}");
            var refusedHeader = await Header(s3, bucket, key);
            Ensure(refusedHeader == "", $"the refused {Py.Repr(tier)} restore still started one: {Py.Repr(refusedHeader)}");
        }

        var code = await S3Fidelity.RestoreStatus(s3, bucket, key, 1, "Expedited");
        Ensure(code == 202, $"the restore naming Expedited under GlacierJobParameters answered {code}");

        var budgetS = Math.Max(10.0, Math.Min(RestoreWaitS, ctx.TimeLeftSeconds - 45.0));
        var clock = FidelityTime.StartNew();
        var header = await Header(s3, bucket, key);
        while (!header.Contains("ongoing-request=\"false\"", StringComparison.Ordinal))
        {
            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"no finished restore after {budgetS:F0}s; header {Py.Repr(header)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            header = await Header(s3, bucket, key);
        }

        Ensure(header.Contains("expiry-date=", StringComparison.Ordinal), $"the finished restore carries no expiry: {Py.Repr(header)}");
        var data = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(data.SequenceEqual(Bytes), $"the restored object read {Py.Repr(data)}, expected {Py.Repr(Bytes)}");
    }

    private static async Task<string> Header(AmazonS3Client s3, string bucket, string key) =>
        await S3Fidelity.RestoreHeader(s3, bucket, key) ?? "";
}
