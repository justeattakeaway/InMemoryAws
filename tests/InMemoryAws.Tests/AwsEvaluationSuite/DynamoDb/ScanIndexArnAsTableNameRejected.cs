// Translated from behavioral/dynamodb/check_scan_index_arn_as_table_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.scan-index-arn-as-table-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ScanIndexArnAsTableNameRejected
{
    private const string Check = "scan-index-arn-as-table-name-rejected";

    // (sku, colour); rows without a colour stay out of the sparse colour index.
    private static readonly (string Sku, string? Colour)[] Stock =
    [
        ("sku-a", "red"),
        ("sku-b", null),
        ("sku-c", "blue"),
        ("sku-d", null),
    ];

    /// <summary>
    /// Scan takes a table ARN in TableName and the index in IndexName, reading the sparse index;
    /// an index ARN in TableName is refused by validation and reads nothing.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.scan-index-arn-as-table-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-idxarn-");
        const string Index = "by-colour";
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions =
            [
                new AttributeDefinition("sku", ScalarAttributeType.S),
                new AttributeDefinition("colour", ScalarAttributeType.S),
            ],
            KeySchema = [new KeySchemaElement("sku", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = Index,
                    KeySchema = [new KeySchemaElement("colour", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.ALL },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 90);

        var described = (await ddb.DescribeTableAsync(table)).Table;
        var tableArn = described.TableArn;
        var indexArn = described.GlobalSecondaryIndexes[0].IndexArn;
        Ensure(
            indexArn == $"{tableArn}/index/{Index}",
            $"the index ARN has shape {Py.Repr(indexArn.Split(':')[^1])}, expected table/<name>/index/{Index}");
        foreach (var (sku, colour) in Stock)
        {
            var row = Item(("sku", S(sku)));
            if (colour is not null)
            {
                row["colour"] = S(colour);
            }

            await ddb.PutItemAsync(table, row);
        }

        // The index fills asynchronously; poll until both coloured rows are visible through the ARN.
        List<string> want = ["sku-a", "sku-c"];
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(Math.Min(120.0, Math.Max(10.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            var seen = await Skus(ddb, () => new ScanRequest { TableName = tableArn, IndexName = Index });
            if (seen.SequenceEqual(want))
            {
                break;
            }

            Ensure(
                FidelityTime.UtcNow < deadline,
                $"a Scan naming the table ARN and the index returned {Py.Repr(seen)}, expected {Py.Repr(want)}");
            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        const string Head = "1 validation error detected: Value '";
        const string Tail =
            "' at 'tableName' failed to satisfy constraint: Valid ARN format is " +
            "'arn:<awsPartition>:<vendor>:<region>:<subscriber>:resourceType/resourceName', where " +
            "Resource name must have length less than or equal to 255, Resource name must have " +
            "length greater than or equal to 3, Resource name must satisfy regular expression " +
            "pattern: [a-zA-Z0-9_.-]+";
        foreach (var (label, request) in new (string, Func<ScanRequest>)[]
        {
            ("the index ARN", () => new ScanRequest { TableName = indexArn }),
            ("the index ARN and the index", () => new ScanRequest { TableName = indexArn, IndexName = Index }),
        })
        {
            var (code, message) = (await Refusal(
                () => ddb.ScanAsync(request()),
                result => $"the call was expected to be refused but returned {result}")).CodeAndMessage();
            message ??= "";
            Ensure(code == "ValidationException", $"a Scan naming {label} gave {Py.Repr(code)}");
            Ensure(
                message.StartsWith(Head, StringComparison.Ordinal) && message.EndsWith(Tail, StringComparison.Ordinal),
                $"a Scan naming {label} gave the message {Py.Repr(message)}");
        }

        var every = await Skus(ddb, () => new ScanRequest { TableName = tableArn, ConsistentRead = true });
        Ensure(
            every.SequenceEqual(["sku-a", "sku-b", "sku-c", "sku-d"]),
            $"a Scan of the base table by its ARN returned {Py.Repr(every)}, expected all four rows");
    }

    /// <summary>Every sku a Scan with the request's arguments returns, across pages.</summary>
    private static async Task<List<string>> Skus(IAmazonDynamoDB ddb, Func<ScanRequest> scanArgs)
    {
        var found = new List<string>();
        Dictionary<string, AttributeValue>? start = null;
        while (true)
        {
            var request = scanArgs();
            if (start is { Count: > 0 })
            {
                request.ExclusiveStartKey = start;
            }

            var page = await ddb.ScanAsync(request);
            found.AddRange((page.Items ?? []).Select(row => row["sku"].S));
            start = page.LastEvaluatedKey;
            if (start is not { Count: > 0 })
            {
                return Sorted(found);
            }
        }
    }
}
