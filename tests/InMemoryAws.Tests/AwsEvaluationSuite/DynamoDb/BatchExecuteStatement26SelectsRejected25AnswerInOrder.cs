// Translated from behavioral/dynamodb/check_batch_execute_statement_26_selects_rejected_25_answer_in_order.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using System.Globalization;
using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.Ddb;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.DynamoDb;

/// <summary>dynamodb.batch-execute-statement-26-selects-rejected-25-answer-in-order</summary>
[Category("AwsEvaluationSuite")]
public sealed class BatchExecuteStatement26SelectsRejected25AnswerInOrder
{
    private const string Check = "batch-execute-statement-26-selects-rejected-25-answer-in-order";
    private const int Cap = 25;

    /// <summary>
    /// A PartiQL batch of 26 singleton SELECTs is refused whole, while 25 of them each return
    /// their own item, in the order the statements were sent rather than in key order.
    /// </summary>
    [Test]
    [DisplayName("dynamodb.batch-execute-statement-26-selects-rejected-25-answer-in-order")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ddb = ctx.Dynamo;
        var table = FidelityContext.UniqueName("sim2real-pqbatch-");
        await ddb.CreateKeyedTable(table, "pk", Check);
        ctx.OnCleanup(() => Drop(ddb, table));
        await ddb.WaitForTableExists(table, delaySeconds: 2, maxAttempts: 60);

        var labels = Enumerable.Range(0, Cap + 1).Select(n => $"key-{n:00}").ToList();
        foreach (var chunk in new[] { labels[..Cap], labels[Cap..] })
        {
            var written = await ddb.BatchWriteItemAsync(new BatchWriteItemRequest
            {
                RequestItems = new()
                {
                    [table] = [.. chunk.Select(label => new WriteRequest(new PutRequest(Item(
                        ("pk", S(label)), ("ordinal", N(labels.IndexOf(label).ToString(CultureInfo.InvariantCulture)))))))],
                },
            });
            Ensure(
                written.UnprocessedItems is not { Count: > 0 },
                $"seeding left unprocessed items: {Py.Repr(written.UnprocessedItems)}");
        }

        var (code, message) = await Refused(() => ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = Selects(table, labels) }));
        Ensure(code == "ValidationException", $"a 26-SELECT batch was refused with {Py.Repr(code)}: {Py.Repr(message)}");
        // The request list echoed between the quotes is rendered by the service, so it is cut out
        // by its fixed delimiters and the rest of the message is compared whole.
        const string Lead = "1 validation error detected: Value '";
        const string Tail = "' at 'statements' failed to satisfy constraint: " +
            "Member must have length less than or equal to 25";
        var tailAt = message.LastIndexOf(Tail, StringComparison.Ordinal);
        var echoed = tailAt > 0 ? PySlice(message, Lead.Length, tailAt) : message;
        Ensure(
            message == $"{Lead}{echoed}{Tail}",
            $"a 26-SELECT batch was refused with message {Py.Repr(message[..Math.Min(160, message.Length)])}...{Py.Repr(message[Math.Max(0, message.Length - 120)..])}");

        // Reverse key order, so an answer sorted by key cannot pass for one in statement order.
        var asked = Enumerable.Reverse(labels[..Cap]).ToList();
        var answer = await ddb.BatchExecuteStatementAsync(new BatchExecuteStatementRequest { Statements = Selects(table, asked) });
        var responses = answer.Responses;
        Ensure(responses.Count == Cap, $"25 SELECTs produced {responses.Count} responses");
        var errors = responses.Where(r => r.Error is not null)
            .Select(r => new Dictionary<string, object?> { ["Code"] = r.Error.Code, ["Message"] = r.Error.Message })
            .ToList();
        Ensure(errors.Count == 0, $"SELECTs in the 25-statement batch failed: {Py.Repr(errors)}");
        var got = responses.Select(r => r.Item["pk"].S).ToList();
        Ensure(got.SequenceEqual(asked), $"the batch answered keys in order {Py.Repr(got)}, expected {Py.Repr(asked)}");
        var ordinals = responses.Select(r => int.Parse(r.Item["ordinal"].N, CultureInfo.InvariantCulture)).ToList();
        Ensure(
            ordinals.SequenceEqual(asked.Select(label => labels.IndexOf(label))),
            $"the items read carried ordinals {Py.Repr(ordinals)}, not those written for {Py.Repr(asked)}");
    }

    private static List<BatchStatementRequest> Selects(string table, List<string> labels) =>
    [
        .. labels.Select(label => new BatchStatementRequest
        {
            Statement = $"SELECT pk, ordinal FROM \"{table}\" WHERE pk = ?",
            Parameters = [S(label)],
        }),
    ];

    /// <summary>Python's <c>s[start:end]</c> for the slice bounds the check computes.</summary>
    private static string PySlice(string s, int start, int end) => start >= end ? "" : s[start..end];

    /// <summary>(code, message) of the error <paramref name="call"/> raises; a success raises, quoting the answer.</summary>
    private static async Task<(string? Code, string Message)> Refused<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is null)
        {
            var text = Py.Repr(answer);
            throw Fail($"the call was accepted: {Py.Repr(text[..Math.Min(400, text.Length)])}");
        }

        return (error.Code, error.Message ?? "");
    }

    /// <summary>Delete the table once it can be deleted; an absent table is already gone.</summary>
    private static async Task Drop(IAmazonDynamoDB ddb, string name)
    {
        try
        {
            var status = (await ddb.DescribeTableAsync(name)).Table.TableStatus?.Value;
            if (status == "CREATING")
            {
                await ddb.WaitForTableExists(name, delaySeconds: 2, maxAttempts: 25);
            }

            await ddb.DeleteTableAsync(name);
        }
        catch (ResourceNotFoundException)
        {
        }
    }
}
