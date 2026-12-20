// Translated from behavioral/dynamodb/check_update_item_ordering_between_two_stored_number_set_paths.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-ordering-between-two-stored-number-set-paths</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemOrderingBetweenTwoStoredNumberSetPaths
{
    private const string Check = "update-item-ordering-between-two-stored-number-set-paths";

    /// <summary>
    /// &lt;, &lt;=, &gt; and &gt;= between two stored Number Sets named by path parse and evaluate false, so
    /// the write fails its condition and changes nothing; between two stored Numbers they hold.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-ordering-between-two-stored-number-set-paths")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-nspath-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTableWithin(ddb, table, 120));
        await ddb.UntilActive(table, Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0)), status => $"table stayed {Py.Repr(status)} past its deadline");

        var key = Item(("pk", S("pair")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("pair")),
            ("low", NS("1", "2")),
            ("high", NS("8", "9")),
            ("qty_low", N("1")),
            ("qty_high", N("9")),
            ("rev", N("0"))));

        Task<UpdateItemResponse> SetRev(string condition, int next) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET rev = :next",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":next", N(next.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
        });

        foreach (var op in new[] { "<", "<=", ">", ">=" })
        {
            var got = await RefusedWith(() => SetRev($"low {op} high", 1), answer => $"the conditional update went through: {answer}");
            Ensure(Py.Equal(got, ConditionFailed), $"low {op} high between two stored Number Sets answered {Py.Repr(got)}");
        }

        var untouched = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(untouched["rev"], N("0")), $"a refused conditional update changed rev to {Py.Repr(untouched["rev"])}");

        // Legal neighbour: the same path-to-path comparators between two stored Numbers hold.
        var step = 1;
        foreach (var op in new[] { "<", "<=" })
        {
            await SetRev($"qty_low {op} qty_high", step++);
        }

        foreach (var op in new[] { ">", ">=" })
        {
            await SetRev($"qty_high {op} qty_low", step++);
        }

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["rev"], N("4")), $"four held Number comparisons left rev at {Py.Repr(final["rev"])}");
        Ensure(
            Py.Equal(Sorted(final["low"].NS), new[] { "1", "2" }) && Py.Equal(Sorted(final["high"].NS), new[] { "8", "9" }),
            $"the compared sets changed: low {Py.Repr(final["low"])}, high {Py.Repr(final["high"])}");
    }
}
