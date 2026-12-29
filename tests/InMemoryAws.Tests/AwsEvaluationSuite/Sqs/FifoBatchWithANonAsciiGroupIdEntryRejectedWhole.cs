// Translated from behavioral/sqs/check_fifo_batch_with_a_non_ascii_group_id_entry_rejected_whole.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-batch-with-a-non-ascii-group-id-entry-rejected-whole</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoBatchWithANonAsciiGroupIdEntryRejectedWhole
{
    private const string Check = "fifo-batch-with-a-non-ascii-group-id-entry-rejected-whole";
    // The batch-level refusal ends without the period the single-send refusal carries.
    private const string BatchReason = "MessageGroupId can only include alphanumeric and punctuation characters. 1 to 128 in length";

    /// <summary>
    /// A FIFO SendMessageBatch with one entry whose MessageGroupId holds a non-ASCII letter is
    /// refused as a whole with InvalidParameterValue and enqueues none of its entries; the same
    /// batch with that letter's ASCII neighbour is accepted and every entry arrives in its group.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-batch-with-a-non-ascii-group-id-entry-rejected-whole")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-batchgrp-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" });
        var urlForm = $@"https?://sqs\.{Regex.Escape(ctx.Region)}\.[^/]+/{Regex.Escape(ctx.Account)}/{Regex.Escape(name)}";
        Ensure(FullMatch(urlForm, url), $"CreateQueue QueueUrl '{url}' does not have the form '{urlForm}'");

        var refused = Entries("refused", "région-7");
        var got = await SqsFidelity.Refusal(() => sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = refused }));
        Ensure(got == ("InvalidParameterValue", BatchReason), $"a FIFO batch with a non-ASCII group id entry gave {got}");

        var accepted = Entries("accepted", "region-7");
        var resp = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest { QueueUrl = url, Entries = accepted });
        Ensure((resp.Failed ?? []).Count == 0, $"the ASCII batch had failed entries: {SqsFidelity.Repr((resp.Failed ?? []).Select(f => f.Id))}");
        var ids = (resp.Successful ?? []).Select(e => e.Id).Order(StringComparer.Ordinal).ToList();
        Ensure(ids.SequenceEqual(["after", "before", "middle"]), $"Successful ids were {SqsFidelity.Repr(ids)}");

        var expected = accepted.ToDictionary(e => e.MessageBody, string? (e) => e.MessageGroupId);
        var budget = Budget(ctx, 10.0, 60.0, 30.0);
        var seen = new Dictionary<string, string?>();
        var clock = FidelityTime.StartNew();
        while (!expected.Keys.All(seen.ContainsKey))
        {
            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received {Sorted(seen.Keys)} in {budget:0}s, expected {Sorted(expected.Keys)}");
            }

            await Drain(sqs, url, seen);
        }

        var latency = clock.Elapsed.TotalSeconds;
        // Hold absence of the refused batch over a window derived from the accepted batch's arrival.
        var windowEnd = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < windowEnd)
        {
            await Drain(sqs, url, seen);
        }

        var leaked = refused.Select(e => e.MessageBody).Where(seen.ContainsKey).ToList();
        Ensure(leaked.Count == 0, $"entries of the refused batch were enqueued: {Sorted(leaked)}");
        Ensure(expected.All(e => seen[e.Key] == e.Value),
            $"surfaced group ids {Py.Repr(seen)} differ from those sent {Py.Repr(expected)}");
    }

    /// <summary>
    /// One receive of up to ten messages, each deleted, its surfaced MessageGroupId put into
    /// <paramref name="seen"/> by body.
    /// </summary>
    internal static async Task Drain(AmazonSQSClient sqs, string url, Dictionary<string, string?> seen)
    {
        foreach (var m in await Receive(sqs, url, max: 10, wait: 1, visibility: 60, system: ["MessageGroupId"]))
        {
            seen[m.Body] = m.Attributes?.GetValueOrDefault("MessageGroupId");
            await Delete(sqs, url, m);
        }
    }

    private static List<SendMessageBatchRequestEntry> Entries(string tag, string middleGroup) =>
    [
        new() { Id = "before", MessageBody = $"{tag}-before", MessageGroupId = "zone-1" },
        new() { Id = "middle", MessageBody = $"{tag}-middle", MessageGroupId = middleGroup },
        new() { Id = "after", MessageBody = $"{tag}-after", MessageGroupId = "zone-2" },
    ];
}
