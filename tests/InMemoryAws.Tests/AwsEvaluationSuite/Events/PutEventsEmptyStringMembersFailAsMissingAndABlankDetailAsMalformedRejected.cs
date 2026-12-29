// Translated from behavioral/events/check_put_events_empty_string_members_fail_as_missing_and_a_blank_detail_as_malformed_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-empty-string-members-fail-as-missing-and-a-blank-detail-as-malformed-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsEmptyStringMembersFailAsMissingAndABlankDetailAsMalformedRejected
{
    private const string TagValue = "put-events-empty-members";

    private static readonly Dictionary<string, (string Code, string Message)> Refused = new()
    {
        ["empty-source"] = ("InvalidArgument", Missing("Source")),
        ["empty-type"] = ("InvalidArgument", Missing("DetailType")),
        ["empty-detail"] = ("InvalidArgument", Missing("Detail")),
        ["blank-detail"] = ("MalformedDetail", "Detail is malformed."),
    };

    /// <summary>
    /// An entry whose Source, DetailType or Detail is the empty string fails as if the member were
    /// missing (InvalidArgument), a whitespace-only Detail fails as MalformedDetail, and neither is
    /// delivered; a Detail padded with whitespace is accepted and delivered as its JSON object.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-empty-string-members-fail-as-missing-and-a-blank-detail-as-malformed-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var runId = FidelityContext.UniqueName("run-");
        var source = FidelityContext.UniqueName("sim2real.emptymembers.");

        var (bus, _) = await NewBus(ctx, "sim2real-emptymembers-", TagValue);
        var queue = await NewQueue(ctx, "sim2real-emptymembers-", TagValue);

        // Every event on this bus carries this account, so the rule would route any entry the bus
        // accepted, including one with an empty Source or DetailType.
        var (rule, ruleArn) = await NewRule(
            ctx, bus, "sim2real-emptymembers-", Dumps(new JsonObject { ["account"] = new JsonArray(ctx.Account) }), TagValue);
        await Point(ctx, bus, rule, ruleArn, queue, "inbox", "PutTargets failed");

        string Body(string tag) => Dumps(new JsonObject { ["run"] = runId, ["tag"] = tag });
        PutEventsRequestEntry Entry(string entrySource, string detailType, string detail) => new()
        {
            EventBusName = bus, Source = entrySource, DetailType = detailType, Detail = detail,
        };

        // A new rule may not route at once: resend a readiness entry until one arrives.
        double? latency = null;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var sentAt = FidelityTime.StartNew();
            var ready = await Put(ctx, Entry(source, "readiness", Body("ready")));
            Ensure(ready.FailedEntryCount == 0, $"the readiness entry failed: {EventsFidelity.EntriesRepr(ready)}");
            while (sentAt.Elapsed.TotalSeconds < 15)
            {
                if ((await Pull(ctx, queue.Url, 1)).Any(e => (string?)e["detail"]!["tag"] == "ready"))
                {
                    latency = sentAt.Elapsed.TotalSeconds;
                    break;
                }
            }

            if (latency is not null)
            {
                break;
            }

            Ensure(attempt < 7, "the rule delivered no readiness entry in 8 attempts");
        }

        while ((await Pull(ctx, queue.Url, 1)).Count > 0)
        {
        }

        var paddedText = "  \n{\"run\": \"" + runId + "\", \"tag\": \"padded\"}\t ";
        (string Label, PutEventsRequestEntry Entry)[] plan =
        [
            ("first", Entry(source, "graded", Body("first"))),
            ("empty-source", Entry("", "graded", Body("empty-source"))),
            ("empty-type", Entry(source, "", Body("empty-type"))),
            ("empty-detail", Entry(source, "empty-detail", "")),
            ("blank-detail", Entry(source, "blank-detail", "  \t ")),
            ("padded", Entry(source, "graded", paddedText)),
            ("last", Entry(source, "graded", Body("last"))),
        ];
        var started = FidelityTime.StartNew();
        var resp = await Put(ctx, [.. plan.Select(p => p.Entry)]);
        var results = resp.Entries;
        Ensure(results.Count == plan.Length, $"{results.Count} results for {plan.Length} entries");
        Ensure(resp.FailedEntryCount == Refused.Count, $"FailedEntryCount was {Repr(resp.FailedEntryCount)}, expected {Refused.Count}");

        var accepted = new Dictionary<string, string>();
        foreach (var ((label, _), result) in plan.Zip(results))
        {
            if (Refused.TryGetValue(label, out var refusal))
            {
                Ensure(
                    (result.ErrorCode, result.ErrorMessage) == refusal,
                    $"entry {label} answered {EntryText(result)}, expected {Repr(refusal)}");
                Ensure(result.EventId is null, $"refused entry {label} carried an EventId: {EntryText(result)}");
            }
            else
            {
                Ensure(HasEventIdAlone(result), $"entry {label} answered {EntryText(result)}, expected an EventId");
                accepted[result.EventId] = label;
            }
        }

        var delivered = new Dictionary<string, JsonObject>();
        var strays = new List<JsonObject>();
        while (!accepted.Keys.ToHashSet().SetEquals(delivered.Keys))
        {
            Ensure(
                started.Elapsed.TotalSeconds < 120,
                $"within 120 s only {Repr(Sorted(delivered.Keys.Select(i => accepted[i])))} of " +
                $"{Repr(Sorted(accepted.Values))} were delivered");
            foreach (var env in await Pull(ctx, queue.Url, 1))
            {
                var id = env["id"]!.GetValue<string>();
                if (accepted.ContainsKey(id))
                {
                    delivered[id] = env;
                }
                else if ((string?)env["detail-type"] != "readiness")
                {
                    strays.Add(env);
                }
            }
        }

        var byLabel = delivered.ToDictionary(kv => accepted[kv.Key], kv => kv.Value);
        Ensure(
            JsonNode.DeepEquals(byLabel["padded"]["detail"], Parse(Body("padded"))),
            $"the padded Detail was delivered as {Repr(byLabel["padded"]["detail"])}");
        foreach (var label in new[] { "first", "last" })
        {
            Ensure(
                JsonNode.DeepEquals(byLabel[label]["detail"], Parse(Body(label))),
                $"entry {label} was delivered with detail {Repr(byLabel[label]["detail"])}");
        }

        // The refused entries carry this account, so the rule would deliver any the bus kept; a late
        // readiness duplicate is legal and is not counted.
        var gradedLatency = started.Elapsed.TotalSeconds;
        var windowLength = Math.Max(10.0, Math.Max(3 * latency!.Value, 3 * gradedLatency));
        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < windowLength)
        {
            strays.AddRange((await Pull(ctx, queue.Url, 1))
                .Where(env => !accepted.ContainsKey(env["id"]!.GetValue<string>()) && (string?)env["detail-type"] != "readiness"));
        }

        Ensure(
            strays.Count == 0,
            $"{strays.Count} event(s) other than the accepted entries reached the queue: " +
            Repr(strays.Select(e => (e["detail-type"], e["source"], e["detail"])).ToList()));
    }

    private static string Missing(string member) => $"Parameter {member} is not valid. Reason: {member} is a required argument.";
}
