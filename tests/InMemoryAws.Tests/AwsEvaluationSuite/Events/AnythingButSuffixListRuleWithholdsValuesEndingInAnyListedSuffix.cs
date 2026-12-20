// Translated from behavioral/events/check_anything_but_suffix_list_rule_withholds_values_ending_in_any_listed_suffix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.anything-but-suffix-list-rule-withholds-values-ending-in-any-listed-suffix</summary>
[Category("AwsEvaluationSuite")]
public sealed class AnythingButSuffixListRuleWithholdsValuesEndingInAnyListedSuffix
{
    private const string Check = "anything-but-suffix-list-rule-withholds-values-ending-in-any-listed-suffix";
    private static readonly string[] Suffixes = [".tmp", ".bak"];

    // (case, raw JSON for detail.file or None to omit the field, delivered through the suffix rule?)
    private static readonly (string Case, string? File, bool Delivered)[] Files =
    [
        ("ends-in-first-suffix", "\"draft.tmp\"", false),
        ("ends-in-second-suffix", "\"ledger.bak\"", false),
        ("value-is-exactly-a-suffix", "\".tmp\"", false),
        ("suffix-in-other-case", "\"draft.TMP\"", true),
        ("suffix-not-at-the-end", "\"draft.tmp.gz\"", true),
        ("unlisted-extension", "\"report.csv\"", true),
        ("number", "404", true),
        ("null", "null", true),
        ("array-every-element-excluded", """["a.tmp", "b.bak"]""", false),
        ("array-one-element-escapes", """["a.tmp", "b.csv"]""", true),
        ("file-absent", null, false),
    ];

    /// <summary>
    /// A rule with `anything-but` over a `suffix` list withholds each string ending, case-sensitively,
    /// in a listed suffix, an array of only such strings and an absent field, and delivers every other event.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.anything-but-suffix-list-rule-withholds-values-ending-in-any-listed-suffix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.absuf.");
        var bus = FidelityContext.UniqueName("sim2real-absuf-bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var keptUrl = await TargetQueue(ctx, bus, "kept", new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail"] = new JsonObject { ["file"] = new JsonArray(new JsonObject { ["anything-but"] = new JsonObject { ["suffix"] = new JsonArray([.. Suffixes.Select(s => (JsonNode?)s)]) } }) },
        });

        // A source-only rule sees every event: it proves each was published and times the watch.
        var allUrl = await TargetQueue(ctx, bus, "all", new JsonObject { ["source"] = new JsonArray(source) });
        var entries = Files.Select(f => new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = "FileStored", Detail = Detail(f.Case, f.File) }).ToList();
        var began = FidelityTime.StartNew();
        for (var first = 0; first < entries.Count; first += 10)
        {
            // PutEvents takes at most 10 entries per request
            var @out = await events.PutEventsAsync(new PutEventsRequest { Entries = entries.GetRange(first, Math.Min(10, entries.Count - first)) });
            Ensure(@out.FailedEntryCount == 0, $"PutEvents rejected an entry: {EntriesRepr(@out)}");
        }

        var published = Files.Select(f => f.Case).ToHashSet();
        var expected = Files.Where(f => f.Delivered).Select(f => f.Case).ToHashSet();
        var kept = new HashSet<string>();
        var seenAll = new HashSet<string>();
        while (!(seenAll.IsSupersetOf(published) && kept.IsSupersetOf(expected)))
        {
            Ensure(
                began.Elapsed.TotalSeconds < 180,
                $"after 180 s the source-only rule delivered {Repr(Sorted(seenAll))} of {Repr(Sorted(published))} " +
                $"and the suffix rule {Repr(Sorted(kept))} of {Repr(Sorted(expected))}");
            await Read(ctx, allUrl, seenAll);
            await Read(ctx, keptUrl, kept);
        }

        var window = Math.Max(10.0, 3.0 * began.Elapsed.TotalSeconds);

        // A withheld event that arrives late still shows up within three times the observed latency.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            await Read(ctx, keptUrl, kept);
        }

        Ensure(seenAll.SetEquals(published), $"the source-only rule delivered {Repr(Sorted(seenAll))}");
        var leaked = Sorted(kept.Except(expected));
        Ensure(
            leaked.Count == 0,
            $"the anything-but suffix rule delivered withheld cases {Repr(leaked)}; it delivered " +
            $"{Repr(Sorted(kept))}, expected {Repr(Sorted(expected))}");
    }

    /// <summary>The detail object as JSON text, with <paramref name="fileJson"/> written verbatim.</summary>
    private static string Detail(string @case, string? fileJson) =>
        fileJson is null ? Dumps(new JsonObject { ["case"] = @case }) : "{\"case\": " + Dumps(JsonValue.Create(@case)) + ", \"file\": " + fileJson + "}";

    /// <summary>Own queue fed by its own rule on <paramref name="bus"/>; returns the queue URL.</summary>
    private static async Task<string> TargetQueue(FidelityContext ctx, string bus, string role, JsonObject pattern)
    {
        var (events, sqs) = (ctx.Events, ctx.Sqs);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName($"sim2real-absuf-{role}-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone, "QueueDoesNotExist"));
        var qarn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        var rule = FidelityContext.UniqueName($"sim2real-absuf-{role}-");
        var rarn = (await events.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = Dumps(pattern), Tags = Tags(Check) })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await AllowEventBridge(ctx, url, qarn, rarn);
        var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = role, Arn = qarn }] });
        Ensure(put.FailedEntryCount == 0, $"PutTargets for {role} failed: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = [role] }), NotFound));
        return url;
    }

    /// <summary>Add the <c>detail.case</c> of each event one receive returns, deleting each message.</summary>
    private static async Task Read(FidelityContext ctx, string url, HashSet<string> into)
    {
        var sqs = ctx.Sqs;
        foreach (var msg in (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [])
        {
            into.Add(JsonDocument.Parse(msg.Body).RootElement.GetProperty("detail").GetProperty("case").GetString()!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }
    }
}
