// Translated from behavioral/s3/check_s3_old_buckets_regional_view_advances_creation_date_on_a_config_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.S3OldBucketsEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-old-buckets-regional-view-advances-creation-date-on-a-config-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3OldBucketsRegionalViewAdvancesCreationDateOnAConfigWrite
{
    private const int SkewS = 5;

    /// <summary>
    /// Listed through a regional (non-us-east-1) endpoint, a bucket's CreationDate ADVANCES to the time
    /// of its last configuration write, while the us-east-1 view keeps the original, as documented
    /// ("the creation date can change when you make changes to your bucket").
    /// </summary>
    [Test]
    [DisplayName("s3.s3-old-buckets-regional-view-advances-creation-date-on-a-config-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var region = Regional(ctx);
        var east = ctx.S3Client("us-east-1");
        var s3 = ctx.S3Client(region);
        var name = await NewBucket(ctx, "sim2real-scn-oldb-adv-", region);
        var original = (await Poll(() => Dates(east, name), d => d.ContainsKey(name), timeoutS: 60.0, description: $"{name} lists via us-east-1"))[name];
        var regionalBefore = (await Dates(s3, name))[name];
        Ensure(
            regionalBefore == original,
            $"before any write both views must agree: us-east-1 {Iso(original)}, {region} {Iso(regionalBefore)}");

        await ClockPasses(original, 3);
        var wroteAt = FidelityTime.UtcNow.UtcDateTime;
        await Tag(s3, name, "probe", "age");

        var moved = await Poll(
            async () => (await Dates(s3, name))[name],
            d => d != original,
            timeoutS: 90.0,
            description: $"the {region} view of {name}'s CreationDate moves after a tag write");
        var lo = S3Fidelity.WholeSeconds(wroteAt).AddSeconds(-SkewS);
        var hi = FidelityTime.UtcNow.UtcDateTime.AddSeconds(SkewS);
        Ensure(
            lo <= moved && moved <= hi,
            $"the {region} view must advance to the time of the configuration write "
            + $"[{Iso(lo)}, {Iso(hi)}]; it reports {Iso(moved)} (created {Iso(original)})");
        var still = (await Dates(east, name))[name];
        Ensure(
            still == original,
            $"the us-east-1 view must keep the original date while the {region} view moved: {Iso(original)} -> {Iso(still)}");
    }
}
