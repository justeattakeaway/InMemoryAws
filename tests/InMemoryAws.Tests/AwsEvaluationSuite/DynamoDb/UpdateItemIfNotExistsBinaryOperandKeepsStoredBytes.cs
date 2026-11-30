// Translated from behavioral/dynamodb/check_update_item_if_not_exists_binary_operand_keeps_stored_bytes.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-if-not-exists-binary-operand-keeps-stored-bytes</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemIfNotExistsBinaryOperandKeepsStoredBytes
{
    private const string Check = "update-item-if-not-exists-binary-operand-keeps-stored-bytes";

    private static readonly byte[] Stored = [0x00, 0xff, .. "kept-bytes"u8, 0x10];
    private static readonly byte[] Fallback = [0x7f, .. "default"u8, 0x00];

    /// <summary>
    /// `SET b = if_not_exists(b, :v)` with a Binary operand keeps a stored Binary value byte for byte,
    /// even when the fallback is another type, and writes the fallback bytes where `b` is absent.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.UpdateExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-if-not-exists-binary-operand-keeps-stored-bytes")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = await MakeTable(ctx, ddb);

        await ddb.PutItemAsync(table, Item(("pk", S("holder")), ("raw_bytes", B(Stored))));

        var kept = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("holder"))),
            UpdateExpression = "SET raw_bytes = if_not_exists(raw_bytes, :fallback)",
            ExpressionAttributeValues = Item((":fallback", B(Fallback))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(kept.GetValueOrDefault("raw_bytes"), B(Stored)),
            $"if_not_exists on a present Binary returned raw_bytes={Py.Repr(kept.GetValueOrDefault("raw_bytes"))}, expected the stored bytes");

        // The fallback's type is irrelevant while the path exists: the stored Binary still wins.
        var otherType = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("holder"))),
            UpdateExpression = "SET raw_bytes = if_not_exists(raw_bytes, :num)",
            ExpressionAttributeValues = Item((":num", N("7"))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(otherType, Item(("raw_bytes", B(Stored)))),
            $"if_not_exists with a Number fallback over a stored Binary returned {Py.Repr(otherType)}, " +
            "expected only raw_bytes with the stored bytes");

        var filled = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("holder"))),
            UpdateExpression = "SET spare_bytes = if_not_exists(spare_bytes, :fallback)",
            ExpressionAttributeValues = Item((":fallback", B(Fallback))),
            ReturnValues = ReturnValue.UPDATED_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(filled, Item(("spare_bytes", B(Fallback)))),
            $"if_not_exists on an absent attribute returned {Py.Repr(filled)}, expected spare_bytes with the fallback bytes");

        var created = (await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = Item(("pk", S("fresh"))),
            UpdateExpression = "SET raw_bytes = if_not_exists(raw_bytes, :fallback)",
            ExpressionAttributeValues = Item((":fallback", B(Fallback))),
            ReturnValues = ReturnValue.ALL_NEW,
        })).Attributes;
        Ensure(
            Py.Equal(created, Item(("pk", S("fresh")), ("raw_bytes", B(Fallback)))),
            $"if_not_exists on an absent item created {Py.Repr(created)}, expected pk and the fallback bytes");

        var holder = await StoredItem(ddb, table, "holder");
        Ensure(
            Py.Equal(holder, Item(("pk", S("holder")), ("raw_bytes", B(Stored)), ("spare_bytes", B(Fallback)))),
            $"a consistent read of the updated item returned {Py.Repr(holder)}");
        var fresh = await StoredItem(ddb, table, "fresh");
        Ensure(
            Py.Equal(fresh, Item(("pk", S("fresh")), ("raw_bytes", B(Fallback)))),
            $"a consistent read of the item if_not_exists created returned {Py.Repr(fresh)}");
    }

    /// <summary>The check's <c>_make_table</c>: create the table, register its cleanup, and wait until it is ACTIVE.</summary>
    private static async Task<string> MakeTable(FidelityContext ctx, IAmazonDynamoDB ddb)
    {
        var name = FidelityContext.UniqueName("sim2real-ine-bin-");
        await ddb.CreateKeyedTable(name, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, name, waitMaxAttempts: 90));
        var budget = Math.Max(30.0, Math.Min(240.0, ctx.TimeLeftSeconds - 90.0));
        await ddb.UntilActive(name, budget, status => $"table stayed {Py.Repr(status)} for {budget:F0}s, never ACTIVE");
        return name;
    }

    /// <summary>The check's <c>_stored</c>: a consistent read, or an empty item.</summary>
    private static async Task<Dictionary<string, AttributeValue>> StoredItem(IAmazonDynamoDB ddb, string table, string pk) =>
        await ddb.ConsistentItem(table, Item(("pk", S(pk)))) ?? [];
}
