// Translated from behavioral/dynamodb/check_execute_statement_next_token_resent_with_other_parameters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-next-token-resent-with-other-parameters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementNextTokenResentWithOtherParametersRejected
{
    private const string Check = "execute-statement-next-token-resent-with-other-parameters-rejected";

    /// <summary>
    /// A PartiQL NextToken resumes only the request that issued it: resent with other Parameters it
    /// is refused with ValidationException, while its own parameters resume a strongly consistent
    /// read that holds the writes made between pages.
    ///
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_ExecuteStatement.html
    /// Reference: https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.select.html
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-statement-next-token-resent-with-other-parameters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-qltoken-");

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

        foreach (var (owner, sortKey) in new[]
        {
            ("harbor", "k1"), ("harbor", "k3"), ("harbor", "k5"),
            ("meadow", "k1"), ("meadow", "k2"),
        })
        {
            await ddb.PutItemAsync(table, Item(("pk", S(owner)), ("sk", S(sortKey))));
        }

        var statement = $"SELECT pk, sk FROM \"{table}\" WHERE pk = ?";
        List<AttributeValue> harbor = [S("harbor")];
        List<AttributeValue> meadow = [S("meadow")];

        var first = await Select(ddb, statement, harbor, null);
        Ensure(
            first.Items.Select(i => i["sk"].S).SequenceEqual(["k1"]),
            $"the first Limit=1 page of harbor held {Py.Repr(first.Items)}, expected only k1");
        var token = first.NextToken;
        Ensure(
            token is { Length: >= 1 and <= 32768 },
            $"the first page carried a NextToken of length {Py.Repr(token?.Length)}, expected a 1..32768 character string");

        // Writes between pages: one item added ahead of the cursor, one removed ahead of it.
        await ddb.PutItemAsync(table, Item(("pk", S("harbor")), ("sk", S("k2"))));
        await ddb.DeleteItemAsync(table, Item(("pk", S("harbor")), ("sk", S("k5"))));

        var (code, message) = await RefusedWith(
            () => Select(ddb, statement, meadow, token),
            answer => $"the resumed select was expected to be refused, yet it answered {answer}");
        Ensure(code == "ValidationException", $"a token resent with other parameters answered {Py.Repr(code)}");
        Ensure(
            message == "NextToken does not match request",
            $"a token resent with other parameters was refused with message {Py.Repr(message)}");

        // The same parameters without the token are served in full.
        var freshMeadow = await SortKeysToEnd(ddb, statement, meadow, null);
        Ensure(
            freshMeadow.SequenceEqual(["k1", "k2"]),
            $"a fresh select of meadow returned sort keys {Py.Repr(freshMeadow)}, expected ['k1', 'k2']");

        // The refused call left the token usable: its own request resumes after k1 and sees the writes.
        var resumed = await SortKeysToEnd(ddb, statement, harbor, token);
        Ensure(
            resumed.SequenceEqual(["k2", "k3"]),
            $"resuming harbor after k1 returned sort keys {Py.Repr(resumed)}, expected ['k2', 'k3'] " +
            "(k2 written after the first page, k5 deleted after it)");
    }

    private static Task<ExecuteStatementResponse> Select(IAmazonDynamoDB ddb, string statement, List<AttributeValue> parameters, string? token) =>
        ddb.ExecuteStatementAsync(new ExecuteStatementRequest
        {
            Statement = statement, Parameters = parameters, Limit = 1, ConsistentRead = true, NextToken = token,
        });

    /// <summary>Sort keys of every remaining page of a strongly consistent select at Limit=1.</summary>
    private static async Task<List<string>> SortKeysToEnd(IAmazonDynamoDB ddb, string statement, List<AttributeValue> parameters, string? token)
    {
        var found = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var page = await Select(ddb, statement, parameters, token);
            found.AddRange(page.Items.Select(item => item["sk"].S));
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return found;
            }
        }

        throw Fail($"the select still carried a NextToken after reading {Py.Repr(found)}");
    }
}
