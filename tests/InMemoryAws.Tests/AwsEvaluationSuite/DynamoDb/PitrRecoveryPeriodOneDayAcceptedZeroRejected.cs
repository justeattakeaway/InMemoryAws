// Translated from behavioral/dynamodb/check_pitr_recovery_period_one_day_accepted_zero_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.pitr-recovery-period-one-day-accepted-zero-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PitrRecoveryPeriodOneDayAcceptedZeroRejected
{
    private const string Check = "pitr-recovery-period-one-day-accepted-zero-rejected";

    // A field, not a literal: the SDK's analyzer refuses a literal below the model's minimum.
    private static readonly int ZeroDays = 0;

    /// <summary>
    /// The PITR recovery period bottoms out at 1 day: RecoveryPeriodInDays 1 is set and read back,
    /// 0 is refused, and the table keeps its 1-day period.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateContinuousBackups.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.pitr-recovery-period-one-day-accepted-zero-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;

        // boto3's parameter_validation=False: the .NET client never checks the model's minimum.
        var raw = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pitr-min-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.DeleteTableAsync(table);
                await ddb.WaitForTableNotExists(table, delaySeconds: 2, maxAttempts: 90);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var resp = await SetPeriod(ddb, table, 1);
        var echoed = resp.ContinuousBackupsDescription.PointInTimeRecoveryDescription;
        Ensure(echoed.RecoveryPeriodInDays == 1, $"enabling PITR with a 1-day period answered {PitrChecks.Repr(echoed)}");
        var readBack = await AwaitPeriod(ddb, table, 1);
        Ensure(readBack.PointInTimeRecoveryStatus?.Value == "ENABLED", $"PITR read back as {PitrChecks.Repr(readBack)}");

        var error = await FidelityContext.CaptureError(() => raw.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest
        {
            TableName = table,
            PointInTimeRecoverySpecification = new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = ZeroDays },
        })) ?? throw Fail("expected the call to be refused, but it was accepted");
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
            $"after the refused 0-day period the table reports {PitrChecks.Repr(after)}, expected ENABLED with 1 day");
    }

    /// <summary>UpdateContinuousBackups enabling PITR with <paramref name="days"/>, waiting out a new table's backups setup.</summary>
    private static async Task<UpdateContinuousBackupsResponse> SetPeriod(IAmazonDynamoDB ddb, string table, int days)
    {
        var delay = 1.0;
        for (var i = 0; i < 10; i++)
        {
            try
            {
                return await ddb.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest
                {
                    TableName = table,
                    PointInTimeRecoverySpecification = new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = days },
                });
            }
            catch (ContinuousBackupsUnavailableException)
            {
                // Continuous backups become available shortly after a table turns ACTIVE.
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 8.0);
        }

        throw Fail("continuous backups stayed unavailable on the ACTIVE table after 10 attempts");
    }

    /// <summary>The PITR description once it reports ENABLED with <paramref name="days"/>; raises on timeout.</summary>
    private static async Task<PointInTimeRecoveryDescription> AwaitPeriod(IAmazonDynamoDB ddb, string table, int days, double budgetSeconds = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var last = await PitrChecks.Pitr(ddb, table);
            if (last.PointInTimeRecoveryStatus?.Value == "ENABLED" && last.RecoveryPeriodInDays == days)
            {
                return last;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"PITR never reported ENABLED with {days} day(s); last read {PitrChecks.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
