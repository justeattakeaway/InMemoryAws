// Translated from behavioral/dynamodb/check_update_item_begins_with_string_prefix_gates_the_write.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-string-prefix-gates-the-write</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithStringPrefixGatesTheWrite
{
    private const string Check = "update-item-begins-with-string-prefix-gates-the-write";

    /// <summary>
    /// begins_with on a String attribute is true for a leading substring, so UpdateItem applies,
    /// and false for a substring that is not at the start, so the write is refused and nothing changes.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-string-prefix-gates-the-write")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwstr-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("id", S("route-7")));
        var seeded = Item(("id", S("route-7")), ("path", S("north/harbor/gate")), ("visits", N("0")));
        await ddb.PutItemAsync(table, seeded);

        Task<UpdateItemResponse> Bump(string prefix, ReturnValuesOnConditionCheckFailure? onFailure = null) =>
            ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "SET visits = visits + :one",
                ConditionExpression = "begins_with(#p, :pre)",
                ExpressionAttributeNames = Names(("#p", "path")),
                ExpressionAttributeValues = Item((":one", N("1")), (":pre", S(prefix))),
                ReturnValues = ReturnValue.UPDATED_NEW,
                ReturnValuesOnConditionCheckFailure = onFailure,
            });

        async Task<(string? Code, string? Message, Dictionary<string, AttributeValue>? Old)> Refused(
            Func<Task<UpdateItemResponse>> call)
        {
            var exc = await Refusal(call, answer => $"the conditional write was applied but should not have been: {answer}");
            return (exc.Code, exc.Message, exc.OldItem());
        }

        var first = await Bump("north/");
        Ensure(
            Py.Equal(first.Attributes, Item(("visits", N("1")))),
            $"a leading-substring begins_with did not apply the update: {Py.Repr(first.Attributes)}");
        var whole = await Bump("north/harbor/gate");
        Ensure(
            Py.Equal(whole.Attributes, Item(("visits", N("2")))),
            $"a prefix equal to the whole value did not apply the update: {Py.Repr(whole.Attributes)}");

        var (code, message, old) = await Refused(() => Bump("harbor/", ReturnValuesOnConditionCheckFailure.ALL_OLD));
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"a substring that does not start the value gave {Py.Repr((code, message))}");
        var expected = new Dictionary<string, AttributeValue>(seeded, StringComparer.Ordinal) { ["visits"] = N("2") };
        Ensure(Py.Equal(old, expected), $"the refused write reported old item {Py.Repr(old)}, expected {Py.Repr(expected)}");

        (code, message, _) = await Refused(() => Bump("North/"));
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"a prefix differing only in letter case gave {Py.Repr((code, message))}");

        var stored = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(stored, expected),
            $"after two refused writes the item is {Py.Repr(stored)}, expected {Py.Repr(expected)}");
    }
}
