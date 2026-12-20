// Translated from behavioral/events/check_anything_but_wildcard_rule_withholds_events_whose_path_every_glob_spans.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-wildcard-rule-withholds-events-whose-path-every-glob-spans</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButWildcardRuleWithholdsEventsWhosePathEveryGlobSpans
{
    private const string Check = "anything-but-wildcard-rule-withholds-events-whose-path-every-glob-spans";

    // The second glob escapes its first star, so it spans only a literal "*" there.
    private static readonly string[] Globs = ["*/lib/*", "build-\\*-*"];

    // (case, value at detail.path as JSON or null for absent, delivered through the anything-but rule?)
    private static readonly (string Case, string? Value, bool Delivered)[] Cases =
    [
        ("lib-path", "\"/usr/lib/libz.so\"", false),
        ("bin-path", "\"/usr/bin/env\"", true),
        ("lib-without-leading-slash", "\"lib/libz.so\"", true),
        ("literal-star-build", "\"build-*-nightly\"", false),
        ("digit-build", "\"build-7-nightly\"", true),
        ("all-elements-spanned", """["/a/lib/x", "build-*-y"]""", false),
        ("one-element-escapes", """["/a/lib/x", "/a/bin/y"]""", true),
        ("path-absent", null, false),
    ];

    /// <summary>
    /// A rule whose `anything-but` lists two `wildcard` globs, one with an escaped star, withholds
    /// every event whose path a glob spans, every all-spanned array and an absent path; it delivers the rest.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-wildcard-rule-withholds-events-whose-path-every-glob-spans")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.abwc.");
        var bus = FidelityContext.UniqueName("sim2real-abwc-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var (screenedUrl, screenedArn) = await Queue(ctx, "screened");
        var (everyUrl, everyArn) = await Queue(ctx, "every");
        await Wire(
            ctx,
            bus,
            new JsonObject
            {
                ["source"] = new JsonArray(source),
                ["detail"] = new JsonObject { ["path"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { ["wildcard"] = new JsonArray([.. Globs.Select(g => (JsonNode?)g)]) } }) },
            },
            screenedUrl,
            screenedArn);

        // The source-only twin receives every event, which bounds how long the screened queue is watched.
        await Wire(ctx, bus, new JsonObject { ["source"] = new JsonArray(source) }, everyUrl, everyArn);
        var entries = new List<PutEventsRequestEntry>();
        foreach (var (@case, value, _) in Cases)
        {
            var detail = new JsonObject { ["case"] = @case };
            if (value is not null)
            {
                detail["path"] = JsonNode.Parse(value);
            }

            entries.Add(new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "ArtifactWritten", Detail = Dumps(detail) });
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest { Entries = entries });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents rejected an entry: {EntriesRepr(sent)}");
        var start = FidelityTime.StartNew();
        var allCases = Cases.Select(c => c.Case).ToHashSet();
        var admitted = Cases.Where(c => c.Delivered).Select(c => c.Case).ToHashSet();
        var everything = new List<string>();
        var screened = new List<string>();
        while (!(everything.ToHashSet().IsSupersetOf(allCases) && screened.ToHashSet().IsSupersetOf(admitted)))
        {
            Ensure(
                start.Elapsed.TotalSeconds < 180,
                $"in 180 s the twin delivered {Repr(Sorted(everything))} of {Repr(Sorted(allCases))} and the " +
                $"anything-but rule {Repr(Sorted(screened))} of {Repr(Sorted(admitted))}");
            everything.AddRange(await Drain(ctx, everyUrl));
            screened.AddRange(await Drain(ctx, screenedUrl));
        }

        var latency = start.Elapsed.TotalSeconds;

        // Keep watching for max(10 s, 3x the twin's latency) so a late, wrongly matched event is seen.
        var hold = FidelityTime.StartNew();
        var holdFor = Math.Max(10.0, 3.0 * latency);
        while (hold.Elapsed.TotalSeconds < holdFor)
        {
            screened.AddRange(await Drain(ctx, screenedUrl));
            everything.AddRange(await Drain(ctx, everyUrl));
        }

        Ensure(
            Sorted(everything.ToHashSet()).SequenceEqual(Sorted(allCases)),
            $"the source-only twin delivered {Repr(Sorted(everything.ToHashSet()))}, expected {Repr(Sorted(allCases))}");
        Ensure(
            Sorted(screened.ToHashSet()).SequenceEqual(Sorted(admitted)),
            $"the anything-but wildcard rule delivered {Repr(Sorted(screened))}, expected exactly {Repr(Sorted(admitted))}");
    }

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, string label)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName($"sim2real-abwc-{label}-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    /// <summary>A rule on <paramref name="bus"/> sending what <paramref name="pattern"/> matches to one queue that admits only that rule.</summary>
    private static async Task Wire(FidelityContext ctx, string bus, JsonObject pattern, string url, string queueArn)
    {
        var events = ctx.Events;
        var rule = FidelityContext.UniqueName("sim2real-abwc-rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var @out = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "q", Arn = queueArn }] });
        Ensure(@out.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(@out)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["q"] }), NotFound));
    }

    /// <summary>The <c>detail.case</c> of every event one short poll returns, deleting what it read.</summary>
    private static async Task<List<string>> Drain(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var seen = new List<string>();
        foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [])
        {
            seen.Add(JsonDocument.Parse(msg.Body).RootElement.GetProperty("detail").GetProperty("case").GetString()!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return seen;
    }
}
