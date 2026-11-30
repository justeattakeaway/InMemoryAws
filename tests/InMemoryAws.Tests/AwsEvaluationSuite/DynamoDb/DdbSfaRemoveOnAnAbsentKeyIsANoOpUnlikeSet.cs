// Translated from behavioral/dynamodb/check_ddb_sfa_remove_on_an_absent_key_is_a_no_op_unlike_set.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SeededTable;
using static InMemoryAws.Tests.AwsEvaluationSuite.SfaEstate;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.ddb-sfa-remove-on-an-absent-key-is-a-no-op-unlike-set</summary>
[Category("AwsEvaluationSuite")]
public sealed class DdbSfaRemoveOnAnAbsentKeyIsANoOpUnlikeSet
{
    private const string Check = "ddb-sfa-remove-on-an-absent-key-is-a-no-op-unlike-set";

    /// <summary>
    /// UpdateItem REMOVE of an attribute a key never had, on a key that holds no item, is a true no-op: it creates nothing.
    /// Only a write that actually changes an attribute -- a SET -- upserts the key-only item, which then joins attribute_exists, never attribute_not_exists.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.ddb-sfa-remove-on-an-absent-key-is-a-no-op-unlike-set")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = await MakeTable(ctx, Check, "ghost");
        await Seed(ctx, name);
        var ghost = Item(("id", S("user-004")), ("timestamp", N("1700000006")));
        var written = Item(("id", S("user-005")), ("timestamp", N("1700000007")));
        foreach (var key in new[] { ghost, written })
        {
            var pre = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = key, ConsistentRead = true });
            Ensure(pre.Item is null, $"the seed already holds {Py.Repr(key)}: {Py.Repr(pre.Item)}");
        }

        var resp = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = ghost,
            UpdateExpression = "REMOVE #a",
            ExpressionAttributeNames = Names(("#a", Attr)),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        Ensure(
            resp.Attributes is null,
            $"REMOVE of an absent attribute on an absent key returned ALL_NEW {Py.Repr(resp.Attributes)}, " +
            "expected no item to have been created");
        var afterRemove = await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = ghost, ConsistentRead = true });
        Ensure(
            afterRemove.Item is null,
            $"the no-op REMOVE created {Py.Repr(afterRemove.Item)}: removing an attribute that was " +
            "never there must not upsert the key");

        var wantWritten = Item(("id", S("user-005")), ("timestamp", N("1700000007")), (Attr, S("ghost")));
        var resp2 = await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = name,
            Key = written,
            UpdateExpression = "SET #a = :v",
            ConditionExpression = "attribute_not_exists(#k)",
            ExpressionAttributeNames = Names(("#a", Attr), ("#k", "id")),
            ExpressionAttributeValues = Item((":v", S("ghost"))),
            ReturnValues = ReturnValue.ALL_NEW,
        });
        Ensure(
            Py.Equal(resp2.Attributes, wantWritten),
            $"a guarded SET on an absent key returned ALL_NEW {Py.Repr(resp2.Attributes)}, " +
            $"expected the upserted item {Py.Repr(wantWritten)}");
        var storedWritten = (await ddb.GetItemAsync(new GetItemRequest { TableName = name, Key = written, ConsistentRead = true })).Item;
        Ensure(
            Py.Equal(storedWritten, wantWritten),
            $"GetItem after the guarded SET returned {Py.Repr(storedWritten)}, expected {Py.Repr(wantWritten)}");

        var have = await ScanExists(ddb, name);
        var lack = await Scan(ddb, name, r =>
        {
            r.FilterExpression = "attribute_not_exists(#a)";
            r.ExpressionAttributeNames = Names(("#a", Attr));
        });
        List<string> wantHave = [.. With.Append("user-005").Order(StringComparer.Ordinal)];
        Ensure(
            Ids(have.Items).SequenceEqual(wantHave) && have.Scanned == All.Count + 1,
            $"attribute_exists returned {TupleRepr(Ids(have.Items))} over {have.Scanned} examined " +
            $"items, expected {TupleRepr(wantHave)} over {All.Count + 1}");
        Ensure(
            Ids(lack.Items).SequenceEqual(Without) && lack.Scanned == All.Count + 1,
            $"attribute_not_exists returned {TupleRepr(Ids(lack.Items))} over {lack.Scanned} examined " +
            $"items, expected exactly {TupleRepr(Without)}: the no-op REMOVE on {Py.Repr(ghost)} created nothing to join it");
    }
}
