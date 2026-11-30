// Translated from behavioral/dynamodb/check_create_table_duplicate_by_arn_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.create-table-duplicate-by-arn-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTableDuplicateByArnRejected
{
    private const string Check = "create-table-duplicate-by-arn-rejected";

    private static CreateTableRequest Simple(string name, bool tagged = false) => new()
    {
        TableName = name,
        KeySchema = [new("acct", KeyType.HASH)],
        AttributeDefinitions = [new("acct", ScalarAttributeType.S)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
        Tags = tagged ? [new Tag { Key = "sim2real", Value = Check }] : null,
    };

    private static CreateTableRequest Composite(string name) => new()
    {
        TableName = name,
        KeySchema = [new("region", KeyType.HASH), new("seq", KeyType.RANGE)],
        AttributeDefinitions = [new("region", ScalarAttributeType.S), new("seq", ScalarAttributeType.N)],
        BillingMode = BillingMode.PAY_PER_REQUEST,
    };

    private static Task<(string? Code, string? Message)> CodeAndMessage(Func<Task<CreateTableResponse>> fn) =>
        DynamoDbTableChecks.RefusalOf(fn, made => $"the duplicate CreateTable was accepted: {made}");

    /// <summary>
    /// CreateTable given the ARN of a fresh name creates that table, and given the ARN of an existing
    /// table is refused as in use, whatever key schema it asks for, leaving the table and its item intact.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.create-table-duplicate-by-arn-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var first = FidelityContext.UniqueName("sim2real-ddbca-");
        await ddb.CreateTableAsync(Simple(first, tagged: true));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, first, waitMaxAttempts: 90));
        await ddb.WaitForTableExists(first, delaySeconds: 2, maxAttempts: 90);
        var before = (await ddb.DescribeTableAsync(first)).Table;
        var arn = before.TableArn;
        var item = Item(("acct", S("AnyCompany")), ("tier", S("gold")));
        await ddb.PutItemAsync(new PutItemRequest { TableName = first, Item = item });

        var second = FidelityContext.UniqueName("sim2real-ddbca-");
        var secondArn = $"{arn[..arn.LastIndexOf('/')]}/{second}";
        var made = await ddb.CreateTableAsync(Simple(secondArn, tagged: true));
        ctx.OnCleanup(DynamoDbItemChecks.DropTable(ddb, second, waitMaxAttempts: 90));
        Ensure(made.TableDescription.TableName == second,
            $"CreateTable by ARN named the table {Py.Repr(made.TableDescription.TableName)}, not {Py.Repr(second)}");
        await ddb.WaitForTableExists(second, delaySeconds: 2, maxAttempts: 90);
        Ensure((await ddb.DescribeTableAsync(second)).Table.TableArn == secondArn,
            "the table created by ARN does not report the ARN it was created with");

        (string?, string?) inUse = ("ResourceInUseException", $"Table already exists: {first}");
        var same = await CodeAndMessage(() => ddb.CreateTableAsync(Simple(arn)));
        Ensure(same == inUse, $"duplicate CreateTable by ARN gave {Py.Repr(same)}, wanted {Py.Repr(inUse)}");
        var other = await CodeAndMessage(() => ddb.CreateTableAsync(Composite(arn)));
        Ensure(other == inUse, $"duplicate CreateTable by ARN with a new key schema gave {Py.Repr(other)}");

        var after = (await ddb.DescribeTableAsync(first)).Table;
        Ensure(after.TableId == before.TableId, "the refused creates replaced the existing table");
        var afterSchema = DynamoDbTableChecks.KeySchemaDicts(after.KeySchema);
        Ensure(Py.Equal(afterSchema, DynamoDbTableChecks.KeySchemaDicts(Simple(first).KeySchema)),
            $"key schema changed to {Py.Repr(afterSchema)}");
        var kept = await ddb.ConsistentItem(first, Item(("acct", item["acct"])));
        Ensure(Py.Equal(kept, item), $"the existing table's item reads {Py.Repr(kept)} after the refused creates");
    }
}
