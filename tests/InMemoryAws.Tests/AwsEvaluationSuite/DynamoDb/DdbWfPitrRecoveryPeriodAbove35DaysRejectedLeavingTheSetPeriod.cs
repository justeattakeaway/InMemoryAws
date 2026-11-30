// Translated from behavioral/dynamodb/check_ddb_wf_pitr_recovery_period_above_35_days_rejected_leaving_the_set_period.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.WfEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-wf-pitr-recovery-period-above-35-days-rejected-leaving-the-set-period</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbWfPitrRecoveryPeriodAbove35DaysRejectedLeavingTheSetPeriod
{
    private const string Check = "ddb-wf-pitr-recovery-period-above-35-days-rejected-leaving-the-set-period";

    /// <summary>
    /// Enabling PITR with RecoveryPeriodInDays 7, then 14, is reported back; 36 is rejected and the period stays 14.
    /// The recovery period is a 1-35 day setting distinct from the 35-day default.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateContinuousBackups.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-wf-pitr-recovery-period-above-35-days-rejected-leaving-the-set-period")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "sim2real-ddbwf-pitr-");

        Task<UpdateContinuousBackupsResponse> SetPeriod(int days) => ddb.UpdateContinuousBackupsAsync(new UpdateContinuousBackupsRequest
        {
            TableName = name,
            PointInTimeRecoverySpecification = new PointInTimeRecoverySpecification { PointInTimeRecoveryEnabled = true, RecoveryPeriodInDays = days },
        });

        async Task<PointInTimeRecoveryDescription> Pitr() =>
            (await ddb.DescribeContinuousBackupsAsync(new DescribeContinuousBackupsRequest { TableName = name }))
                .ContinuousBackupsDescription.PointInTimeRecoveryDescription;

        static string PitrRepr(PointInTimeRecoveryDescription d) =>
            $"{{'PointInTimeRecoveryStatus': {Py.Repr(d.PointInTimeRecoveryStatus?.Value)}, 'RecoveryPeriodInDays': {Py.Repr(d.RecoveryPeriodInDays)}}}";

        foreach (var days in new[] { 7, 14 })
        {
            await RetryUnavailable(() => SetPeriod(days));
            // _poll_pitr: the PITR description once it reports ENABLED with `days`; raises on timeout.
            var pitr = await Poll(
                Pitr,
                d => d.PointInTimeRecoveryStatus == PointInTimeRecoveryStatus.ENABLED && d.RecoveryPeriodInDays == days,
                timeoutSeconds: 120.0,
                intervalSeconds: 3.0,
                failure: last => $"PITR did not report ENABLED with {days} days within 120.0s: {PitrRepr(last)}");
            Ensure(
                pitr.PointInTimeRecoveryStatus == PointInTimeRecoveryStatus.ENABLED && pitr.RecoveryPeriodInDays == days,
                $"after enabling PITR with RecoveryPeriodInDays {days} the table reports {PitrRepr(pitr)}");
        }

        var got = await FidelityContext.CaptureError(() => SetPeriod(36))
            ?? throw Fail("the call SUCCEEDED; a recovery period above 35 days must be rejected");
        var want = ("ValidationException",
            "1 validation error detected: Value '36' at " +
            "'pointInTimeRecoverySpecification.recoveryPeriodInDays' failed to satisfy constraint: " +
            "Member must have value less than or equal to 35");
        Ensure((got.Code, got.Message) == want, $"RecoveryPeriodInDays 36 raised {ErrorRepr((got.Code, got.Message))}, expected {ErrorRepr(want)}");
        var after = await Pitr();
        Ensure(
            after.PointInTimeRecoveryStatus == PointInTimeRecoveryStatus.ENABLED && after.RecoveryPeriodInDays == 14,
            $"after the rejected 36-day update the table reports {PitrRepr(after)}, expected PITR ENABLED with " +
            "the 14-day period it already had");
    }

    /// <summary><c>_retry_unavailable</c>: calls <paramref name="call"/>, retrying while a just-created table reports continuous backups unavailable.</summary>
    private static async Task RetryUnavailable(Func<Task> call, double timeoutSeconds = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var error = await FidelityContext.CaptureError(call);
            if (error is null)
            {
                return;
            }

            if (error.Code != "ContinuousBackupsUnavailableException")
            {
                throw error.Exception;
            }

            if (clock.Elapsed.TotalSeconds > timeoutSeconds)
            {
                throw Fail($"continuous backups stayed unavailable for {timeoutSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5.0));
        }
    }
}
