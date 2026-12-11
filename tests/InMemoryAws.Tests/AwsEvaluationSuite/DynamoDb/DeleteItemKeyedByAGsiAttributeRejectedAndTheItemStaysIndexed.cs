// Translated from behavioral/dynamodb/check_delete_item_keyed_by_a_gsi_attribute_rejected_and_the_item_stays_indexed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemKeyChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-item-keyed-by-a-gsi-attribute-rejected-and-the-item-stays-indexed</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteItemKeyedByAGsiAttributeRejectedAndTheItemStaysIndexed
{
    private const string Check = "delete-item-keyed-by-a-gsi-attribute-rejected-and-the-item-stays-indexed";
    private const string Index = "by-plate";

    private static readonly Dictionary<string, AttributeValue>[] Cars =
    [
        Item(("vin", S("v-01")), ("plate", S("KX-417")), ("colour", S("teal"))),
        Item(("vin", S("v-02")), ("plate", S("QM-902")), ("colour", S("rust"))),
    ];

    /// <summary>
    /// DeleteItem takes only the table's own primary key: a key made of a global secondary index's
    /// key attribute is refused and deletes nothing, and the table-key delete then empties the index.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-item-keyed-by-a-gsi-attribute-rejected-and-the-item-stays-indexed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-delgsikey-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions =
            [
                new AttributeDefinition("vin", ScalarAttributeType.S),
                new AttributeDefinition("plate", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("vin", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("plate", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.KEYS_ONLY },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTableWhenSettled(ddb, name));
        await ddb.AwaitTableAndIndexesActive(name, 300, _ => $"table {Py.Repr(name)} and its index were not ACTIVE within 300.0s");

        foreach (var car in Cars)
        {
            await ddb.PutItemAsync(name, car);
        }

        var (target, bystander) = (Cars[0], Cars[1]);
        await IndexConverges(ddb, name, target["plate"].S, ["v-01"]);
        await IndexConverges(ddb, name, bystander["plate"].S, ["v-02"]);

        var refused = (await Refusal(
            () => ddb.DeleteItemAsync(new DeleteItemRequest { TableName = name, Key = Item(("plate", target["plate"])) }),
            answer => $"the call was expected to be refused but answered {answer}")).CodeAndMessage();
        Ensure(
            refused == ("ValidationException", "The provided key element does not match the schema"),
            $"DeleteItem keyed by the index attribute answered {Py.Repr(refused)}");
        var kept = await ddb.ConsistentItem(name, Item(("vin", target["vin"])));
        Ensure(Py.Equal(kept, target), $"after the refused delete the table holds {Py.Repr(kept)}, expected {Py.Repr(target)}");
        var still = await VinsFor(ddb, name, target["plate"].S);
        Ensure(still.SequenceEqual(["v-01"]), $"after the refused delete the index lists {Py.Repr(still)} for the plate");

        var old = await ddb.DeleteItemAsync(new DeleteItemRequest
        {
            TableName = name,
            Key = Item(("vin", target["vin"])),
            ReturnValues = ReturnValue.ALL_OLD,
        });
        Ensure(Py.Equal(old.Attributes, target), $"the table-key delete returned {Py.Repr(old.Attributes)}, expected the stored item");
        var absent = await ddb.ConsistentItem(name, Item(("vin", target["vin"])));
        Ensure(absent is null, $"the deleted item still reads back: {Py.Repr(absent)}");
        await IndexConverges(ddb, name, target["plate"].S, []);
        var survivor = await VinsFor(ddb, name, bystander["plate"].S);
        Ensure(survivor.SequenceEqual(["v-02"]), $"the other item's index entry became {Py.Repr(survivor)}");
    }

    private static async Task<List<string>> VinsFor(IAmazonDynamoDB ddb, string name, string plate)
    {
        var page = await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            IndexName = Index,
            KeyConditionExpression = "plate = :p",
            ExpressionAttributeValues = Item((":p", S(plate))),
        });
        return Sorted(page.Items.Select(i => i["vin"].S));
    }

    /// <summary>Poll the index for <paramref name="plate"/> until it lists exactly <paramref name="want"/>; index reads lag the table.</summary>
    private static async Task IndexConverges(IAmazonDynamoDB ddb, string name, string plate, List<string> want, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(budgetSeconds);
        while (true)
        {
            var got = await VinsFor(ddb, name, plate);
            if (got.SequenceEqual(want))
            {
                return;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"the index listed {Py.Repr(got)} for {Py.Repr(plate)}, never {Py.Repr(want)}, in {budgetSeconds:0.0}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
