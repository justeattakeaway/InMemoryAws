// Translated from behavioral/s3/check_metadata_inventory_table_state_outside_enabled_disabled_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.metadata-inventory-table-state-outside-enabled-disabled-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class MetadataInventoryTableStateOutsideEnabledDisabledRejected
{
    private const string Check = "metadata-inventory-table-state-outside-enabled-disabled-rejected";

    /// <summary>
    /// The live inventory table's ConfigurationState accepts only ENABLED or DISABLED: another
    /// value is refused and changes nothing, while ENABLED turns the table on and DISABLED off again.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_UpdateBucketMetadataInventoryTableConfiguration.html
    ///
    /// The check's cleanup also deletes the tables the configuration leaves in the AWS managed table
    /// bucket, through S3 Tables; the cloud models no S3 Tables, so the port leaves that out.
    /// </summary>
    [Test]
    [DisplayName("s3.metadata-inventory-table-state-outside-enabled-disabled-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateTaggedBucket(ctx, "sim2real", Check, "sim2real-mdinv-");
        await S3Fidelity.CreateMetadataConfiguration(s3, bucket, inventory: "DISABLED");
        ctx.OnCleanup(() => S3Fidelity.SafeDeleteMetadataConfiguration(s3, bucket));
        // The inventory table cannot be changed while the journal table is still being created.
        await WaitFor(
            ctx,
            () => S3Fidelity.MetadataResult(s3, bucket),
            r => r.JournalTableConfigurationResult?.TableStatus == "ACTIVE",
            "the journal table reaching ACTIVE");
        var refusal = await S3Fidelity.Error(
            () => S3Fidelity.UpdateInventory(s3, bucket, "PAUSED"),
            "the call was expected to be refused but succeeded");
        var got = (refusal.Code, refusal.Message);
        Ensure(got == ("InvalidRequest", "Request invalid"), $"ConfigurationState PAUSED was answered {Py.Repr(got)}");
        var held = (await S3Fidelity.MetadataResult(s3, bucket)).InventoryTableConfigurationResult;
        Ensure(
            held?.ConfigurationState?.Value == "DISABLED",
            $"the refused update changed the inventory table to {Py.Repr(held?.ConfigurationState?.Value)}");
        await S3Fidelity.UpdateInventory(s3, bucket, "ENABLED");
        var on = await WaitFor(
            ctx,
            async () => (await S3Fidelity.MetadataResult(s3, bucket)).InventoryTableConfigurationResult,
            inv => !string.IsNullOrEmpty(inv?.TableArn),
            "the enabled inventory table being created");
        Ensure(
            on?.ConfigurationState?.Value == "ENABLED",
            $"after ENABLED the inventory table reads state {Py.Repr(on?.ConfigurationState?.Value)}");
        Ensure(on?.Error is null, $"the enabled inventory table reports an error: {Py.Repr(on?.Error?.ErrorCode)}");
        await S3Fidelity.UpdateInventory(s3, bucket, "DISABLED");
        var off = await WaitFor(
            ctx,
            async () => (await S3Fidelity.MetadataResult(s3, bucket)).InventoryTableConfigurationResult,
            inv => inv?.ConfigurationState?.Value == "DISABLED",
            "the inventory table reading DISABLED");
        Ensure(off?.ConfigurationState?.Value == "DISABLED", $"after DISABLED read {Py.Repr(off?.ConfigurationState?.Value)}");
    }

    /// <summary>
    /// <c>_wait_for(read, done, what, ctx, floor_s=20.0)</c>: reads every 2 s until <paramref name="done"/>
    /// holds; the window is what the check's budget leaves (less 60 s), at least 20 s.
    /// </summary>
    private static async Task<T> WaitFor<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        var deadline = Math.Max(20.0, ctx.TimeLeftSeconds - 60.0);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await read();
            if (done(last))
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} did not happen in time; last read {last}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
