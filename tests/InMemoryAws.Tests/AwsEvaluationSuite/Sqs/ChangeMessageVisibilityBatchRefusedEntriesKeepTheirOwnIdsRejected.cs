// Translated from behavioral/sqs/check_change_message_visibility_batch_refused_entries_keep_their_own_ids_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.change-message-visibility-batch-refused-entries-keep-their-own-ids-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ChangeMessageVisibilityBatchRefusedEntriesKeepTheirOwnIdsRejected
{
    private const string Check = "change-message-visibility-batch-refused-entries-keep-their-own-ids-rejected";
    private const string Junk = "no-such-receipt-handle-was-issued";

    /// <summary>
    /// ChangeMessageVisibilityBatch reports each refused entry under its own Id with its own cause and
    /// applies only the accepted entries: their messages reappear at once, the refused one stays hidden.
    ///
    /// Reference: https://docs.aws.amazon.com/AWSSimpleQueueService/latest/APIReference/API_ChangeMessageVisibilityBatch.html
    /// </summary>
    [Test]
    [DisplayName("sqs.change-message-visibility-batch-refused-entries-keep-their-own-ids-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-cmvbid-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(url));

        var bodies = new HashSet<string> { "crate-one", "crate-two", "crate-three" };
        foreach (var body in bodies.Order(StringComparer.Ordinal))
        {
            await sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body });
        }

        var held = new Dictionary<string, string>();
        var deadline = FidelityTime.StartNew();
        var budget = BudgetSeconds(ctx, 60.0, 30);
        while (!bodies.IsSubsetOf(held.Keys))
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received only [{string.Join(", ", held.Keys.Order(StringComparer.Ordinal))}] of [{string.Join(", ", bodies.Order(StringComparer.Ordinal))}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 900,
            })).Messages ?? [])
            {
                held[m.Body] = m.ReceiptHandle;
            }
        }

        var resp = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries =
            [
                new() { Id = "r3", ReceiptHandle = held["crate-three"], VisibilityTimeout = 0 },
                new() { Id = "r1", ReceiptHandle = held["crate-one"], VisibilityTimeout = 43201 },
                new() { Id = "rj", ReceiptHandle = Junk, VisibilityTimeout = 0 },
                new() { Id = "r2", ReceiptHandle = held["crate-two"], VisibilityTimeout = 0 },
            ],
        });

        var ok = (resp.Successful ?? []).Select(s => s.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ok.SequenceEqual(["r2", "r3"]), $"Successful Ids [{string.Join(", ", ok)}], expected r2 and r3");
        var failed = resp.Failed ?? [];
        var rows = failed.ToDictionary(f => f.Id, f => (f.Code, f.Message, f.SenderFault));
        var want = new Dictionary<string, (string, string, bool?)>
        {
            ["r1"] = ("InvalidParameterValue",
                "Value 43201 for parameter VisibilityTimeout is invalid. Reason: VisibilityTimeout " +
                "must be an integer between 0 and 43200.",
                true),
            ["rj"] = ("ReceiptHandleIsInvalid", "The input receipt handle is invalid.", true),
        };
        Ensure(failed.Count == 2, $"Failed has {failed.Count} rows, expected 2");
        foreach (var (eid, row) in want)
        {
            var got = rows.TryGetValue(eid, out var r) ? r : default;
            Ensure(got == row, $"entry '{eid}': Failed row {got}, expected {row}");
        }

        // The accepted entries made their messages visible now; the refused one keeps its 900 s hold.
        var seen = new List<string>();
        deadline = FidelityTime.StartNew();
        budget = BudgetSeconds(ctx, 60.0, 20);
        while (!new HashSet<string> { "crate-two", "crate-three" }.IsSubsetOf(seen))
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received only [{string.Join(", ", seen)}]; crate-two and crate-three were made visible");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2, VisibilityTimeout = 900,
            })).Messages ?? [])
            {
                seen.Add(m.Body);
            }
        }

        Ensure(seen.Order(StringComparer.Ordinal).SequenceEqual(["crate-three", "crate-two"]),
            $"received [{string.Join(", ", seen)}]; crate-one should still be hidden by its refused change");

        // The refused entry's legal neighbour, on the same handle, is accepted and takes effect.
        var fix = await sqs.ChangeMessageVisibilityBatchAsync(new ChangeMessageVisibilityBatchRequest
        {
            QueueUrl = url,
            Entries = [new() { Id = "r1", ReceiptHandle = held["crate-one"], VisibilityTimeout = 0 }],
        });
        Ensure(fix.Failed is null or { Count: 0 }, $"the in-range change was refused: [{string.Join(", ", (fix.Failed ?? []).Select(f => (f.Id, f.Code, f.Message)))}]");
        deadline = FidelityTime.StartNew();
        budget = BudgetSeconds(ctx, 60.0, 15);
        while (!seen.Contains("crate-one"))
        {
            if (deadline.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"crate-one never reappeared after its accepted change; saw [{string.Join(", ", seen)}]");
            }

            foreach (var m in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2,
            })).Messages ?? [])
            {
                seen.Add(m.Body);
            }
        }
    }

    /// <summary>A wait bounded by cap_s and by the runner's remaining time less reserve_s, at least 1 s.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capSeconds, double reserveSeconds = 0.0) =>
        Math.Max(1.0, Math.Min(capSeconds, ctx.TimeLeftSeconds - reserveSeconds));
}
