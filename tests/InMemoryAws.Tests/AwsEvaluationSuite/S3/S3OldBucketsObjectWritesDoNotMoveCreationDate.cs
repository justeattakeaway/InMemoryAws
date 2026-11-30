// Translated from behavioral/s3/check_s3_old_buckets_object_writes_do_not_move_creation_date.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-object-writes-do-not-move-creation-date</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsObjectWritesDoNotMoveCreationDate
{
    /// <summary>
    /// Put and delete object calls leave a bucket's CreationDate unchanged in both the regional and
    /// us-east-1 views, while a config write on a sibling bucket in the same window moves the sibling's
    /// regional date — the differential barrier proving the regional view is live, not inert.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-object-writes-do-not-move-creation-date")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var east = ctx.S3Client("us-east-1");
        var s3 = ctx.S3Client(region);
        var tok = FidelityContext.UniqueName("sim2real-scn-oldb-obj-");
        var data = await NewBucket(ctx, $"{tok}-data", region, exact: true);
        var sibling = await NewBucket(ctx, $"{tok}-cfg", region, exact: true);
        var start = await Poll(() => Dates(east, tok), d => d.Count == 2, timeoutS: 60.0, description: "both buckets list via us-east-1");
        await ClockPasses(start.Values.Max(), 3);

        for (var i = 0; i < 3; i++)
        {
            await s3.PutObjectAsync(new PutObjectRequest { BucketName = data, Key = $"seed/{i}.txt", ContentBody = $"row {i}\n" });
        }

        await s3.DeleteObjectAsync(data, "seed/0.txt");
        var keys = ((await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = data })).S3Objects ?? []).Select(o => o.Key).Order(StringComparer.Ordinal).ToList();
        Ensure(keys.SequenceEqual(["seed/1.txt", "seed/2.txt"]), $"the object writes must have landed; listing gave {Py.Repr(keys)}");
        await Tag(s3, sibling, "probe", "age");

        var regional = await Poll(
            () => Dates(s3, tok),
            d => d[sibling] != start[sibling],
            timeoutS: 90.0,
            description: "the sibling's regional date moves after its tag write (barrier)");
        Ensure(
            regional[data] == start[data],
            $"object writes must not move CreationDate in the {region} view: {Iso(start[data])} -> {Iso(regional[data])}");
        var viaEast = await Dates(east, tok);
        Ensure(
            viaEast[data] == start[data],
            $"object writes must not move CreationDate in the us-east-1 view: {Iso(start[data])} -> {Iso(viaEast[data])}");
    }
}
