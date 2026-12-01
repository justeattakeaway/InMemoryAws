// Translated from behavioral/events__sqs/check_events_pattern_cidr_withholds_an_address_list_with_no_member_inside_the_block.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsCaseSink;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-pattern-cidr-withholds-an-address-list-with-no-member-inside-the-block</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsPatternCidrWithholdsAnAddressListWithNoMemberInsideTheBlock
{
    private const string Check = "events-pattern-cidr-withholds-an-address-list-with-no-member-inside-the-block";
    private const string Kind = "sim2real.cidr-list";

    // detail.peers per case; the rule asks for a peer inside 198.51.100.0/24.
    private static readonly (string Case, string Peers)[] Cases =
    [
        ("one-member-inside", """["203.0.113.9", "198.51.100.20"]"""),
        ("lone-address-inside", "\"198.51.100.255\""),
        ("all-outside", """["203.0.113.9", "192.0.2.100", "10.51.100.20"]"""),
        ("address-with-port", "\"198.51.100.20:443\""),
        ("block-notation", "\"198.51.100.0/24\""),
        ("ipv6-address", "\"2001:db8::14\""),
        ("empty-list", "[]"),
    ];

    private static readonly HashSet<string> Delivered = ["one-member-inside", "lone-address-inside"];

    /// <summary>
    /// A cidr matcher withholds an address list none of whose members lies inside the block, and an
    /// address with a port, the block's own notation or an IPv6 address, while a list with one member
    /// inside is delivered intact; TestEventPattern gives the same verdicts.
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-pattern-cidr-withholds-an-address-list-with-no-member-inside-the-block")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sink = await Create(ctx, Check, "cidr");
        var pattern = new JsonObject
        {
            ["source"] = new JsonArray(sink.Source),
            ["detail-type"] = new JsonArray(Kind),
            ["detail"] = new JsonObject { ["peers"] = new JsonArray(new JsonObject { ["cidr"] = "198.51.100.0/24" }) },
        };
        await Route(ctx, sink, Check, "cidr", pattern);

        foreach (var (@case, peers) in Cases)
        {
            var verdict = await events.TestEventPatternAsync(new TestEventPatternRequest
            {
                EventPattern = Dumps(pattern),
                Event = Probe(ctx, sink, "7e2a4c6d-5555-4666-8777-88889999aaaa", Kind, Detail(@case, peers)),
            });
            Ensure(
                verdict.Result == Delivered.Contains(@case),
                $"TestEventPattern said {Repr(verdict.Result)} for peers {Repr(JsonNode.Parse(peers))}; expected {Repr(Delivered.Contains(@case))}");
        }

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries = [.. Cases.Select(c => new PutEventsRequestEntry { Source = sink.Source, DetailType = Kind, EventBusName = sink.Bus, Detail = Dumps(Detail(c.Case, c.Peers)) })],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        var arrived = await Arrivals(ctx, sink, Delivered, "inside");
        var leaked = Sorted(arrived.Keys.Where(c => !Delivered.Contains(c)));
        Ensure(
            leaked.Count == 0,
            $"cidr 198.51.100.0/24 delivered {Repr(leaked.Select(c => (c, JsonNode.Parse(Cases.First(x => x.Case == c).Peers))).ToList())}, none inside the block");

        foreach (var @case in Sorted(Delivered))
        {
            var got = arrived[@case]["detail"]!["peers"];
            var peers = JsonNode.Parse(Cases.First(x => x.Case == @case).Peers);
            Ensure(PyEqual(got, peers), $"case {Repr(@case)} arrived with peers {Repr(got)}, sent {Repr(peers)}");
        }
    }

    private static JsonObject Detail(string @case, string peers) => new() { ["case"] = @case, ["peers"] = JsonNode.Parse(peers) };
}
