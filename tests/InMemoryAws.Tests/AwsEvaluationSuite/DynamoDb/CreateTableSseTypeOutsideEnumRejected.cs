// Translated from behavioral/dynamodb/check_create_table_sse_type_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-sse-type-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableSseTypeOutsideEnumRejected
{
    private const string Check = "create-table-sse-type-outside-enum-rejected";

    private static CreateTableRequest Spec(string name, SSESpecification sse) => new()
    {
        TableName = name,
        SSESpecification = sse,
        Tags = [new Tag { Key = "sim2real", Value = Check }],
        AttributeDefinitions = [new("pk", ScalarAttributeType.S)],
        KeySchema = [new("pk", KeyType.HASH)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
    };

    /// <summary>
    /// CreateTable refuses an SSEType outside its enum (the lower-case 'kms' included) and makes
    /// no table, while the same request without SSEType makes a table that stores and serves items.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-sse-type-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var accepted = FidelityContext.UniqueName("sim2real-sse-ok-");
        await ddb.CreateTableAsync(Spec(accepted, new SSESpecification { Enabled = false }));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, accepted, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(accepted, delaySeconds: 2, maxAttempts: 60);
        await ddb.PutItemAsync(new PutItemRequest { TableName = accepted, Item = Item(("pk", S("probe")), ("body", S("stored"))) });
        var read = await ddb.ConsistentItem(accepted, Item(("pk", S("probe"))));
        Ensure(Py.Equal(read, Item(("pk", S("probe")), ("body", S("stored")))),
            $"the control table served {Py.Repr(read)} for the item just written");

        var refused = FidelityContext.UniqueName("sim2real-sse-bad-");
        // Registered first: a target that wrongly accepts the request has made a table to remove.
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, refused, waitMaxAttempts: 90));
        // Sent as JSON: the .NET SDK would send "kms" as its constant KMS.
        var got = await ctx.RawRefusal("CreateTable", new Dictionary<string, object>
        {
            ["TableName"] = refused,
            ["SSESpecification"] = new Dictionary<string, object> { ["Enabled"] = false, ["SSEType"] = "kms" },
            ["Tags"] = new[] { new Dictionary<string, string> { ["Key"] = "sim2real", ["Value"] = Check } },
            ["AttributeDefinitions"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "pk", ["AttributeType"] = "S" } },
            ["KeySchema"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "pk", ["KeyType"] = "HASH" } },
            ["BillingMode"] = "PAY_PER_REQUEST",
        }, answer => $"the call was accepted, answering {answer}");
        (string?, string?) want = (
            "ValidationException",
            "1 validation error detected: Value 'kms' at 'sSESpecification.sSEType' failed to "
            + "satisfy constraint: Member must satisfy enum value set: [AES256, KMS]");
        Ensure(got == want, $"CreateTable with SSEType 'kms' answered {Py.Repr(got)}, expected {Py.Repr(want)}");
        var missing = await ddb.DescribeTableRefusal(refused);
        Ensure(missing == DynamoDbTableChecks.TableNotFound(refused), $"the refused table should not exist; DescribeTable answered {Py.Repr(missing)}");
        var status = (await ddb.DescribeTableAsync(accepted)).Table.TableStatus?.Value;
        Ensure(status == "ACTIVE", $"the control table is {Py.Repr(status)} after the refusal, not ACTIVE");
    }
}
