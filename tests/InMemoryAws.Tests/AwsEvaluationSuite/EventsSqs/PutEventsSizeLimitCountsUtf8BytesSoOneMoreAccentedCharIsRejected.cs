// Translated from behavioral/events__sqs/check_put_events_size_limit_counts_utf8_bytes_so_one_more_accented_char_is_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.put-events-size-limit-counts-utf8-bytes-so-one-more-accented-char-is-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class PutEventsSizeLimitCountsUtf8BytesSoOneMoreAccentedCharIsRejected
{
    private const string Check = "put-events-size-limit-counts-utf8-bytes-so-one-more-accented-char-is-rejected";
    private const int Mib = 1048576; // the entries of one PutEvents request may weigh this many bytes in all
    private const char Wide = 'é'; // two bytes in UTF-8, one character
    private const int WideCount = 4000;
    private const int SmallWide = 16; // accented characters in the refused request's small routed entry
    private const int SmallWeight = 4096;
    private const double RouteWaitS = 120.0;
    private static readonly (string, string) RefusalAnswer = ("ValidationException", "Total size of the entries in the request is over the limit.");

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex Uuid();

    /// <summary>The documented entry size: UTF-8 bytes of Source, DetailType and Detail.</summary>
    private static int Weigh(PutEventsRequestEntry entry) =>
        Encoding.UTF8.GetByteCount(entry.Source) + Encoding.UTF8.GetByteCount(entry.DetailType) + Encoding.UTF8.GetByteCount(entry.Detail);

    private static int Chars(PutEventsRequestEntry entry) => entry.Source.Length + entry.DetailType.Length + entry.Detail.Length;

    /// <summary>
    /// An entry whose Detail carries <paramref name="wide"/> accented characters and is padded with
    /// ASCII so the entry weighs <paramref name="weight"/> UTF-8 bytes; it then holds <c>weight - wide</c> characters.
    /// </summary>
    private static PutEventsRequestEntry Entry(string bus, string source, string tag, int wide, int weight)
    {
        const string kind = "sized";
        var frame = $"{{\"tag\":\"{tag}\",\"wide\":\"\",\"pad\":\"\"}}";
        var asciiPad = weight - source.Length - kind.Length - frame.Length - (2 * wide);
        var detail = $"{{\"tag\":\"{tag}\",\"wide\":\"{new string(Wide, wide)}\",\"pad\":\"{new string('q', asciiPad)}\"}}";
        return new PutEventsRequestEntry { EventBusName = bus, Source = source, DetailType = kind, Detail = detail };
    }

    /// <summary>
    /// PutEvents weighs its entries in UTF-8 bytes, not characters: an entry of exactly 1 MiB with
    /// accented characters is accepted, and a request of as many characters but one byte heavier is
    /// refused whole, so its small routed entry never reaches the rule's queue.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.put-events-size-limit-counts-utf8-bytes-so-one-more-accented-char-is-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sqs = ctx.Sqs;

        var bus = FidelityContext.UniqueName("sim2real-behav-utf8bus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        var queue = FidelityContext.UniqueName("sim2real-behav-utf8q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];

        // Only the routed source reaches the queue. The heavy entries use a source no rule matches,
        // since their envelopes would exceed what a queue message can hold; the refused request also
        // carries a small routed entry, whose delivery the queue would show.
        var routed = FidelityContext.UniqueName("sim2real.utf8.in.");
        var unrouted = FidelityContext.UniqueName("sim2real.utf8.no.");
        var rule = FidelityContext.UniqueName("sim2real-behav-utf8rule-");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.ENABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(routed) }),
        })).RuleArn;
        ctx.OnCleanup(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
        await AllowEventBridge(ctx, url, queueArn, ruleArn);
        var added = await events.PutTargetsAsync(new PutTargetsRequest { Rule = rule, EventBusName = bus, Targets = [new Target { Id = "utf8-q", Arn = queueArn }] });
        ctx.OnCleanup(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["utf8-q"] }));
        Ensure(added.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(added)}");

        var atLimit = Entry(bus, unrouted, "at", WideCount, Mib);
        var small = Entry(bus, routed, "over", SmallWide, SmallWeight);
        var heavy = Entry(bus, unrouted, "heavy", WideCount + 1 - SmallWide, Mib + 1 - SmallWeight);
        PutEventsRequestEntry[] over = [small, heavy];
        var overWeight = Weigh(small) + Weigh(heavy);
        Ensure(
            (Weigh(atLimit), overWeight) == (Mib, Mib + 1),
            $"the entries weigh {Weigh(atLimit)} and {overWeight} bytes, intended {Mib} and {Mib + 1}");
        var atChars = Chars(atLimit);
        var overChars = over.Sum(Chars);
        Ensure(atChars == overChars && overChars < Mib, $"the two requests hold {atChars} and {overChars} characters; intended equal, below {Mib}");

        var accepted = await events.PutEventsAsync(new PutEventsRequest { Entries = [atLimit] });
        var acceptedId = accepted.Entries[0].EventId ?? "None";
        Ensure(
            accepted.FailedEntryCount == 0 && Uuid().IsMatch(acceptedId),
            $"an entry of exactly {Mib} UTF-8 bytes must be accepted with a UUID EventId, got {EntriesRepr(accepted)}");

        var got = await Refusal(
            () => events.PutEventsAsync(new PutEventsRequest { Entries = [.. over] }),
            answer => $"the request was accepted where a refusal was expected: {EntriesRepr(answer)}");
        Ensure(got == RefusalAnswer, $"a request of {Mib + 1} UTF-8 bytes ({overChars} characters) must be refused with {Repr(RefusalAnswer)}, got {Repr(got)}");

        // The routed source delivers a small accented event: the wiring the refused small entry would use.
        var probe = new JsonObject { ["tag"] = FidelityContext.UniqueName("probe-"), ["wide"] = new string(Wide, 16) };
        var start = FidelityTime.StartNew();
        var arrived = new List<JsonObject>();
        while (!arrived.Any(b => PyEqual(b["detail"], probe)))
        {
            Ensure(
                start.Elapsed.TotalSeconds < RouteWaitS,
                $"no event on the routed source reached the queue within {Repr(RouteWaitS)}s; saw {arrived.Count} other message(s)");
            await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = bus, Source = routed, DetailType = "probe", Detail = $"{{\"tag\": \"{probe["tag"]}\", \"wide\": \"{probe["wide"]}\"}}" }],
            });
            var pass = FidelityTime.StartNew();
            while (pass.Elapsed.TotalSeconds < 10.0 && !arrived.Any(b => PyEqual(b["detail"], probe)))
            {
                arrived.AddRange(await Take(ctx, url));
            }
        }

        var latency = start.Elapsed.TotalSeconds;

        // Every message seen, before the probe arrived and through the hold, is graded for the refused entry.
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            arrived.AddRange(await Take(ctx, url));
        }

        var leaked = arrived.Where(b => b["detail"]?["tag"] is JsonValue v && v.TryGetValue<string>(out var s) && s == "over").ToList();
        Ensure(leaked.Count == 0, $"{leaked.Count} copy(ies) of the refused request's routed entry reached the queue");
    }

    /// <summary>One receive from <paramref name="url"/>; every message returned is deleted and its body parsed.</summary>
    private static async Task<List<JsonObject>> Take(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 2 })).Messages ?? [];
        foreach (var m in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return [.. got.Select(m => Parse(m.Body))];
    }
}
