// Translated from behavioral/dynamodb/check_vvd_put_attribute_not_exists_rejects_existing_composite_key.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-put-attribute-not-exists-rejects-existing-composite-key</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdPutAttributeNotExistsRejectsExistingCompositeKey
{
    private const string Check = "vvd-put-attribute-not-exists-rejects-existing-composite-key";

    /// <summary>
    /// attribute_not_exists(PK) is evaluated against the item at the full (PK, SK) key: a repeat
    /// put fails with ConditionalCheckFailedException and keeps the value; a new SK succeeds.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-put-attribute-not-exists-rejects-existing-composite-key")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-cond-");
        await VvdTables.PkSkTable(ctx, ddb, name, [("sim2real", Check)]);

        Task<PutItemResponse> Put(string sk, string v) => ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            ConditionExpression = "attribute_not_exists(PK)",
            Item = Item(("PK", S("APP#1")), ("SK", S(sk)), ("v", S(v))),
        });

        await Put("META", "original");
        var (code, msg) = await TableInventory.Error(() => Put("META", "overwrite"));
        Ensure(code == "ConditionalCheckFailedException", $"a guarded put on an existing key raised {Py.Repr(code)}");
        const string expected = "The conditional request failed";
        Ensure(msg == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(msg)}");
        var kept = (await ddb.ConsistentItem(name, Item(("PK", S("APP#1")), ("SK", S("META")))))!["v"].S;
        Ensure(kept == "original", $"the refused put changed the stored value to {Py.Repr(kept)}");

        // Positive control: same partition, new sort key — no item exists there, so it is accepted.
        await Put("CONFIG", "second");
        var n = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            ConsistentRead = true,
            KeyConditionExpression = "PK = :p",
            ExpressionAttributeValues = Item((":p", S("APP#1"))),
        })).Count;
        Ensure(n == 2, $"partition APP#1 holds {n} items after the control put, expected 2");
    }
}
