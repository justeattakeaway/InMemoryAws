// Translated from behavioral/dynamodb/check_update_item_attribute_exists_holds_on_binary_set_in_map_and_list.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.update-item-attribute-exists-holds-on-binary-set-in-map-and-list</summary>
[Category("AwsEvaluationSuite")]
public sealed class UpdateItemAttributeExistsHoldsOnBinarySetInMapAndList
{
    private const string Check = "update-item-attribute-exists-holds-on-binary-set-in-map-and-list";

    /// <summary>
    /// attribute_exists holds for a Binary Set held in a map and in a list element, so guarded
    /// UpdateItems apply; once the nested set's last member is deleted the same guard fails.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Expressions.OperatorsAndFunctions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.update-item-attribute-exists-holds-on-binary-set-in-map-and-list")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ddb-abs-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(DropTable(ddb, table));
        await ddb.UntilActive(table, BudgetSeconds(ctx), status => $"table {Py.Repr(table)} still {Py.Repr(status)} when the wait ran out");

        var key = Item(("pk", S("keys-1")));
        await ddb.PutItemAsync(table, Item(
            ("pk", S("keys-1")),
            ("vault", M(("key_set", BS([0x0a])))),
            ("rings", L(S("spare"), BS([0x01], [0x02]))),
            ("uses", N("0"))));

        Task<UpdateItemResponse> Use(string condition, string update = "SET uses = uses + :one", Dictionary<string, AttributeValue>? extra = null)
        {
            var values = Item((":one", N("1")));
            foreach (var (name, value) in extra ?? [])
            {
                values[name] = value;
            }

            return ddb.UpdateItemAsync(new UpdateItemRequest
            {
                TableName = table,
                Key = key,
                UpdateExpression = update,
                ConditionExpression = condition,
                ExpressionAttributeValues = values,
                ReturnValues = ReturnValue.UPDATED_NEW,
            });
        }

        var inMap = await Use("attribute_exists(vault.key_set)");
        Ensure(Py.Equal(inMap.Attributes, Item(("uses", N("1")))), $"guard on the set in a map returned {Py.Repr(inMap.Attributes)}");

        var inList = await Use("attribute_exists(rings[1])");
        Ensure(Py.Equal(inList.Attributes, Item(("uses", N("2")))), $"guard on the set in a list element returned {Py.Repr(inList.Attributes)}");

        var emptied = await Use(
            "attribute_exists(vault.key_set)",
            "SET uses = uses + :one DELETE vault.key_set :gone",
            Item((":gone", BS([0x0a]))));
        Ensure(Py.Equal(emptied.Attributes, Item(("uses", N("3")))), $"deleting the last member returned {Py.Repr(emptied.Attributes)}");

        var got = await RefusedWith(() => Use("attribute_exists(vault.key_set)"), answer => $"the call was expected to be refused but returned {answer}");
        Ensure(Py.Equal(got, ConditionFailed), $"attribute_exists on the emptied nested set answered {Py.Repr(got)}");

        var stored = (await ddb.ConsistentItem(table, key))!;
        Ensure(Py.Equal(stored["uses"], N("3")), $"uses is {Py.Repr(stored["uses"])}; the refused write must not count");
        Ensure(Py.Equal(stored["vault"], M()), $"the map read back as {Py.Repr(stored["vault"])}, expected it empty");
        var ring = stored["rings"].L;
        Ensure(
            Py.Equal(ring[0], S("spare")) && Py.Equal(SortedBytes(ring[1].BS), new[] { new byte[] { 0x01 }, [0x02] }),
            $"the list read back as {Py.Repr(stored["rings"])}");
    }
}
