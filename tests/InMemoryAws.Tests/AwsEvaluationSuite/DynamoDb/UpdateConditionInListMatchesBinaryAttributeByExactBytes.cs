// Translated from behavioral/dynamodb/check_update_condition_in_list_matches_binary_attribute_by_exact_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-condition-in-list-matches-binary-attribute-by-exact-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateConditionInListMatchesBinaryAttributeByExactBytes
{
    private const string Check = "update-condition-in-list-matches-binary-attribute-by-exact-bytes";

    private static readonly byte[] Stored = [0x00, 0x7F, 0x80, 0xFF, 0x41];

    /// <summary>
    /// A condition `blob IN (...)` on a Binary attribute holds when one listed B value has the same bytes;
    /// a one-byte-off B value or an S of the same base64 text does not match and the update is not applied.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-condition-in-list-matches-binary-attribute-by-exact-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-binin-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(
            table,
            Math.Max(30.0, ctx.TimeLeftSeconds - 45.0),
            status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("id", S("digest")));
        await ddb.PutItemAsync(table, Item(("id", S("digest")), ("blob", B(Stored)), ("hits", N("0"))));

        byte[] nearMiss = [.. Stored[..^1], (byte)(Stored[^1] ^ 0x01)];
        var asText = Convert.ToBase64String(Stored);

        // No listed value matches: a near-miss byte string and a String carrying the base64 text.
        var (code, message) = (await Refusal(
            () => ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = "ADD hits :one",
                ConditionExpression = "#blob IN (:near, :text)",
                ExpressionAttributeNames = Names(("#blob", "blob")),
                ExpressionAttributeValues = Item((":one", N("1")), (":near", B(nearMiss)), (":text", S(asText))),
            }),
            answer => $"the update was expected to be refused but was applied: {answer}")).CodeAndMessage();
        Ensure(
            Py.Equal((code, message), ConditionFailed),
            $"an IN list with no byte-equal Binary value answered {Py.Repr((code, message))}");
        var held = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(held["hits"], N("0")), $"the failed condition still applied the update: {Py.Repr(held["hits"])}");

        // The same list with the exact bytes added as a third operand holds.
        var output = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "ADD hits :one",
            ConditionExpression = "#blob IN (:near, :text, :exact)",
            ExpressionAttributeNames = Names(("#blob", "blob")),
            ExpressionAttributeValues = Item(
                (":one", N("1")), (":near", B(nearMiss)), (":text", S(asText)), (":exact", B(Stored))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        });
        Ensure(Py.Equal(output.Attributes, Item(("hits", N("1")))), $"UPDATED_NEW was {Py.Repr(output.Attributes)}");
        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["hits"], N("1")), $"the matching IN condition left hits at {Py.Repr(stored["hits"])}");
        Ensure(Py.Equal(stored["blob"], B(Stored)), $"the Binary attribute changed to {Py.Repr(stored["blob"])}");
    }
}
