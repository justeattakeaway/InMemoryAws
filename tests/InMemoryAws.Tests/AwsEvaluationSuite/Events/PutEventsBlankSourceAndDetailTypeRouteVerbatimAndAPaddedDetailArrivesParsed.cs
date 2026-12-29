// Translated from behavioral/events/check_put_events_blank_source_and_detail_type_route_verbatim_and_a_padded_detail_arrives_parsed.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRoutedQueues;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-events-blank-source-and-detail-type-route-verbatim-and-a-padded-detail-arrives-parsed</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutEventsBlankSourceAndDetailTypeRouteVerbatimAndAPaddedDetailArrivesParsed
{
    private const string TagKey = "purpose";
    private const string TagValue = "put-events-blank-values";
    private const string OneSpace = " ";
    private const string TwoSpaces = "  ";

    /// <summary>
    /// A whitespace-only Source and DetailType are kept verbatim: an exact-match rule on them routes
    /// only that spacing, and a Detail padded with spaces is delivered as the parsed JSON object.
    /// </summary>
    [Test]
    [DisplayName("events.put-events-blank-source-and-detail-type-route-verbatim-and-a-padded-detail-arrives-parsed")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var (bus, busArn) = await NewBus(ctx, "sim2real-", TagValue, TagKey);
        var queue = await NewQueue(ctx, "sim2real-", TagValue, TagKey);
        var pattern = new JsonObject { ["source"] = new JsonArray(OneSpace), ["detail-type"] = new JsonArray(TwoSpaces) };
        var (rule, ruleArn) = await NewRule(ctx, bus, "sim2real-", Dumps(pattern), TagValue, TagKey);
        await Point(ctx, bus, rule, ruleArn, queue, "blank", "PutTargets failed");

        PutEventsRequestEntry Entry(string name, string source, string detailType) => new()
        {
            EventBusName = busArn,
            Source = source,
            DetailType = detailType,
            Detail = "  " + Dumps(new JsonObject { ["name"] = name, ["n"] = 7 }) + " \n",
        };

        // The new rule may not match at once; the exact entry is resent until one copy arrives.
        var received = new List<JsonObject>();
        async Task Receive() => received.AddRange(await Pull(ctx, queue.Url, 1));
        var latency = await EventsWarmUp.Resend(
            ctx,
            Entry("exact", OneSpace, TwoSpaces),
            Receive,
            () => received.Any(e => Name(e) == "exact"),
            () => $"the exact entry never arrived in 120 s; saw {Repr(received)}",
            sent => $"the exact entry failed: {EventsFidelity.EntriesRepr(sent)}");

        var first = received.First(e => Name(e) == "exact");
        Ensure(
            (string?)first["source"] == OneSpace && (string?)first["detail-type"] == TwoSpaces,
            $"delivered source/detail-type were {Repr(first["source"])}/{Repr(first["detail-type"])}");
        Ensure(
            JsonNode.DeepEquals(first["detail"], Parse("""{"name": "exact", "n": 7}""")),
            $"the padded Detail arrived as {Repr(first["detail"])}, expected the parsed object");

        var near = await Put(
            ctx, Entry("wider-source", TwoSpaces, TwoSpaces), Entry("narrower-type", OneSpace, OneSpace), Entry("closing", OneSpace, TwoSpaces));
        Ensure(near.FailedEntryCount == 0, $"the spacing variants failed: {EventsFidelity.EntriesRepr(near)}");

        var closing = FidelityTime.StartNew();
        while (!received.Any(e => Name(e) == "closing"))
        {
            Ensure(closing.Elapsed.TotalSeconds < 120, $"the closing exact entry never arrived; saw {Repr(received.Select(Name).ToList())}");
            await Receive();
        }

        var window = FidelityTime.StartNew();
        while (window.Elapsed.TotalSeconds < Math.Max(10.0, 3 * latency))
        {
            await Receive();
        }

        var names = received.Select(Name).ToHashSet();
        Ensure(names.SetEquals(["exact", "closing"]), $"the rule routed {Repr(Sorted(names))}; only the exact spacing should match");
    }

    private static string Name(JsonObject envelope) => envelope["detail"] is JsonObject detail && detail["name"] is { } name ? name.GetValue<string>() : "?";
}
