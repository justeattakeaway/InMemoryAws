// Translated from behavioral/dynamodb/check_create_table_lsi_key_type_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-lsi-key-type-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableLsiKeyTypeOutsideEnumRejected
{
    private const string Check = "create-table-lsi-key-type-outside-enum-rejected";

    /// <summary>
    /// CreateTable refuses a local secondary index whose sort key carries KeyType SORT and creates
    /// nothing; with KeyType RANGE the index is built and a Query on it orders items by that key.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-lsi-key-type-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-lsienum-");

        Task<CreateTableResponse> Create(string indexKeyType) => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new("owner", ScalarAttributeType.S),
                new("seq", ScalarAttributeType.N),
                new("rank", ScalarAttributeType.N),
            ],
            KeySchema = [new("owner", KeyType.HASH), new("seq", KeyType.RANGE)],
            LocalSecondaryIndexes =
            [
                new LocalSecondaryIndex
                {
                    IndexName = "by-rank",
                    KeySchema = [new("owner", KeyType.HASH), new("rank", indexKeyType)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

        var got = await DynamoDbTableChecks.RefusalOf(() => Create("SORT"),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'SORT' at "
            + "'localSecondaryIndexes.1.member.keySchema.2.member.keyType' failed to satisfy "
            + "constraint: Member must satisfy enum value set: [HASH, RANGE]"),
            $"an LSI sort key typed SORT was answered with {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(table);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(table), $"after the refused create, DescribeTable answered {Py.Repr(absent)}");

        await Create("RANGE");
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        var desc = await ddb.AwaitTableActive(table);
        var lsis = (desc.LocalSecondaryIndexes ?? [])
            .ToDictionary(i => i.IndexName, i => (object?)DynamoDbTableChecks.KeySchemaDicts(i.KeySchema), StringComparer.Ordinal);
        var wantLsis = new Dictionary<string, object?>
        {
            ["by-rank"] = DynamoDbTableChecks.KeySchemaDicts([new("owner", KeyType.HASH), new("rank", KeyType.RANGE)]),
        };
        Ensure(Py.Equal(lsis, wantLsis), $"the accepted table reads back local indexes {Py.Repr(lsis)}");

        // seq order and rank order disagree, so the index order is visible.
        foreach (var (seq, rank) in new[] { (1, 30), (2, 10), (3, 20) })
        {
            await ddb.PutItemAsync(new PutItemRequest
            {
                TableName = table,
                Item = Item(("owner", S("o-1")), ("seq", N($"{seq}")), ("rank", N($"{rank}"))),
            });
        }

        var page = await ddb.QueryAsync(new QueryRequest
        {
            TableName = table,
            IndexName = "by-rank",
            ConsistentRead = true,
            KeyConditionExpression = "#o = :o",
            ExpressionAttributeNames = Names(("#o", "owner")),
            ExpressionAttributeValues = Item((":o", S("o-1"))),
        });
        var order = page.Items.Select(i => (i["rank"].N, i["seq"].N)).ToList();
        Ensure(order.SequenceEqual([("10", "2"), ("20", "3"), ("30", "1")]),
            $"a Query on the index returned (rank, seq) pairs {Py.Repr(order)}, expected ascending rank");
    }
}
