// Translated from behavioral/dynamodb/check_update_item_condition_between_list_operand_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Net;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-between-list-operand-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionBetweenListOperandRejected
{
    private const string Check = "update-item-condition-between-list-operand-rejected";

    private const string BetweenList =
        "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
        "operator or function; operator or function: BETWEEN, operand type: L";

    private const string Unmet = "The conditional request failed";

    /// <summary>
    /// An UpdateItem condition using BETWEEN with a List bound is refused before evaluation, while
    /// numeric bounds over a stored List simply fail the condition and over a Number apply the update.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-between-list-operand-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-btwl-");
        var waitS = Math.Max(30.0, ctx.TimeLeftSeconds - 60.0);

        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => DropTableAndPoll(ddb, table, waitS));
        await ddb.UntilActive(
            table,
            waitS,
            status => $"table status {Py.Repr(status)} after {Seconds(waitS)}s, expected ACTIVE");

        var key = Item(("pk", S("reading")));
        var original = Item(
            ("pk", S("reading")),
            ("lvl", N("7")),
            ("samples", L(N("3"), N("8"))),
            ("mark", S("start")));
        await ddb.PutItemAsync(table, original);

        Task<UpdateItemResponse> Update(string condition, params (string Name, AttributeValue Value)[] values) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET mark = :m",
                ConditionExpression = condition,
                ExpressionAttributeValues = Item([(":m", S("moved")), .. values]),
            });

        var listLo = L(N("1"));
        var listHi = L(N("9"));
        (string Label, (string, AttributeValue)[] Values)[] cases =
        [
            ("both bounds L", [(":lo", listLo), (":hi", listHi)]),
            ("lower bound L", [(":lo", listLo), (":hi", N("9"))]),
            ("upper bound L", [(":lo", N("1")), (":hi", listHi)]),
        ];
        foreach (var (label, values) in cases)
        {
            var refused = (await Refusal(
                () => Update("lvl BETWEEN :lo AND :hi", values),
                answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
            Ensure(
                Py.Equal(refused, ("ValidationException", BetweenList)),
                $"'lvl BETWEEN :lo AND :hi' with {label} answered {Py.Repr(refused)}, expected " +
                $"('ValidationException', {Py.Repr(BetweenList)})");
        }

        // A stored List attribute is not refused: it is not orderable, so BETWEEN is simply false.
        var got = (await Refusal(
            () => Update("samples BETWEEN :lo AND :hi", (":lo", N("1")), (":hi", N("9"))),
            answer => $"the call was expected to be refused but returned {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal(got, ("ConditionalCheckFailedException", Unmet)),
            $"'samples BETWEEN :lo AND :hi' with samples stored as L answered {Py.Repr(got)}, expected " +
            $"('ConditionalCheckFailedException', {Py.Repr(Unmet)})");

        var item = await ddb.ConsistentItem(table, key);
        Ensure(Py.Equal(item, original), $"item after the refused conditional updates is {Py.Repr(item)}, expected {Py.Repr(original)}");

        // Legal neighbour: Number bounds around a stored Number apply the update.
        var resp = await Update("lvl BETWEEN :lo AND :hi", (":lo", N("1")), (":hi", N("9")));
        Ensure(resp.HttpStatusCode == HttpStatusCode.OK, $"numeric BETWEEN update answered {Py.Repr(resp.HttpStatusCode)}");
        var final = await ddb.ConsistentItem(table, key);
        var expected = new Dictionary<string, AttributeValue>(original, StringComparer.Ordinal) { ["mark"] = S("moved") };
        Ensure(
            Py.Equal(final, expected),
            $"item after 'lvl BETWEEN 1 AND 9' with lvl=7 is {Py.Repr(final)}, expected mark='moved'");
    }

    private static string Seconds(double seconds) => seconds.ToString("F0", CultureInfo.InvariantCulture);

    /// <summary>The check's <c>_drop_table</c>: delete the table and poll until DescribeTable answers not-found.</summary>
    private static async Task DropTableAndPoll(IAmazonDynamoDB ddb, string name, double budgetS)
    {
        try
        {
            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }

        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetS);
        while (true)
        {
            try
            {
                await ddb.DescribeTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table still present {Seconds(budgetS)}s after DeleteTable");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
