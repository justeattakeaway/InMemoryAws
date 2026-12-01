// Translated from behavioral/dynamodb/check_ddb_frc_conditional_put_against_an_empty_tag_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.FrcEstate;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-frc-conditional-put-against-an-empty-tag-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbFrcConditionalPutAgainstAnEmptyTagRejected
{
    private const string Check = "ddb-frc-conditional-put-against-an-empty-tag-rejected";

    /// <summary>
    /// A PutItem conditioned on tag &lt;&gt; '' succeeds on the 'active' item but fails on an empty-tag item
    /// with ConditionalCheckFailedException and the exact message, leaving that item unchanged.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-frc-conditional-put-against-an-empty-tag-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "cond");
        await Seed(ctx, name);
        PutItemRequest Conditional(Dictionary<string, AttributeValue> item) => new()
        {
            TableName = name,
            Item = item,
            ConditionExpression = "tag <> :e",
            ExpressionAttributeValues = Item((":e", S(""))),
        };

        await ddb.PutItemAsync(Conditional(Item(("id", S("item3")), ("tag", S("done")), ("ResolvedAt", N("1")))));
        var ctl = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("id", S("item3"))), ConsistentRead = true })).Item;
        Ensure(Py.Equal(ctl["tag"], S("done")), $"the control conditional put left item3 as {Py.Repr(ctl)}");
        var (code, msg) = await Error(() => ddb.PutItemAsync(Conditional(Item(("id", S("item1")), ("tag", S("overwritten"))))));
        Ensure(
            code == "ConditionalCheckFailedException",
            $"the conditional put on item1 was refused {Py.Repr(code)}, expected ConditionalCheckFailedException");
        const string expected = "The conditional request failed";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        var got = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = Item(("id", S("item1"))), ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(got, SeedItems()[0]),
            $"item1 reads {Py.Repr(got)} after the refused put, expected {Py.Repr(SeedItems()[0])}");
    }
}
