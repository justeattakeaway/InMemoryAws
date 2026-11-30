// Translated from behavioral/dynamodb/check_create_table_gsi_include_over_twenty_non_key_attributes_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-gsi-include-over-twenty-non-key-attributes-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableGsiIncludeOverTwentyNonKeyAttributesRejected
{
    private const string Check = "create-table-gsi-include-over-twenty-non-key-attributes-rejected";

    private static readonly List<string> Projected = [.. Enumerable.Range(0, 20).Select(i => $"p{i:00}")];

    private static Task<CreateTableResponse> Create(IAmazonDynamoDB ddb, string name, List<string> nonKey) =>
        ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new("pk", ScalarAttributeType.S), new("gk", ScalarAttributeType.S)],
            KeySchema = [new("pk", KeyType.HASH)],
            GlobalSecondaryIndexes =
            [
                new GlobalSecondaryIndex
                {
                    IndexName = "by-gk",
                    KeySchema = [new("gk", KeyType.HASH)],
                    Projection = new Projection { ProjectionType = ProjectionType.INCLUDE, NonKeyAttributes = nonKey },
                },
            ],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

    private static async Task<TableDescription> Active(IAmazonDynamoDB ddb, string name)
    {
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(600);
        while (true)
        {
            var desc = (await ddb.DescribeTableAsync(name)).Table;
            List<string?> states = [desc.TableStatus?.Value, .. (desc.GlobalSecondaryIndexes ?? []).Select(g => g.IndexStatus?.Value)];
            if (states.All(s => s == "ACTIVE"))
            {
                return desc;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail($"table and index still {Py.Repr(states)} after 600 s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>
    /// A GSI INCLUDE projection of 20 non-key attributes is created and its index serves exactly
    /// those attributes; a list of 21 refuses CreateTable and leaves no table behind.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-gsi-include-over-twenty-non-key-attributes-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var good = FidelityContext.UniqueName("sim2real-ddb-inc20-");
        await Create(ddb, good, Projected);
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, good, waitMaxAttempts: 150));
        var desc = await Active(ddb, good);
        var proj = desc.GlobalSecondaryIndexes[0].Projection;
        Ensure(proj.ProjectionType?.Value == "INCLUDE" && DynamoDbItemChecks.Sorted(proj.NonKeyAttributes).SequenceEqual(Projected),
            $"the index projection reads back as {Py.Repr(DynamoDbTableChecks.ProjectionDict(proj))}");

        var item = Item(("pk", S("row")), ("gk", S("g")), ("extra", S("not projected")));
        foreach (var n in Projected)
        {
            item[n] = S($"value-{n}");
        }

        await ddb.PutItemAsync(new PutItemRequest { TableName = good, Item = item });
        var deadline = FidelityTime.UtcNow + TimeSpan.FromSeconds(60);
        List<Dictionary<string, AttributeValue>> rows;
        while (true)
        {
            rows = (await ddb.QueryAsync(new QueryRequest
            {
                TableName = good,
                IndexName = "by-gk",
                KeyConditionExpression = "gk = :g",
                ExpressionAttributeValues = Item((":g", S("g"))),
            })).Items ?? [];
            if (rows.Count > 0)
            {
                break;
            }

            if (FidelityTime.UtcNow > deadline)
            {
                throw Fail("the item never appeared in the index within 60 s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(rows.Count == 1, $"the index returned {rows.Count} items for one write");
        var served = DynamoDbItemChecks.Sorted(rows[0].Keys);
        Ensure(served.SequenceEqual(DynamoDbItemChecks.Sorted(["pk", "gk", .. Projected])),
            $"the index served attributes {Py.Repr(served)}; expected the keys and the 20 projected ones");

        var bad = FidelityContext.UniqueName("sim2real-ddb-inc21-");
        List<string> over = [.. Projected, "p20"];
        var (accepted, error) = await FidelityContext.Capture(() => Create(ddb, bad, over));
        if (error is null)
        {
            ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, bad, waitMaxAttempts: 150));
            throw Fail($"CreateTable with 21 non-key attributes was accepted: {Py.Repr(accepted!.TableDescription.TableStatus)}");
        }

        var got = error.CodeAndMessage();
        (string?, string?) want = (
            "ValidationException",
            $"1 validation error detected: Value '[{string.Join(", ", over)}]' at "
            + "'globalSecondaryIndexes.1.member.projection.nonKeyAttributes' failed to satisfy constraint: "
            + "Member must have length less than or equal to 20");
        Ensure(got == want, $"21 non-key attributes gave {Py.Repr(got)}, expected {Py.Repr(want)}");
        var missing = await ddb.DescribeTableRefusal(bad);
        Ensure(missing == DynamoDbTableChecks.TableNotFound(bad), $"the refused table is visible: {Py.Repr(missing)}");
    }
}
