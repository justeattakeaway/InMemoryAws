// Translated from behavioral/dynamodb/check_partiql_select_where_in_matches_binary_set_by_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.partiql-select-where-in-matches-binary-set-by-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class PartiqlSelectWhereInMatchesBinarySetByValue
{
    private const string Check = "partiql-select-where-in-matches-binary-set-by-value";

    /// <summary>
    /// A PartiQL SELECT `tokens IN [?, ?]` returns the item whose Binary Set equals a bound set in
    /// any member order, and not one holding a subset, a superset or a List of the same bytes.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.partiql-select-where-in-matches-binary-set-by-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqinbs-");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S), new AttributeDefinition("sk", ScalarAttributeType.S)],
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH), new KeySchemaElement("sk", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var stored = new (string Sk, AttributeValue Value)[]
        {
            ("two", BS([0x10], [0x20, 0x21])),
            ("one", BS([0x10])),
            ("three", BS([0x10], [0x20, 0x21], [0x30])),
            ("listed", L(B(new byte[] { 0x10 }), B(new byte[] { 0x20, 0x21 }))),
        };
        foreach (var (sk, value) in stored)
        {
            await ddb.PutItemAsync(table, Item(("pk", S("lot")), ("sk", S(sk)), ("tokens", value)));
        }

        var found = await Select(ddb, table, BS([0xee]), BS([0x20, 0x21], [0x10]));
        Ensure(found.SequenceEqual(["two"]), $"IN [unrelated, reordered pair] returned {Py.Repr(found)}, expected ['two']");

        found = await Select(ddb, table, BS([0x10]), BS([0x30], [0x10], [0x20, 0x21]));
        Ensure(
            found.SequenceEqual(["one", "three"]),
            $"IN [one-member set, three-member set] returned {Py.Repr(found)}, expected ['one', 'three']");

        found = await Select(ddb, table, BS([0x20, 0x21]), BS([0x10], [0x20, 0x21], [0x30], [0x40]));
        Ensure(found.Count == 0, $"IN [non-equal subset, non-equal superset] returned {Py.Repr(found)}, expected none");
    }

    /// <summary>Sort keys a PartiQL SELECT with `IN [?, ?]` on the set returns, over every page.</summary>
    private static async Task<List<string>> Select(IAmazonDynamoDB ddb, string table, AttributeValue first, AttributeValue second)
    {
        var request = new ExecuteStatementRequest
        {
            Statement = $"SELECT sk FROM \"{table}\" WHERE pk = ? AND tokens IN [?, ?]",
            Parameters = [S("lot"), first, second],
            ConsistentRead = true,
        };
        var found = new List<string>();
        while (true)
        {
            var page = await ddb.ExecuteStatementAsync(request);
            found.AddRange(page.Items.Select(item => item["sk"].S));
            if (string.IsNullOrEmpty(page.NextToken))
            {
                return Sorted(found);
            }

            request.NextToken = page.NextToken;
        }
    }
}
