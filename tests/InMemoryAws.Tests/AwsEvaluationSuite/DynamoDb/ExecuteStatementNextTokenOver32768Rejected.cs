// Translated from behavioral/dynamodb/check_execute_statement_next_token_over_32768_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.DynamoDbItemChecks;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.execute-statement-next-token-over-32768-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExecuteStatementNextTokenOver32768Rejected
{
    private const string Check = "execute-statement-next-token-over-32768-rejected";

    /// <summary>
    /// A PartiQL SELECT resumed with a NextToken of 32769 characters is refused on the length
    /// bound, while the tokens the service minted page through every item exactly once.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.execute-statement-next-token-over-32768-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqltok-");

        await ddb.CreateKeyedTable(table, "sku", Check);
        ctx.OnCleanup(DropTable(ddb, table, waitMaxAttempts: 60));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);
        var skus = new[] { "sku-a", "sku-b", "sku-c" };
        foreach (var sku in skus)
        {
            await ddb.PutItemAsync(table, Item(("sku", S(sku))));
        }

        var stmt = $"SELECT sku FROM \"{table}\"";
        var seen = new List<string>();
        string? token = null;
        for (var i = 0; i < 10; i++)
        {
            var page = await ddb.ExecuteStatementAsync(new ExecuteStatementRequest
            {
                Statement = stmt,
                Limit = 1,
                ConsistentRead = true,
                NextToken = string.IsNullOrEmpty(token) ? null : token,
            });
            seen.AddRange(page.Items.Select(item => item["sku"].S));
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                break;
            }
        }

        Ensure(string.IsNullOrEmpty(token), $"pagination did not finish within 10 pages; saw {Py.Repr(seen)}");
        Ensure(Sorted(seen).SequenceEqual(skus), $"minted tokens paged to {Py.Repr(Sorted(seen))}, expected {Py.Repr(skus)}");

        var longToken = new string('Z', 32769);
        var got = (await Refusal(
            () => ddb.ExecuteStatementAsync(new ExecuteStatementRequest { Statement = stmt, NextToken = longToken }),
            output => $"the call was expected to be refused but succeeded: {output}")).CodeAndMessage();
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{longToken}' at 'nextToken' failed to satisfy " +
            "constraint: Member must have length less than or equal to 32768");
        var message = got.Message ?? "";
        Ensure(
            got.Code == want.Item1 && got == want,
            $"32769-character NextToken: expected {Py.Repr(want.Item1)} with the length message, " +
            $"got {Py.Repr(got.Code)}: {Py.Repr(message[..Math.Min(300, message.Length)])}");
    }
}
