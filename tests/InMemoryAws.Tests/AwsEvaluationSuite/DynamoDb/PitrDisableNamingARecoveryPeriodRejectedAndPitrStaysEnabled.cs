// Translated from behavioral/dynamodb/check_pitr_disable_naming_a_recovery_period_rejected_and_pitr_stays_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.pitr-disable-naming-a-recovery-period-rejected-and-pitr-stays-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class PitrDisableNamingARecoveryPeriodRejectedAndPitrStaysEnabled
{
    private const string Check = "pitr-disable-naming-a-recovery-period-rejected-and-pitr-stays-enabled";

    /// <summary>
    /// Disabling PITR while naming a recovery period is refused and PITR keeps its 3-day period;
    /// the same disable without the period succeeds, and re-enabling with none restores the 35-day default.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_PointInTimeRecoverySpecification.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.pitr-disable-naming-a-recovery-period-rejected-and-pitr-stays-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pitrdis-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(() => PitrChecks.DropTable(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        await PitrChecks.SetPitr(ddb, table, new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = 3 });
        await PitrChecks.AwaitPitr(ddb, table, "ENABLED", 3);

        var error = await FidelityContext.CaptureError(() => ddb.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest
        {
            TableName = table,
            PointInTimeRecoverySpecification = new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = false, RecoveryPeriodInDays = 3 },
        })) ?? throw Fail("the call was expected to be refused but returned a response");
        var got = (error.Code, error.Message);
        var want = ("ValidationException", "Invalid Request: Cannot specify RecoveryPeriodInDays when disabling point-in-time recovery.");
        Ensure(got == want, $"disabling PITR with a recovery period gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var kept = await PitrChecks.Pitr(ddb, table);
        Ensure(
            kept.PointInTimeRecoveryStatus?.Value == "ENABLED" && kept.RecoveryPeriodInDays == 3,
            $"after the refused disable PITR reads {PitrChecks.Repr(kept)}, expected ENABLED with its 3-day period");

        await PitrChecks.SetPitr(ddb, table, new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = false });
        await PitrChecks.AwaitPitr(ddb, table, "DISABLED", null);

        await PitrChecks.SetPitr(ddb, table, new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true });
        var restored = await PitrChecks.AwaitPitr(ddb, table, "ENABLED", 35);
        Ensure(restored.RecoveryPeriodInDays == 35, $"re-enabling with no period read {PitrChecks.Repr(restored)}");
    }
}
