// Translated from behavioral/dynamodb/check_update_item_condition_contains_number_set_member_by_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-condition-contains-number-set-member-by-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemConditionContainsNumberSetMemberByValue
{
    private const string Check = "update-item-condition-contains-number-set-member-by-value";

    /// <summary>
    /// contains(numberSet, :n) in an UpdateItem condition matches a member by numeric value,
    /// whatever its spelling; a non-member or a string of the same digits fails the condition.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-condition-contains-number-set-member-by-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-ddb-ns-contains-");
        await ddb.CreateKeyedTable(table, "boot", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 60.0),
            _ => $"table {table} did not become ACTIVE");

        var key = Item(("boot", S("trail-runner")));
        await ddb.PutItemAsync(table, Item(("boot", S("trail-runner")), ("sizes", NS("8", "10.5", "12")), ("matches", N("0"))));

        Task<UpdateItemResponse> BumpIfContains(AttributeValue value) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD matches :one",
            ConditionExpression = "contains(sizes, :probe)",
            ExpressionAttributeValues = Item((":probe", value), (":one", N("1"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        async Task<AttributeValue> Matches() => (await ddb.ConsistentItem(table, key))!["matches"];

        async Task<(string? Code, string? Message)> Refused(Func<Task<UpdateItemResponse>> call) =>
            (await Refusal(call, answer => $"the conditional write was expected to fail but returned {answer}")).CodeAndMessage();

        var output = await BumpIfContains(N("10.50"));
        Ensure(
            Py.Equal(output.Attributes, Item(("matches", N("1")))),
            $"contains with 10.50 against member 10.5 returned {Py.Repr(output.Attributes)}");

        output = await BumpIfContains(N("8"));
        Ensure(
            Py.Equal(output.Attributes, Item(("matches", N("2")))),
            $"contains with member 8 returned {Py.Repr(new Dictionary<string, object?> { ["Attributes"] = output.Attributes })}");

        var got = await Refused(() => BumpIfContains(N("11")));
        Ensure(Py.Equal(got, ConditionFailed), $"contains with non-member 11 answered {Py.Repr(got)}");

        got = await Refused(() => BumpIfContains(S("12")));
        Ensure(Py.Equal(got, ConditionFailed), $"contains with the string '12' against a number set answered {Py.Repr(got)}");

        var matches = await Matches();
        Ensure(Py.Equal(matches, N("2")), $"matches after the failed conditions is {Py.Repr(matches)}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD sizes :more",
            ExpressionAttributeValues = Item((":more", NS("11"))),
        });
        output = await BumpIfContains(N("11"));
        Ensure(
            Py.Equal(output.Attributes, Item(("matches", N("3")))),
            $"contains 11 after adding it to the set returned {Py.Repr(output.Attributes)}");

        var item = (await ddb.ConsistentItem(table, key))!;
        var sizes = item["sizes"].NS.Select(n => double.Parse(n, CultureInfo.InvariantCulture)).Order().ToList();
        Ensure(
            sizes.SequenceEqual([8.0, 10.5, 11.0, 12.0]) && Py.Equal(item["matches"], N("3")),
            $"final item is {Py.Repr(item)}");
    }
}
