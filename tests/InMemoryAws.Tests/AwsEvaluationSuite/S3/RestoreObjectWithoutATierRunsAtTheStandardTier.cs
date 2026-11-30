// Translated from behavioral/s3/check_restore_object_without_a_tier_runs_at_the_standard_tier.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.restore-object-without-a-tier-runs-at-the-standard-tier</summary>
[Category("AwsEvaluationSuite")]
public sealed class RestoreObjectWithoutATierRunsAtTheStandardTier
{
    private const string Check = "restore-object-without-a-tier-runs-at-the-standard-tier";

    /// <summary>
    /// A RestoreRequest with no retrieval tier runs at Standard: a later Standard request is a repeat
    /// (RestoreAlreadyInProgress) and Expedited an accepted upgrade, while after Bulk, Standard upgrades.
    /// </summary>
    [Test]
    [DisplayName("s3.restore-object-without-a-tier-runs-at-the-standard-tier")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-rsdflt-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string untiered = "frozen/untiered.txt", slow = "frozen/bulk.txt";
        foreach (var key in new[] { untiered, slow })
        {
            await S3Fidelity.PutArchived(s3, bucket, key, System.Text.Encoding.UTF8.GetBytes($"cold copy of {key}\n"));
        }

        Task<int> Restore(string key, string? tier = null) => S3Fidelity.RestoreStatus(s3, bucket, key, 1, tier);

        var wait = Math.Max(10.0, Math.Min(60.0, ctx.TimeLeftSeconds / 4));

        // Control: after a Bulk restore, a Standard request is a faster tier and is accepted.
        var first = await Restore(slow, "Bulk");
        Ensure(first == 202, $"Bulk restore returned HTTP {first}, expected 202");
        await Ongoing(s3, bucket, slow, wait);
        var upgrade = await Restore(slow, "Standard");
        Ensure(upgrade == 202, $"Standard after Bulk returned HTTP {upgrade}, expected the 202 of an upgrade");

        // Subject: no tier at all; Standard is now the same tier, Expedited a faster one.
        var plain = await Restore(untiered);
        Ensure(plain == 202, $"a RestoreRequest without a tier returned HTTP {plain}, expected 202");
        await Ongoing(s3, bucket, untiered, wait);
        var (code, message) = await S3Fidelity.ErrorPair(() => Restore(untiered, "Standard"), "the request was accepted, expected a refusal");
        Ensure(
            (code, message) == ("RestoreAlreadyInProgress", "Object restore is already in progress"),
            $"Standard after an untiered restore was answered {Py.Repr(code)}: {Py.Repr(message)}");
        var faster = await Restore(untiered, "Expedited");
        Ensure(faster == 202, $"Expedited after an untiered restore returned HTTP {faster}, expected 202");

        foreach (var key in new[] { untiered, slow })
        {
            var head = await s3.GetObjectMetadataAsync(bucket, key);
            Ensure(head.StorageClass?.Value == "GLACIER", $"{Py.Repr(key)} class became {Py.Repr(head.StorageClass?.Value)}");
        }
    }

    /// <summary><c>_ongoing(s3, bucket, key, budget_s)</c>: polls HeadObject until the object reports a restore in flight.</summary>
    private static async Task Ongoing(AmazonS3Client s3, string bucket, string key, double budgetS)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await S3Fidelity.RestoreHeader(s3, bucket, key);
            if (last == "ongoing-request=\"true\"")
            {
                return;
            }

            if (clock.Elapsed.TotalSeconds > budgetS)
            {
                throw Fail($"{Py.Repr(key)} never reported an ongoing restore; last Restore={Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
