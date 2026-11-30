// Translated from behavioral/dynamodb/check_binary_sort_key_begins_with_selects_by_byte_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.binary-sort-key-begins-with-selects-by-byte-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class BinarySortKeyBeginsWithSelectsByBytePrefix
{
    private const string Check = "binary-sort-key-begins-with-selects-by-byte-prefix";

    /// <summary>Every sort key in the BLOB partition, in unsigned-byte ascending order.</summary>
    private static readonly byte[][] Keys =
    [
        [0x01], [0x01, 0x02], [0x01, 0x02, 0x00], [0x01, 0x02, 0xff], [0x01, 0x03], [0x7f, 0x02],
        [0x81, 0x02], [0xff], [0xff, 0x00],
    ];

    /// <summary>
    /// begins_with on a Binary sort key matches by raw byte prefix, in unsigned byte order, within one partition.
    ///
    /// A match on the base64 text instead of the bytes misses every longer key under a padded prefix.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Query.KeyConditionExpressions.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.binary-sort-key-begins-with-selects-by-byte-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-binpfx-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new AttributeDefinition("PK", ScalarAttributeType.S), new AttributeDefinition("SK", ScalarAttributeType.B)],
            KeySchema = [new KeySchemaElement("PK", KeyType.HASH), new KeySchemaElement("SK", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, name));
        await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 60);
        foreach (var sk in Keys.Reverse())
        {
            await ddb.PutItemAsync(name, Item(("PK", S("BLOB")), ("SK", B(sk)), ("v", S(Hex(sk)))));
        }

        await ddb.PutItemAsync(name, Item(("PK", S("OTHER")), ("SK", B([0x01, 0x02])), ("v", S("other"))));

        async Task<List<byte[]>> Q(byte[] prefix, bool? scanIndexForward = null)
        {
            var resp = await ddb.QueryAsync(new QueryRequest
            {
                TableName = name,
                ConsistentRead = true,
                KeyConditionExpression = "PK = :p AND begins_with(SK, :s)",
                ExpressionAttributeValues = Item((":p", S("BLOB")), (":s", B(prefix))),
                ScanIndexForward = scanIndexForward,
            });
            Ensure(resp.Count == resp.Items.Count, $"Count {resp.Count} disagrees with {resp.Items.Count} returned items");
            return [.. resp.Items.Select(i => Bytes(i["SK"].B))];
        }

        static List<string> Hexes(IEnumerable<byte[]> keys) => [.. keys.Select(Hex)];

        var want = Keys.Where(k => k.AsSpan().StartsWith((byte[])[0x01, 0x02])).ToList();
        var got = await Q([0x01, 0x02]);
        Ensure(
            Hexes(got).SequenceEqual(Hexes(want)),
            $"begins_with(SK, 0x0102) returned {Py.Repr(Hexes(got))}, expected {Py.Repr(Hexes(want))}: every key " +
            "whose bytes start 01 02, ascending by unsigned byte, and none from the OTHER partition");
        var back = await Q([0x01, 0x02], scanIndexForward: false);
        var reversed = Enumerable.Reverse(want).ToList();
        Ensure(
            Hexes(back).SequenceEqual(Hexes(reversed)),
            $"ScanIndexForward=False returned {Py.Repr(Hexes(back))}, expected {Py.Repr(Hexes(reversed))}");
        var high = await Q([0xff]);
        Ensure(
            Hexes(high).SequenceEqual(["ff", "ff00"]),
            $"begins_with(SK, 0xff) returned {Py.Repr(Hexes(high))}, expected ['ff', 'ff00']: a high byte " +
            "is matched as unsigned and 0x81 02 does not start with it");
        var longer = await Q([0x01, 0x02, 0x00, 0x00]);
        Ensure(
            longer.Count == 0,
            $"begins_with on a prefix longer than every stored key returned {Py.Repr(Hexes(longer))}, expected no items");
        var item = (await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("PK", S("BLOB")), ("SK", B([0x01, 0x02, 0xff]))),
            ConsistentRead = true,
        })).Item;
        Ensure(Py.Equal(item["v"], S("0102ff")), $"GetItem on SK 0x0102ff read back {Py.Repr(item["v"])}");
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
}
