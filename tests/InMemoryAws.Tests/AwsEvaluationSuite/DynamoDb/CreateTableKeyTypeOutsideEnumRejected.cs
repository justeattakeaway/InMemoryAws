// Translated from behavioral/dynamodb/check_create_table_key_type_outside_enum_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-key-type-outside-enum-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableKeyTypeOutsideEnumRejected
{
    private const string Check = "create-table-key-type-outside-enum-rejected";

    /// <summary>
    /// CreateTable refuses a KeySchema KeyType that is the lowercase spelling of HASH and creates
    /// nothing, while the same request with KeyType HASH yields a table keyed on that attribute.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-key-type-outside-enum-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-ktenum-");

        Task<CreateTableResponse> Create(string keyType) => ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = table,
            AttributeDefinitions = [new("acct", ScalarAttributeType.S)],
            KeySchema = [new("acct", keyType)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });

        // Sent as JSON: the .NET SDK would send "hash" as its constant HASH.
        var got = await ctx.RawRefusal("CreateTable", new Dictionary<string, object>
        {
            ["TableName"] = table,
            ["AttributeDefinitions"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "acct", ["AttributeType"] = "S" } },
            ["KeySchema"] = new[] { new Dictionary<string, string> { ["AttributeName"] = "acct", ["KeyType"] = "hash" } },
            ["BillingMode"] = "PAY_PER_REQUEST",
            ["Tags"] = new[] { new Dictionary<string, string> { ["Key"] = "sim2real", ["Value"] = Check } },
        }, answer => $"the call was expected to be refused but returned {answer}");
        Ensure(got == (
            "ValidationException",
            "1 validation error detected: Value 'hash' at 'keySchema.1.member.keyType' failed to "
            + "satisfy constraint: Member must satisfy enum value set: [HASH, RANGE]"),
            $"a lowercase KeyType was answered with {Py.Repr(got)}");
        var absent = await ddb.DescribeTableRefusal(table);
        Ensure(absent == DynamoDbTableChecks.TableNotFound(table), $"after the refused create, DescribeTable answered {Py.Repr(absent)}");

        await Create("HASH");
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, table, waitMaxAttempts: 90));
        var desc = await ddb.AwaitTableActive(table);
        var keySchema = DynamoDbTableChecks.KeySchemaDicts(desc.KeySchema);
        Ensure(Py.Equal(keySchema, DynamoDbTableChecks.KeySchemaDicts([new("acct", KeyType.HASH)])),
            $"the accepted table reads back KeySchema {Py.Repr(keySchema)}");
        await ddb.PutItemAsync(new PutItemRequest { TableName = table, Item = Item(("acct", S("a-1")), ("note", S("kept"))) });
        var item = await ddb.ConsistentItem(table, Item(("acct", S("a-1"))));
        Ensure(Py.Equal(item, Item(("acct", S("a-1")), ("note", S("kept")))),
            $"an item written to the accepted table reads back as {Py.Repr(item)}");
    }
}
