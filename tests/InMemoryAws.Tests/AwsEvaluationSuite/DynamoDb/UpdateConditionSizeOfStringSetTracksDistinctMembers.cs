// Translated from behavioral/dynamodb/check_update_condition_size_of_string_set_tracks_distinct_members.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-size-of-string-set-tracks-distinct-members</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionSizeOfStringSetTracksDistinctMembers
{
    private const string Check = "update-condition-size-of-string-set-tracks-distinct-members";

    /// <summary>Seconds a table wait may take: under the runner's budget, never below a floor.</summary>
    private static double WaitBudget(FidelityContext ctx) => Math.Max(10.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));

    /// <summary>
    /// size() over a String Set in an UpdateItem condition counts distinct members: an ADD of a
    /// member already present leaves it unchanged, and ADD and DELETE of new members move it.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-size-of-string-set-tracks-distinct-members")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-sizess-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTable(ddb, table, waitMaxAttempts: Math.Max(5, (int)(WaitBudget(ctx) / 2)))());
        await ddb.WaitForTableExists(table, delaySeconds: 1, maxAttempts: (int)WaitBudget(ctx));

        var key = Item(("pk", S("palette")));
        await ddb.PutItemAsync(table, Item(("pk", S("palette")), ("colours", SS("red", "green")), ("hits", N("0"))));

        async Task<Dictionary<string, AttributeValue>> GatedBump(int count) => (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "size(colours) = :n",
            ExpressionAttributeValues = Item((":one", N("1")), (":n", N(count.ToString(CultureInfo.InvariantCulture)))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;

        Task Add(string expression, string placeholder, params string[] members) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = expression,
            ExpressionAttributeValues = Item((placeholder, SS(members))),
        });

        // Re-adding a member already in the set does not grow it.
        await Add("ADD colours :dup", ":dup", "red");
        var (code, message) = (await Refusal(
            () => GatedBump(3),
            answer => $"the update was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"size(colours) = 3 after re-adding 'red' answered {Py.Repr((code, message))}, " +
            $"expected {Py.Repr(ConditionFailed)}");
        var first = await GatedBump(2);
        Ensure(Py.Equal(first, Item(("hits", N("1")))), $"size(colours) = 2 gated update returned {Py.Repr(first)}");

        await Add("ADD colours :more", ":more", "blue", "green", "teal");
        var second = await GatedBump(4);
        Ensure(Py.Equal(second, Item(("hits", N("2")))), $"size(colours) = 4 gated update returned {Py.Repr(second)}");

        await Add("DELETE colours :gone", ":gone", "red", "green", "absent");
        var third = await GatedBump(2);
        Ensure(Py.Equal(third, Item(("hits", N("3")))), $"size(colours) = 2 gated update returned {Py.Repr(third)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        Ensure(
            Py.Equal(Sorted(item["colours"].SS), new[] { "blue", "teal" }) && Py.Equal(item["hits"], N("3")),
            $"item reads back colours={Py.Repr(item["colours"])} hits={Py.Repr(item["hits"])}, " +
            "expected colours {blue, teal} and hits 3");
    }
}
