// Translated from behavioral/dynamodb/check_update_item_begins_with_on_list_path_is_false_and_list_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-begins-with-on-list-path-is-false-and-list-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemBeginsWithOnListPathIsFalseAndListPrefixRejected
{
    private const string Check = "update-item-begins-with-on-list-path-is-false-and-list-prefix-rejected";

    /// <summary>
    /// begins_with on a List path is a false condition, not an error, so its NOT form applies;
    /// a List prefix operand is refused with ValidationException, and the element path matches.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-begins-with-on-list-path-is-false-and-list-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-bwlist-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var key = Item(("pk", S("shelf")));
        await ddb.PutItemAsync(table, Spread(key, ("labels", L(S("alpha"), S("beta"))), ("bumps", N("0"))));

        Task<UpdateItemResponse> Bump(string condition, AttributeValue pre) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET bumps = bumps + :one",
            ConditionExpression = condition,
            ExpressionAttributeValues = Item((":one", N("1")), (":pre", pre)),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });

        Task<(string? Code, string? Message)> RefusedBump(string condition, AttributeValue pre) => RefusedWith(
            () => Bump(condition, pre),
            answer => $"the update was expected to be refused but was applied: {answer}");

        async Task<string> Bumps() => (await ddb.ConsistentItem(table, key))!["bumps"].N;

        var prefix = S("al");

        var got = await RefusedBump("begins_with(labels, :pre)", prefix);
        Ensure(got == ConditionFailed, $"begins_with on a List path answered {Py.Repr(got)}, expected a failed condition");
        var afterFalse = await Bumps();
        Ensure(afterFalse == "0", $"a failed begins_with still changed the item: bumps={Py.Repr(afterFalse)}");

        var negated = await Bump("NOT begins_with(labels, :pre)", prefix);
        Ensure(
            Py.Equal(negated.Attributes["bumps"], N("1")),
            $"NOT begins_with on a List path did not apply once: {Py.Repr(negated.Attributes)}");

        var listPrefix = L(S("al"));
        got = await RefusedBump("begins_with(labels, :pre)", listPrefix);
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Invalid ConditionExpression: Incorrect operand type for " +
            "operator or function; operator or function: begins_with, operand type: L");
        Ensure(got == want, $"a List prefix operand answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var afterInvalid = await Bumps();
        Ensure(afterInvalid == "1", $"a refused expression still changed the item: bumps={Py.Repr(afterInvalid)}");

        var element = await Bump("begins_with(labels[0], :pre)", prefix);
        Ensure(
            Py.Equal(element.Attributes["bumps"], N("2")),
            $"begins_with on the list's first String element did not apply: {Py.Repr(element.Attributes)}");
        var second = await RefusedBump("begins_with(labels[1], :pre)", prefix);
        Ensure(second == ConditionFailed, $"begins_with on an element without the prefix answered {Py.Repr(second)}");

        var final = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(final["bumps"], N("2")), $"final bumps {Py.Repr(final["bumps"])}, expected exactly 2");
        Ensure(
            Py.Equal(final["labels"], L(S("alpha"), S("beta"))),
            $"the list the conditions read changed: {Py.Repr(final["labels"])}");
    }
}
