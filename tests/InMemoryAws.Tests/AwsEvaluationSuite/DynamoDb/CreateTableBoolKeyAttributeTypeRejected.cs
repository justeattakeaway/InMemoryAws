// Translated from behavioral/dynamodb/check_create_table_bool_key_attribute_type_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-bool-key-attribute-type-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableBoolKeyAttributeTypeRejected
{
    private const string Check = "create-table-bool-key-attribute-type-rejected";

    private static CreateTableRequest Spec(string name, string sortType) => new()
    {
        TableName = name,
        AttributeDefinitions = [new("part", ScalarAttributeType.S), new("blob", sortType)],
        KeySchema = [new("part", KeyType.HASH), new("blob", KeyType.RANGE)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        Tags = [new Tag { Key = "sim2real", Value = Check }],
    };

    /// <summary>
    /// Key attributes are typed only S, N or B: BOOL, an item type, is refused for a sort key and no
    /// table appears; declared B, the sort key orders a partition by unsigned byte comparison.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-bool-key-attribute-type-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-keytype-");
        // Net for a create that should be refused: a target that accepts it leaves a table behind.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 25));
        var got = await DynamoDbTableChecks.RefusalOf(() => ddb.CreateTableAsync(Spec(name, "BOOL")),
            answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'BOOL' at 'attributeDefinitions.2.member.attributeType' "
            + "failed to satisfy constraint: Member must satisfy enum value set: [B, N, S]"),
            $"a BOOL sort key definition answered {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(name);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(name), $"after the refused create, DescribeTable answered {Py.Repr(absent)}");

        await ddb.CreateTableAsync(Spec(name, "B"));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, name, waitMaxAttempts: 25));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        var described = (await ddb.DescribeTableAsync(name)).Table.AttributeDefinitions
            .ToDictionary(d => d.AttributeName, d => (object?)d.AttributeType.Value, StringComparer.Ordinal);
        Ensure(Py.Equal(described, new Dictionary<string, object?> { ["part"] = "S", ["blob"] = "B" }),
            $"attribute definitions read back {Py.Repr(described)}");

        // Written out of order; 0x80 sorts after 0x7f only when bytes compare unsigned.
        byte[][] written = [[0x80, 0x00], [0x01], [0x7f, 0xff], [0x80]];
        foreach (var value in written)
        {
            await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = Item(("part", S("p")), ("blob", B(value))) });
        }

        var order = new List<byte[]>();
        var request = new QueryRequest
        {
            TableName = name,
            KeyConditionExpression = "part = :p",
            ExpressionAttributeValues = Item((":p", S("p"))),
            ConsistentRead = true,
        };
        while (true)
        {
            var page = await ddb.QueryAsync(request);
            order.AddRange(page.Items.Select(item => Bytes(item["blob"].B)));
            if (page.LastEvaluatedKey is not { Count: > 0 })
            {
                break;
            }

            request.ExclusiveStartKey = page.LastEvaluatedKey;
        }

        var sorted = DynamoDbItemChecks.SortedBytes(written);
        Ensure(order.Count == sorted.Count && order.Zip(sorted).All(p => p.First.AsSpan().SequenceEqual(p.Second)),
            $"Query returned sort keys {Py.Repr(order.Select(Convert.ToHexStringLower))}, "
            + $"expected unsigned byte order {Py.Repr(sorted.Select(Convert.ToHexStringLower))}");
    }
}
