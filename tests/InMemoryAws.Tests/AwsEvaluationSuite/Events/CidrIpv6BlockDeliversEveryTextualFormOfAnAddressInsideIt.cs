// Translated from behavioral/events/check_cidr_ipv6_block_delivers_every_textual_form_of_an_address_inside_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.cidr-ipv6-block-delivers-every-textual-form-of-an-address-inside-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class CidrIpv6BlockDeliversEveryTextualFormOfAnAddressInsideIt
{
    private const string Check = "cidr-ipv6-block-delivers-every-textual-form-of-an-address-inside-it";
    private const string Block = "2001:db8:abcd::/48";

    // case -> the address text the event carries. Expected verdicts come from the address itself: the
    // same address in compressed, expanded or upper-case form is inside the block, and the addresses
    // one below and one above its ends are not.
    private static readonly (string Case, string Text)[] Cases =
    [
        ("compressed", "2001:db8:abcd::5"),
        ("expanded", "2001:0db8:abcd:0000:0000:0000:0000:0005"),
        ("upper-case", "2001:DB8:ABCD::5"),
        ("block-start", "2001:db8:abcd::"),
        ("block-end", "2001:db8:abcd:ffff:ffff:ffff:ffff:ffff"),
        ("below-block", "2001:db8:abcc:ffff:ffff:ffff:ffff:ffff"),
        ("above-block", "2001:db8:abce::"),
        ("ipv4", "10.0.0.5"),
    ];

    /// <summary>Python's <c>ipaddress</c> verdict: an IPv6 address within the block's first 48 bits.</summary>
    private static bool Inside(string text)
    {
        var address = IPAddress.Parse(text);
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        var value = new BigInteger(address.GetAddressBytes(), isUnsigned: true, isBigEndian: true);
        var network = new BigInteger(IPAddress.Parse("2001:db8:abcd::").GetAddressBytes(), isUnsigned: true, isBigEndian: true);
        return value >> 80 == network >> 80;
    }

    /// <summary>
    /// An IPv6 cidr rule delivers an address inside the block whatever its textual form
    /// (compressed, zero-padded, upper-case) and nothing one address outside either end.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.cidr-ipv6-block-delivers-every-textual-form-of-an-address-inside-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var want = Cases.Where(c => Inside(c.Text)).Select(c => c.Case).ToHashSet();
        Ensure(
            want.SetEquals(["compressed", "expanded", "upper-case", "block-start", "block-end"]),
            $"derivation error: ipaddress places {Repr(Sorted(want))} inside {Block}");

        var sink = await EventsSingleRuleSink.Create(ctx, Check, "sim2real-cidr6-");
        var source = sink.Source;
        var pattern = Dumps(new JsonObject
        {
            ["source"] = new JsonArray(source),
            ["detail"] = new JsonObject { ["ip"] = new JsonArray(new JsonObject { ["cidr"] = Block }) },
        });
        var ruleArn = await EventsSingleRuleSink.PutRule(ctx, sink, Check, pattern);
        await EventsSingleRuleSink.Target(ctx, sink, ruleArn);

        var tepHits = new HashSet<string>();
        foreach (var (@case, text) in Cases)
        {
            var @event = new JsonObject
            {
                ["id"] = "c4d2e6f8-1a3b-4c5d-8e7f-9a0b1c2d3e4f",
                ["detail-type"] = "CidrProbe",
                ["source"] = source,
                ["account"] = ctx.Account,
                ["time"] = "2024-03-01T12:00:00Z",
                ["region"] = ctx.Region,
                ["resources"] = new JsonArray(),
                ["detail"] = new JsonObject { ["case"] = @case, ["ip"] = text },
            };
            if ((await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = pattern, Event = Dumps(@event) })).Result == true)
            {
                tepHits.Add(@case);
            }
        }

        Ensure(tepHits.SetEquals(want), $"TestEventPattern matched {Repr(Sorted(tepHits))}, expected {Repr(Sorted(want))}");

        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                .. Cases.Select(c => new PutEventsRequestEntry
                {
                    Source = source,
                    DetailType = "CidrProbe",
                    EventBusName = sink.Bus,
                    Detail = Dumps(new JsonObject { ["case"] = c.Case, ["ip"] = c.Text }),
                }),
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents refused entries: {EntriesRepr(sent)}");

        // The addresses inside the block are the positive control; after they arrive the queue is
        // read for three times their latency so a late delivery of an outside address is caught.
        var seen = await EventsSingleRuleSink.Collect(ctx, sink, want, got => $"only {Repr(got)} of the inside cases {Repr(Sorted(want))} arrived");

        var stray = Sorted(seen.Except(want));
        Ensure(stray.Count == 0, $"addresses outside {Block} were delivered: {Repr(stray)}");
        Ensure(seen.SetEquals(want), $"the queue received {Repr(Sorted(seen))}, expected {Repr(Sorted(want))}");
    }
}
