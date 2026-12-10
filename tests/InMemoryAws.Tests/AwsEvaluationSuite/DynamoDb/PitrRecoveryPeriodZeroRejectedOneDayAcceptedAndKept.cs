// Translated from behavioral/dynamodb/check_pitr_recovery_period_zero_rejected_one_day_accepted_and_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.pitr-recovery-period-zero-rejected-one-day-accepted-and-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class PitrRecoveryPeriodZeroRejectedOneDayAcceptedAndKept
{
    private const string Check = "pitr-recovery-period-zero-rejected-one-day-accepted-and-kept";

    // A field, not a literal: the SDK's analyzer refuses a literal below the model's minimum.
    private static readonly int ZeroDays = 0;

    /// <summary>
    /// A PITR recovery period of 0 days is refused below its 1-day minimum, while 1 day, the legal
    /// neighbour, is accepted and still reported after the refusal.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/PointInTimeRecovery_Howitworks.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.pitr-recovery-period-zero-rejected-one-day-accepted-and-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;

        // The SDK's own minimum check is turned off so that the service itself judges 0 (the .NET client never checks it).
        var unchecked_ = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pitrmin-");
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

        await PitrChecks.SetPitr(ddb, table, new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = 1 });
        await PitrChecks.AwaitPitr(ddb, table, "ENABLED", 1);

        var error = await FidelityContext.CaptureError(() => unchecked_.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest
        {
            TableName = table,
            PointInTimeRecoverySpecification = new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = ZeroDays },
        })) ?? throw Fail("the call was expected to be refused but returned a response");
        var got = (error.Code, error.Message);
        var want = (
            "ValidationException",
            "1 validation error detected: Value '0' at " +
            "'pointInTimeRecoverySpecification.recoveryPeriodInDays' failed to satisfy constraint: " +
            "Member must have value greater than or equal to 1");
        Ensure(got == want, $"RecoveryPeriodInDays 0 gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var after = await PitrChecks.Pitr(ddb, table);
        Ensure(
            after.PointInTimeRecoveryStatus?.Value == "ENABLED" && after.RecoveryPeriodInDays == 1,
            $"after the refused 0-day period PITR reads {PitrChecks.Repr(after)}, expected ENABLED with the 1-day period");
    }
}
