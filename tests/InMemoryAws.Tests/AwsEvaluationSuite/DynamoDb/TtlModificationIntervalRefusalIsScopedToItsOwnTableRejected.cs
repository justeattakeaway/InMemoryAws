// Translated from behavioral/dynamodb/check_ttl_modification_interval_refusal_is_scoped_to_its_own_table_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ttl-modification-interval-refusal-is-scoped-to-its-own-table-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TtlModificationIntervalRefusalIsScopedToItsOwnTableRejected
{
    private const string Check = "ttl-modification-interval-refusal-is-scoped-to-its-own-table-rejected";
    private const string TtlAttr = "purge_after";
    private const string IntervalMessage = "Time to live has been modified multiple times within a fixed interval";

    /// <summary>
    /// The one-change-per-interval TTL refusal binds only the table that was just changed: a second
    /// change on it is refused and leaves TTL ENABLED, while another table still accepts its first.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateTimeToLive.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ttl-modification-interval-refusal-is-scoped-to-its-own-table-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var first = await NewTable(ctx, ddb, "a");
        var second = await NewTable(ctx, ddb, "b");
        foreach (var name in new[] { first, second })
        {
            await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 90);
        }

        TimeToLiveSpecification SpecOn() => new() { Enabled = true, AttributeName = TtlAttr };
        TimeToLiveSpecification SpecOff() => new() { Enabled = false, AttributeName = TtlAttr };
        var specOnRepr = Repr(SpecOn());

        var echoed = await ddb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest { TableName = first, TimeToLiveSpecification = SpecOn() });
        Ensure(
            Repr(echoed.TimeToLiveSpecification) == specOnRepr,
            $"enabling TTL on the first table must echo {specOnRepr}; got {Repr(echoed.TimeToLiveSpecification)}");
        var live = await AwaitEnabled(ddb, first);
        Ensure(live == ("ENABLED", TtlAttr), $"the first table's TTL must be ENABLED on {Py.Repr(TtlAttr)}; got {Py.Repr(live)}");

        var error = await FidelityContext.CaptureError(() => ddb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest { TableName = first, TimeToLiveSpecification = SpecOff() }))
            ?? throw Fail("the TTL change was expected to be refused but was accepted");
        var refused = (error.Code, error.Message);
        Ensure(
            refused == ("ValidationException", IntervalMessage),
            $"a second TTL change on the same table inside the interval must be refused with " +
            $"('ValidationException', {Py.Repr(IntervalMessage)}); got {Py.Repr(refused)}");
        var firstState = await TtlState(ddb, first);
        Ensure(
            firstState == ("ENABLED", TtlAttr),
            $"the refused disable must leave the first table's TTL ENABLED on {Py.Repr(TtlAttr)}; got {Py.Repr(firstState)}");

        var secondState = await TtlState(ddb, second);
        Ensure(
            secondState == ("DISABLED", null),
            $"the untouched second table must still report TTL DISABLED with no attribute; got {Py.Repr(secondState)}");
        var accepted = await ddb.UpdateTimeToLiveAsync(new UpdateTimeToLiveRequest { TableName = second, TimeToLiveSpecification = SpecOn() });
        Ensure(
            Repr(accepted.TimeToLiveSpecification) == specOnRepr,
            $"the second table's first TTL change must be accepted although the first table is inside " +
            $"its interval; got {Repr(accepted.TimeToLiveSpecification)}");
        Ensure(
            await AwaitEnabled(ddb, second) == ("ENABLED", TtlAttr),
            $"the second table's TTL must reach ENABLED on {Py.Repr(TtlAttr)}; got {Py.Repr(await TtlState(ddb, second))}");
    }

    private static string Repr(TimeToLiveSpecification? spec) =>
        spec is null ? "None" : $"{{'Enabled': {Py.Repr(spec.Enabled)}, 'AttributeName': {Py.Repr(spec.AttributeName)}}}";

    private static async Task<string> NewTable(FidelityContext ctx, IAmazonDynamoDB ddb, string label)
    {
        var name = FidelityContext.UniqueName($"sim2real-ttlscope-{label}-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("id", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("id", KeyType.HASH)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await ddb.DeleteTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        return name;
    }

    private static async Task<(string?, string?)> TtlState(IAmazonDynamoDB ddb, string table)
    {
        var desc = (await ddb.DescribeTimeToLiveAsync(new DescribeTimeToLiveRequest { TableName = table })).TimeToLiveDescription;
        return (desc.TimeToLiveStatus?.Value, desc.AttributeName);
    }

    /// <summary>Poll DescribeTimeToLive until TTL is ENABLED; raise with the last state otherwise.</summary>
    private static async Task<(string?, string?)> AwaitEnabled(IAmazonDynamoDB ddb, string table, double budgetSeconds = 150.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var state = await TtlState(ddb, table);
            if (state.Item1 == "ENABLED")
            {
                return state;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"TTL on a table never reached ENABLED; last state {Py.Repr(state)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2.0));
        }
    }
}
