// Translated from behavioral/s3/check_s3_inventory_schedule_and_included_object_versions_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-schedule-and-included-object-versions-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryScheduleAndIncludedObjectVersionsRoundTrip
{
    /// <summary>
    /// Schedule stays the nested map {"Frequency": ...}, not CloudFormation's flattened
    /// `ScheduleFrequency` string, and IncludedObjectVersions round-trips at both of its legal enum
    /// values, read back from one bucket in one call — so a hardcoded Daily/Current default cannot pass.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-schedule-and-included-object-versions-round-trip")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";

        foreach (var (cfgId, (freq, versions)) in Arms)
        {
            await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory(cfgId, destArn, frequency: freq, includedObjectVersions: versions));
        }

        var byId = await S3Fidelity.InventoryById(s3, src);
        var armIds = Arms.Select(a => a.Id).Order(StringComparer.Ordinal).ToList();
        var ids = byId.Keys.Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(armIds), $"the bucket must carry exactly {Py.Repr(armIds)}; it reports {Py.Repr(ids)}");

        foreach (var (cfgId, (freq, versions)) in Arms)
        {
            var cfg = byId[cfgId];
            Ensure(
                Py.Equal(cfg.GetValueOrDefault("Schedule"), S3Fidelity.Dict(("Frequency", freq))),
                $"{cfgId}'s Schedule must round-trip as the nested map {{'Frequency': {Py.Repr(freq)}}}, not " +
                $"a flattened string; got {Py.Repr(cfg.GetValueOrDefault("Schedule"))}");
            Ensure(
                Equals(cfg.GetValueOrDefault("IncludedObjectVersions"), versions),
                $"{cfgId}'s IncludedObjectVersions must round-trip as {Py.Repr(versions)}; got " +
                $"{Py.Repr(cfg.GetValueOrDefault("IncludedObjectVersions"))}");
            var fmt = S3Fidelity.Dig(cfg, "Destination", "S3BucketDestination").GetValueOrDefault("Format");
            Ensure(Equals(fmt, "CSV"), $"{cfgId}'s destination Format must round-trip as 'CSV'; got {Py.Repr(fmt)}");
        }
    }

    /// <summary>
    /// Both legal points of each enum, paired so a hardcoded default cannot satisfy both arms. The
    /// estate's shape is the (Daily, Current) corner; (Weekly, All) is this check's discriminator.
    /// </summary>
    private static readonly (string Id, (string Frequency, string Versions) Arm)[] Arms =
    [
        ("DailyCurrent", ("Daily", "Current")),
        ("WeeklyAll", ("Weekly", "All")),
    ];
}
