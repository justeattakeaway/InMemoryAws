// Translated from behavioral/dynamodb/check_put_item_condition_name_substitute_over_65535_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.put-item-condition-name-substitute-over-65535-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutItemConditionNameSubstituteOver65535CharactersRejected
{
    private const string Check = "put-item-condition-name-substitute-over-65535-characters-rejected";
    private const int Bound = 65535;

    /// <summary>
    /// A PutItem whose condition names an attribute through a 65535-character substitute is
    /// evaluated and replaces the item; a 65536-character substitute refuses the put unwritten.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Constraints.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.put-item-condition-name-substitute-over-65535-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-behav-picn-");
        await ddb.CreateKeyedTable(table, "doc", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 120));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var boundName = new string('p', Bound);
        var key = Item(("doc", S("draft")));
        await ddb.PutItemAsync(table, key.Plus((boundName, S("v1"))));

        static string Accepted(string output) =>
            $"the conditional put was accepted, returning {Py.Repr(output[..Math.Min(300, output.Length)])}";

        // the condition must read the existing attribute, so a wrong match fails as a refusal
        var stale = (await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = key.Plus(("rev", N("2"))),
                ConditionExpression = "#a = :old",
                ExpressionAttributeNames = Names(("#a", boundName)),
                ExpressionAttributeValues = Item((":old", S("v0"))),
            }),
            Accepted)).CodeAndMessage();
        Ensure(
            stale == ConditionFailed,
            $"a condition on the {Bound}-character name that does not hold gave {Py.Repr(stale)}");

        await ddb.PutItemAsync(new PutItemRequest
        {
            TableName = table,
            Item = key.Plus(("rev", N("2"))),
            ConditionExpression = "#a = :old",
            ExpressionAttributeNames = Names(("#a", boundName)),
            ExpressionAttributeValues = Item((":old", S("v1"))),
        });
        var replaced = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(replaced, key.Plus(("rev", N("2")))),
            "the condition that holds should let the put replace the item; read attribute name " +
            $"lengths {Py.Repr((replaced ?? []).Keys.Select(n => n.Length).Order().ToList())}");

        var overName = boundName + "p";
        var got = (await Refusal(
            () => ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = key.Plus(("rev", N("3"))),
                ConditionExpression = "attribute_not_exists(#a)",
                ExpressionAttributeNames = Names(("#a", overName)),
            }),
            Accepted)).CodeAndMessage();
        var want = (
            "ValidationException",
            "1 validation error detected: " +
            $"Attribute name is too large, must be less than {Bound + 1} bytes for key #a");
        Ensure(got == want, $"a {overName.Length}-character substitute gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var final = await ddb.ConsistentItem(table, key);
        Ensure(
            Py.Equal(final, key.Plus(("rev", N("2")))),
            $"the refused put must leave rev 2 in place; read {Py.Repr(final)}");
    }
}
