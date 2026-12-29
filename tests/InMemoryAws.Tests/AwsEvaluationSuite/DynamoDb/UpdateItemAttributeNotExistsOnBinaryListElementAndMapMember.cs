// Translated from behavioral/dynamodb/check_update_item_attribute_not_exists_on_binary_list_element_and_map_member.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemDicts;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-not-exists-on-binary-list-element-and-map-member</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeNotExistsOnBinaryListElementAndMapMember
{
    private const string Check = "update-item-attribute-not-exists-on-binary-list-element-and-map-member";
    private static readonly (string Alias, string Name)[] AllNames = [("#c", "chunks"), ("#m", "meta"), ("#d", "digest"), ("#s", "stamp")];

    /// <summary>
    /// attribute_not_exists() on a Binary list element or map member fails while it is stored and
    /// holds for an index past the list's end, and holds for the map member once REMOVE has dropped it.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-not-exists-on-binary-list-element-and-map-member")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-bnx-");
        await ddb.CreateKeyedTable(table, "id", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 150));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 150);

        var key = Item(("id", S("bin-1")));
        var chunks = L(B([0x00, 0x01]), B([0xff]));
        var meta = M(("digest", B([0x10, 0x20, 0x30])), ("kind", S("raw")));
        await ddb.PutItemAsync(table, Spread(key, ("chunks", chunks), ("meta", meta)));

        Task<UpdateItemResponse> StampIfAbsent(string path, string stamp) => ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "SET #s = :stamp",
            ConditionExpression = $"attribute_not_exists({path})",
            ExpressionAttributeNames = Used(path),
            ExpressionAttributeValues = Item((":stamp", S(stamp))),
        });

        async Task<Dictionary<string, AttributeValue>> Read() => (await ddb.ConsistentItem(table, key))!;

        foreach (var path in new[] { "#c[1]", "#m.#d" })
        {
            var got = await RefusedWith(
                () => StampIfAbsent(path, path),
                answer => $"the update applied, but its condition should have failed: {answer}");
            Ensure(
                got == ConditionFailed,
                $"attribute_not_exists({path}) on a stored Binary: expected {Py.Repr(ConditionFailed)}, " +
                $"got {Py.Repr(got)}");
        }

        var item = await Read();
        Ensure(!item.ContainsKey("stamp"), $"a failed attribute_not_exists still wrote stamp: {Py.Repr(item)}");

        await StampIfAbsent("#c[2]", "past-end");
        item = await Read();
        Ensure(
            Py.Equal(item.GetValueOrDefault("stamp"), S("past-end")),
            $"attribute_not_exists(chunks[2]) on a two-element list did not apply: {Py.Repr(item)}");
        Ensure(Py.Equal(item["chunks"], chunks), $"the tested list changed to {Py.Repr(item["chunks"])}");

        await ddb.UpdateItemAsync(new UpdateItemRequest
        {
            TableName = table,
            Key = key,
            UpdateExpression = "REMOVE #m.#d",
            ExpressionAttributeNames = Names(("#m", "meta"), ("#d", "digest")),
        });
        await StampIfAbsent("#m.#d", "member-removed");
        item = await Read();
        Ensure(
            Py.Equal(item.GetValueOrDefault("stamp"), S("member-removed")),
            $"attribute_not_exists(meta.digest) after REMOVE did not apply: {Py.Repr(item)}");
        Ensure(
            Py.Equal(item["meta"], M(("kind", S("raw")))),
            $"REMOVE meta.digest left meta as {Py.Repr(item["meta"])}, expected only kind");
    }

    private static Dictionary<string, string> Used(string path) =>
        Names([.. AllNames.Where(n => path.Contains(n.Alias, StringComparison.Ordinal) || n.Alias == "#s")]);
}
