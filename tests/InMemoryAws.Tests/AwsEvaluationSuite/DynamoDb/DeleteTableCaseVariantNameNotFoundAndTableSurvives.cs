// Translated from behavioral/dynamodb/check_delete_table_case_variant_name_not_found_and_table_survives.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.delete-table-case-variant-name-not-found-and-table-survives</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteTableCaseVariantNameNotFoundAndTableSurvives
{
    private const string Check = "delete-table-case-variant-name-not-found-and-table-survives";

    /// <summary>
    /// DeleteTable matches the name case-sensitively: a name differing only in case is not found,
    /// and the real table stays ACTIVE with its item until DeleteTable names it exactly.
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/HowItWorks.NamingRulesDataTypes.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.delete-table-case-variant-name-not-found-and-table-survives")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var @base = FidelityContext.UniqueName("sim2real-del-case-");
        var (real, variant) = ($"{@base}-ledger", $"{@base}-LEDGER");
        await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = real,
            KeySchema = [new KeySchemaElement("pk", KeyType.HASH)],
            AttributeDefinitions = [new AttributeDefinition("pk", ScalarAttributeType.S)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(async () =>
        {
            try
            {
                await DeleteAndWait(ddb, real);
            }
            catch (ResourceNotFoundException)
            {
            }
        });
        var created = await Status(ddb, real, "ACTIVE");
        var item = Item(("pk", S("entry")), ("amount", N("42")));
        await ddb.PutItemAsync(real, item);

        var got = await NotFound(() => ddb.DeleteTableAsync(variant), variant);
        var want = ("ResourceNotFoundException", "Requested resource not found: Table: <table> not found");
        Ensure(got == want, $"DeleteTable on the case variant gave {Py.Repr(got)}, expected {Py.Repr(want)}");

        var survivor = await Status(ddb, real, "ACTIVE");
        Ensure(survivor.TableId == created.TableId, "the real table's TableId changed after the case-variant DeleteTable");
        var kept = (await ddb.GetItemAsync(new GetItemRequest { TableName = real, Key = Item(("pk", S("entry"))), ConsistentRead = true })).Item;
        Ensure(Py.Equal(kept, item), $"the real table's item reads {Py.Repr(kept)} after the case-variant delete, expected {Py.Repr(item)}");

        // The exact name deletes the table.
        var deleted = (await ddb.DeleteTableAsync(real)).TableDescription;
        Ensure(deleted.TableName == real, $"DeleteTable described {Py.Repr(deleted.TableName)}, expected the real name");
        await Gone(ddb, real);
        var after = await NotFound(() => ddb.DescribeTableAsync(real), real);
        var wantAfter = ("ResourceNotFoundException", "Requested resource not found: Table: <table> not found");
        Ensure(after == wantAfter, $"DescribeTable after the exact-name delete gave {Py.Repr(after)}");
    }

    private static async Task DeleteAndWait(IAmazonDynamoDB ddb, string name)
    {
        await ddb.DeleteTableAsync(name);
        await Gone(ddb, name);
    }

    private static Task Gone(IAmazonDynamoDB ddb, string name) => ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 90);

    /// <summary>(code, message) of the error <paramref name="call"/> raises, <paramref name="name"/> in the message read as &lt;table&gt;.</summary>
    private static async Task<(string?, string?)> NotFound<T>(Func<Task<T>> call, string name)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            throw Fail($"expected the call to be refused, but it succeeded: {Py.Repr(result)}");
        }

        return (error.Code, (error.Message ?? string.Empty).Replace(name, "<table>", StringComparison.Ordinal));
    }

    private static async Task<TableDescription> Status(IAmazonDynamoDB ddb, string name, string want, double budgetSeconds = 120.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var table = (await ddb.DescribeTableAsync(name)).Table;
            if (table.TableStatus?.Value == want)
            {
                return table;
            }

            if (clock.Elapsed.TotalSeconds > budgetSeconds)
            {
                throw Fail($"table never reached {want}; last status {Py.Repr(table.TableStatus?.Value)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
