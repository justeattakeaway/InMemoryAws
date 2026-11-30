// Translated from behavioral/dynamodb/check_vvd_cli_created_table_serves_put_and_get.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.vvd-cli-created-table-serves-put-and-get</summary>
[Category("AwsEvaluationSuite")]
public sealed class VvdCliCreatedTableServesPutAndGet
{
    private const string Check = "vvd-cli-created-table-serves-put-and-get";

    /// <summary>
    /// A table the CLI's shorthand syntax created serves PutItem and a consistent GetItem on its
    /// composite key: CreateTable's front end does not change what the service stores or returns.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.vvd-cli-created-table-serves-put-and-get")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var name = FidelityContext.UniqueName("sim2real-vvd-clit-");
        // `aws dynamodb create-table --table-name <name> --attribute-definitions AttributeName=PK,AttributeType=S
        // AttributeName=SK,AttributeType=S --key-schema AttributeName=PK,KeyType=HASH AttributeName=SK,KeyType=RANGE
        // --billing-mode PAY_PER_REQUEST --tags Key=sim2real,Value=<check> --output json` is this CreateTable;
        // its JSON output is the response.
        var output = await ddb.CreateTableAsync(new CreateTableRequest
        {
            TableName = name,
            AttributeDefinitions = [new("PK", ScalarAttributeType.S), new("SK", ScalarAttributeType.S)],
            KeySchema = [new("PK", KeyType.HASH), new("SK", KeyType.RANGE)],
            BillingMode = BillingMode.PAY_PER_REQUEST,
            Tags = [new Tag { Key = "sim2real", Value = Check }],
        });
        Ensure(output.TableDescription.TableName == name, $"the CLI answered {Py.Repr(output.TableDescription.TableName)}");
        ctx.OnCleanup(() => VvdTables.Drop(ddb, name));
        // `aws dynamodb wait table-exists --table-name <name>`: the table_exists waiter at its defaults.
        await ddb.WaitForTableExists(name);

        await ddb.PutItemAsync(new PutItemRequest { TableName = name, Item = Item(("PK", S("APP#1")), ("SK", S("META")), ("v", S("first"))) });
        var got = await ddb.ConsistentItem(name, Item(("PK", S("APP#1")), ("SK", S("META"))));
        Ensure(got?["v"].S == "first", $"a consistent read after a put on the CLI-built table returned {Py.Repr(got)}");
        var n = (await ddb.QueryAsync(new QueryRequest
        {
            TableName = name,
            ConsistentRead = true,
            KeyConditionExpression = "PK = :p",
            ExpressionAttributeValues = Item((":p", S("APP#1"))),
        })).Count;
        Ensure(n == 1, $"a query on the CLI-built table's partition key found {n} item(s)");

        await VvdTables.Drop(ddb, name);
        await ddb.WaitForTableNotExists(name, delaySeconds: 2, maxAttempts: 60);
        var gone = await TableInventory.Error(() => ddb.GetItemAsync(new GetItemRequest
        {
            TableName = name,
            Key = Item(("PK", S("APP#1")), ("SK", S("META"))),
            ConsistentRead = true,
        }));
        Ensure(gone == ("ResourceNotFoundException", "Requested resource not found"),
            $"a GetItem on the deleted CLI-built table raised {Py.Repr(gone)}");
        var putErr = await TableInventory.Error(() => ddb.PutItemAsync(new PutItemRequest
        {
            TableName = name,
            Item = Item(("PK", S("APP#1")), ("SK", S("META")), ("v", S("second"))),
        }));
        Ensure(putErr == ("ResourceNotFoundException", "Requested resource not found"),
            $"a PutItem on the deleted CLI-built table raised {Py.Repr(putErr)}");
    }
}
