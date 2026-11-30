// Translated from behavioral/s3/check_s3_old_buckets_us_east_1_recreate_of_an_owned_bucket_succeeds_without_duplicating.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-us-east-1-recreate-of-an-owned-bucket-succeeds-without-duplicating</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsUsEast1RecreateOfAnOwnedBucketSucceedsWithoutDuplicating
{
    /// <summary>
    /// In us-east-1, CreateBucket on a name the caller already owns returns 200, the account still
    /// lists the bucket exactly once, and its us-east-1 CreationDate is unchanged.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-us-east-1-recreate-of-an-owned-bucket-succeeds-without-duplicating")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var east = ctx.S3Client("us-east-1");
        var name = await NewBucket(ctx, "sim2real-scn-oldb-rc-", "us-east-1");
        var first = (await Poll(() => Dates(east, name), d => d.ContainsKey(name), timeoutS: 60.0, description: $"{name} lists"))[name];
        // Pass the creation second, so a reset date is visible at S3's whole-second resolution.
        await ClockPasses(first, 2);

        var resp = await Create(east, name, "us-east-1");
        Ensure(
            (int)resp.HttpStatusCode == 200,
            $"re-creating an owned bucket in us-east-1 must succeed with 200; got {Py.Repr((int)resp.HttpStatusCode)}");
        var entries = (await ListAll(east, name)).Where(b => b.BucketName == name).ToList();
        Ensure(entries.Count == 1, $"the account must still list {Py.Repr(name)} exactly once; got {entries.Count} entries");
        Ensure(
            S3Fidelity.Utc(entries[0].CreationDate) == first,
            $"the re-create must not reset the us-east-1 CreationDate: {Iso(first)} -> {Iso(S3Fidelity.Utc(entries[0].CreationDate))}");
    }
}
