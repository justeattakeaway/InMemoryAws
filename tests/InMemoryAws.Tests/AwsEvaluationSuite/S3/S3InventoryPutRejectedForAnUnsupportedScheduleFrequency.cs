// Translated from behavioral/s3/check_s3_inventory_put_rejected_for_an_unsupported_schedule_frequency.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-inventory-put-rejected-for-an-unsupported-schedule-frequency</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3InventoryPutRejectedForAnUnsupportedScheduleFrequency
{
    /// <summary>
    /// Schedule.Frequency 'Hourly' is rejected MalformedXML with S3's message and nothing is stored;
    /// the same document at 'Daily' is accepted as the positive control.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-inventory-put-rejected-for-an-unsupported-schedule-frequency")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var dest = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-dst-");
        var src = await S3Fidelity.CreateBucket(ctx, "sim2real-scn-inv-src-");
        var destArn = $"arn:aws:s3:::{dest}";
        // The SDK models Frequency as a string, so 'Hourly' reaches the service; every other member
        // is the one the control uses.
        var error = await S3Fidelity.Error(
            () => S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Hourly", destArn, frequency: "Hourly")),
            "the call succeeded where real AWS rejects it");
        Ensure(
            error.Code == "MalformedXML",
            $"an unsupported Schedule.Frequency must be rejected MalformedXML; got {Py.Repr(error.Code)}. Accepting " +
            "'Hourly' stores a schedule S3 has no way to deliver on");
        Ensure(
            error.Message == "The XML you provided was not well-formed or did not validate against our published schema",
            $"MalformedXML must carry S3's own message; got {Py.Repr(error.Message)}");
        var ids = await S3Fidelity.InventoryIds(s3, src);
        Ensure(
            ids.Count == 0,
            "the effect must be absent: the rejected put must have stored nothing, so the bucket should " +
            $"list no configurations; it lists {Py.Repr(ids)}");
        // Positive control in the same file: the identical document at a legal frequency is accepted.
        await S3Fidelity.PutInventory(s3, src, S3Fidelity.Inventory("Daily", destArn, frequency: "Daily"));
        var stored = S3Fidelity.Boto(await S3Fidelity.GetInventory(s3, src, "Daily"));
        Ensure(
            Py.Equal(stored.GetValueOrDefault("Schedule"), new Dictionary<string, object?> { ["Frequency"] = "Daily" }),
            "the control put at a legal frequency must round-trip as {'Frequency': 'Daily'}; got " +
            $"{Py.Repr(stored)} — without this control the rejection above is satisfied by an emulator whose " +
            "put never succeeds");
    }
}
