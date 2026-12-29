// Translated from behavioral/dynamodb/check_update_table_on_demand_ceiling_below_minus_one_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-table-on-demand-ceiling-below-minus-one-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateTableOnDemandCeilingBelowMinusOneRejected
{
    private const string Check = "update-table-on-demand-ceiling-below-minus-one-rejected";
    private const int Start = 7;
    private static readonly (string?, string?) OutOfRange = (
        "ValidationException",
        "One or more parameter values were invalid: Requested MaxWriteRequestUnits for " +
        "OnDemandThroughput for table is outside of valid range");

    /// <summary>
    /// UpdateTable refuses an on-demand write ceiling of -2 or 0 with ValidationException, since only
    /// -1 removes a ceiling and other values must be at least 1; the stored ceiling is unchanged after
    /// each, and the neighbours -1 and 1 are each accepted and read back.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_OnDemandThroughput.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-table-on-demand-ceiling-below-minus-one-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-odneg-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = Start },
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table));

        Task<UpdateTableResponse> SetCeiling(int units) => ddb.UpdateTableAsync(new UpdateTableRequest
        {
            TableName = table,
            OnDemandThroughput = new OnDemandThroughput { MaxWriteRequestUnits = units },
        });

        // The write ceiling DescribeTable reports once the table is ACTIVE.
        async Task<long?> SettledWriteCeiling()
        {
            var settled = await ddb.AwaitTableActive(table, Math.Max(5.0, Math.Min(240.0, ctx.TimeLeftSeconds - 60.0)), intervalSeconds: 2);
            return settled.OnDemandThroughput?.MaxWriteRequestUnits;
        }

        var start = await SettledWriteCeiling();
        Ensure(start == Start, $"the new table reports a write ceiling of {Py.Repr(start)}, expected {Start}");

        foreach (var bad in new[] { -2, 0 })
        {
            var got = await RefusedWith(() => SetCeiling(bad), _ => "the call was accepted, expected a refusal");
            Ensure(got == OutOfRange, $"a ceiling of {bad} was refused with {Py.Repr(got)}");
            var kept = await SettledWriteCeiling();
            Ensure(kept == Start, $"after the refused update to {bad} the write ceiling reads {Py.Repr(kept)}");
        }

        await SetCeiling(-1);
        var cleared = await SettledWriteCeiling();
        Ensure(cleared == -1, $"after setting -1 the write ceiling reads {Py.Repr(cleared)}, expected -1");

        await SetCeiling(1);
        var lowest = await SettledWriteCeiling();
        Ensure(lowest == 1, $"after setting 1 the write ceiling reads {Py.Repr(lowest)}, expected 1");
    }
}
