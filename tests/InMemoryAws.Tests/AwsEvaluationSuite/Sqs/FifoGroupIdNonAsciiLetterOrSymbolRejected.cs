// Translated from behavioral/sqs/check_fifo_group_id_non_ascii_letter_or_symbol_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text;
using System.Text.RegularExpressions;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SqsQueueProbes;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.fifo-group-id-non-ascii-letter-or-symbol-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class FifoGroupIdNonAsciiLetterOrSymbolRejected
{
    private const string Check = "fifo-group-id-non-ascii-letter-or-symbol-rejected";
    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Punctuation = "!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~";
    private const string Reason = "MessageGroupId can only include alphanumeric and punctuation characters. 1 to 128 in length.";

    /// <summary>
    /// A FIFO MessageGroupId allows only ASCII letters, digits and the listed punctuation: a Unicode
    /// letter or a non-ASCII symbol is refused with the documented reason and enqueues nothing,
    /// while ASCII ids around the same position are accepted and surface verbatim.
    /// </summary>
    [Test]
    [DisplayName("sqs.fifo-group-id-non-ascii-letter-or-symbol-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-grpchars-") + ".fifo";
        var url = await Create(ctx, sqs, name, Check, new() { ["FifoQueue"] = "true", ["ContentBasedDeduplication"] = "true" });
        var urlForm = $@"https?://sqs\.{Regex.Escape(ctx.Region)}\.[^/]+/{Regex.Escape(ctx.Account)}/{Regex.Escape(name)}";
        Ensure(FullMatch(urlForm, url), $"CreateQueue QueueUrl '{url}' does not have the form '{urlForm}'");

        var accepted = new Dictionary<string, string?>
        {
            ["every-allowed-class"] = Letters + "0123456789" + Punctuation,
            ["ascii-letter-neighbour"] = "tenant-e-a",
            ["ascii-symbol-neighbour"] = "tenant-#-a",
        };
        foreach (var (body, group) in accepted)
        {
            var error = await FidelityContext.CaptureError(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = group }));
            if (error is not null)
            {
                throw new FidelityAssertionException(
                    $"{body}: MessageGroupId '{group}' uses only documented characters and must be accepted, got {error}", error.Exception);
            }
        }

        (string Body, string Group)[] refused = [("refused-unicode-letter", "tenant-é-a"), ("refused-pound-sign", "tenant-£-a")];
        foreach (var (body, group) in refused)
        {
            Ensure(!group.Any(char.IsControl) && !Ascii.IsValid(group), $"'{group}' is not a printable non-ASCII id");
            var got = await SqsFidelity.Refusal(() => sqs.SendMessageAsync(new SendMessageRequest { QueueUrl = url, MessageBody = body, MessageGroupId = group }));
            (string?, string) want = ("InvalidParameterValue", $"Value {group} for parameter MessageGroupId is invalid. Reason: {Reason}");
            Ensure(got == want, $"{body}: MessageGroupId '{group}' gave {got}, expected {want}");
        }

        var budget = Budget(ctx, 10.0, 60.0, 30.0);
        var seen = new Dictionary<string, string?>();
        var clock = FidelityTime.StartNew();
        while (!accepted.Keys.All(seen.ContainsKey))
        {
            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"received {Sorted(seen.Keys)} in {budget:0}s, expected {Sorted(accepted.Keys)}");
            }

            await FifoBatchWithANonAsciiGroupIdEntryRejectedWhole.Drain(sqs, url, seen);
        }

        var latency = clock.Elapsed.TotalSeconds;
        // Hold absence of the refused sends over a window derived from the accepted sends' arrival.
        var windowEnd = clock.Elapsed.TotalSeconds + Math.Max(10.0, 3 * latency);
        while (clock.Elapsed.TotalSeconds < windowEnd)
        {
            await FifoBatchWithANonAsciiGroupIdEntryRejectedWhole.Drain(sqs, url, seen);
        }

        var leaked = refused.Select(r => r.Body).Where(seen.ContainsKey).ToList();
        Ensure(leaked.Count == 0, $"refused sends were enqueued: {Sorted(leaked)}");
        Ensure(accepted.All(a => seen[a.Key] == a.Value),
            $"surfaced MessageGroupId values {Py.Repr(seen)} differ from those sent {Py.Repr(accepted)}");
    }
}
