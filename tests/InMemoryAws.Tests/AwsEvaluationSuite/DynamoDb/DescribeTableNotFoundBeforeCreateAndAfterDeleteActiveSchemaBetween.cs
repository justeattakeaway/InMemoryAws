// Translated from behavioral/dynamodb/check_describe_table_not_found_before_create_and_after_delete_active_schema_between.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.describe-table-not-found-before-create-and-after-delete-active-schema-between</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeTableNotFoundBeforeCreateAndAfterDeleteActiveSchemaBetween
{
    private const string Check = "describe-table-not-found-before-create-and-after-delete-active-schema-between";
    private const string NotFoundCode = "ResourceNotFoundException";
    private const string NotFoundPrefix = "Requested resource not found: Table: ";
    private const string NotFoundSuffix = " not found";
    private const string ItemNotFound = "Requested resource not found";

    private static readonly (string Name, string Type)[] Attrs = [("device", "S"), ("seq", "N")];
    private static readonly (string Name, string Type)[] Keys = [("device", "HASH"), ("seq", "RANGE")];

    /// <summary>
    /// DescribeTable refuses a table name before CreateTable and after DeleteTable completes; in
    /// between the table turns ACTIVE with the requested schema, by name and by ARN, and serves items.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_DescribeTable.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.describe-table-not-found-before-create-and-after-delete-active-schema-between")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-describe-life-");

        var before = await Refusal(() => ddb.DescribeTableAsync(name));
        AssertTableNotFound(before, name, "DescribeTable of a table never created");

        var created = (await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [.. Attrs.Select(a => new AttributeDefinition(a.Name, a.Type))],
            KeySchema = [.. Keys.Select(k => new KeySchemaElement(k.Name, k.Type))],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        })).TableDescription;
        ctx.OnCleanup(() => DropTable(ddb, name));
        Ensure(
            created.TableStatus == TableStatus.CREATING || created.TableStatus == TableStatus.ACTIVE,
            $"CreateTable answered TableStatus {Py.Repr(created.TableStatus?.Value)}");

        var table = await WaitActive(ddb, name, Math.Min(240.0, ctx.TimeLeftSeconds));
        Ensure(table.TableName == name, $"DescribeTable named {Py.Repr(table.TableName)}, not {Py.Repr(name)}");
        var keys = table.KeySchema.Select(k => (k.AttributeName, k.KeyType.Value)).ToList();
        Ensure(keys.SequenceEqual(Keys), $"KeySchema was {KeyRepr(keys)}, expected {KeyRepr(Keys)}");
        var gotAttrs = table.AttributeDefinitions.Select(a => (a.AttributeName, a.AttributeType.Value)).OrderBy(a => a.AttributeName, StringComparer.Ordinal).ToList();
        Ensure(gotAttrs.SequenceEqual(Attrs), $"AttributeDefinitions were {AttrRepr(gotAttrs)}, expected {AttrRepr(Attrs)}");
        Ensure(
            table.BillingModeSummary?.BillingMode == BillingMode.PAY_PER_REQUEST,
            $"BillingModeSummary was {Py.Repr(table.BillingModeSummary?.BillingMode?.Value)}");
        Ensure(table.TableId == created.TableId, "DescribeTable reported another TableId than CreateTable");
        Ensure(
            table.TableArn == $"arn:aws:dynamodb:{ctx.Region}:{ctx.Account}:table/{name}",
            $"TableArn {Py.Repr(table.TableArn)} is not this table's ARN");

        var byArn = (await ddb.DescribeTableAsync(table.TableArn)).Table;
        Ensure(
            byArn.TableName == name && byArn.TableId == table.TableId,
            $"DescribeTable by ARN described {Py.Repr(byArn.TableName)}, not the created table");

        var item = Item(("device", S("d-1")), ("seq", N("7")), ("reading", N("21.5")));
        await ddb.PutItemAsync(name, item);
        var read = await ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("device", S("d-1")), ("seq", N("7"))),
            ConsistentRead = true,
        });
        Ensure(Py.Equal(read.Item, item), $"the new table returned {Py.Repr(read.Item)}, expected {Py.Repr(item)}");

        await ddb.DeleteTableAsync(name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
        var after = await Refusal(() => ddb.DescribeTableAsync(name));
        AssertTableNotFound(after, name, "DescribeTable of the deleted table");
        var gone = await Refusal(() => ddb.PutItemAsync(name, item));
        Ensure(gone == (NotFoundCode, ItemNotFound), $"PutItem into the deleted table answered {Py.Repr(gone)}");
    }

    private static string KeyRepr(IEnumerable<(string Name, string Type)> keys) =>
        "[" + string.Join(", ", keys.Select(k => $"{{'AttributeName': {Py.Repr(k.Name)}, 'KeyType': {Py.Repr(k.Type)}}}")) + "]";

    private static string AttrRepr(IEnumerable<(string Name, string Type)> attrs) =>
        "[" + string.Join(", ", attrs.Select(a => $"{{'AttributeName': {Py.Repr(a.Name)}, 'AttributeType': {Py.Repr(a.Type)}}}")) + "]";

    /// <summary>(code, message) of the refusal the call raises; a call that succeeds fails the check.</summary>
    private static async Task<(string?, string)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"the call was expected to be refused but answered {Py.Repr(answer)}");
        }

        return (error.Code, error.Message ?? string.Empty);
    }

    /// <summary>A missing table answers ResourceNotFoundException whose fixed message frames that table's name.</summary>
    private static void AssertTableNotFound((string? Code, string Message) got, string name, string what)
    {
        var (code, message) = got;
        Ensure(code == NotFoundCode, $"{what} answered code {Py.Repr(code)}, expected {Py.Repr(NotFoundCode)}");
        Ensure(
            message.StartsWith(NotFoundPrefix, StringComparison.Ordinal) && message.EndsWith(NotFoundSuffix, StringComparison.Ordinal),
            $"{what} answered message {Py.Repr(message)}, expected {Py.Repr(NotFoundPrefix)} + table name + {Py.Repr(NotFoundSuffix)}");
        var named = message[NotFoundPrefix.Length..^NotFoundSuffix.Length];
        Ensure(named == name, $"{what} named a table of {named.Length} characters, not the requested one");
    }

    /// <summary>Delete the table once it leaves CREATING or UPDATING, then wait until it is gone.</summary>
    private static async Task DropTable(IAmazonDynamoDB ddb, string name, double budgetSeconds = 240.0)
    {
        var clock = FidelityTime.StartNew();
        string? status;
        while (true)
        {
            try
            {
                status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            }
            catch (ResourceNotFoundException)
            {
                return;
            }

            if (status is "ACTIVE" or "DELETING")
            {
                break;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"table {Py.Repr(name)} stayed {status} for {budgetSeconds}s; not deleted");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }

        if (status == "ACTIVE")
        {
            try
            {
                await ddb.DeleteTableAsync(name);
            }
            catch (ResourceNotFoundException)
            {
            }
        }

        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);
    }

    /// <summary>Poll DescribeTable until the new table is ACTIVE; a not-yet-visible table is waited on.</summary>
    private static async Task<TableDescription> WaitActive(IAmazonDynamoDB ddb, string name, double budgetSeconds)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            try
            {
                var table = (await ddb.DescribeTableAsync(name)).Table;
                if (table.TableStatus == TableStatus.ACTIVE)
                {
                    return table;
                }
            }
            catch (ResourceNotFoundException)
            {
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"table {Py.Repr(name)} was not ACTIVE within {budgetSeconds}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1.0));
        }
    }
}
