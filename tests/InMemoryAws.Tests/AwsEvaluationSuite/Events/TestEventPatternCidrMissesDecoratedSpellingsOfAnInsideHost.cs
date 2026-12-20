// Translated from behavioral/events/check_test_event_pattern_cidr_misses_decorated_spellings_of_an_inside_host.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-cidr-misses-decorated-spellings-of-an-inside-host</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternCidrMissesDecoratedSpellingsOfAnInsideHost
{
    private const string Block = "198.51.100.0/24";
    private const string Host = "198.51.100.23";
    private const string Pair = "203.0.113.8/31";

    /// <summary>
    /// A `cidr` operand misses an inside host written with a port, a prefix length, padding or
    /// a truncated form; a /32 operand is refused while a /31 holds just its two hosts.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-cidr-misses-decorated-spellings-of-an-inside-host")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        Ensure(IPNetwork.Parse(Block).Contains(IPAddress.Parse(Host)), $"setup: {Host} not in {Block}");
        var block = Cidr(Block);

        // Legal neighbour: the plain dotted-quad spelling of the same host matches.
        var control = await Judge(events, ctx.Region, block, Host);
        Ensure(control, $"cidr {Block} gave {Repr(control)} for the plain host {Host}");
        var decorated = new Dictionary<string, string>
        {
            ["with-port"] = $"{Host}:443",
            ["with-prefix-length"] = $"{Host}/32",
            ["leading-space"] = $" {Host}",
            ["trailing-space"] = $"{Host} ",
            ["three-octets"] = "198.51.100",
            ["bracketed"] = $"[{Host}]",
        };
        var got = new Dictionary<string, object?>();
        foreach (var (name, value) in decorated)
        {
            got[name] = await Judge(events, ctx.Region, block, value);
        }

        var matched = Sorted(got.Where(kv => kv.Value is true).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"cidr {Block} matched decorated spellings {Repr(matched)}; verdicts {Repr(got)}");

        // A /32 operand is refused; its legal neighbour /31 is accepted and holds exactly two hosts.
        var refused = Cidr("203.0.113.9/32");
        var gotRefusal = await Refusal(
            () => Test(events, ctx.Region, refused, "203.0.113.9"),
            result => $"expected the pattern to be refused, but TestEventPattern gave {result}");
        var wantRefusal = ("InvalidEventPatternException", "Event pattern is not valid. Reason: IPv4 mask bits must be < 32");
        Ensure(gotRefusal == wantRefusal, $"a /32 operand gave {Repr(gotRefusal)}, want {Repr(wantRefusal)}");
        var pair = IPNetwork.Parse(Pair);
        var first = pair.BaseAddress.GetAddressBytes();
        var probes = new[] { -1, 0, 1, 2 }.Select(d => Offset(first, d)).ToList();
        var hostPair = Cidr(Pair);
        var gotPair = new Dictionary<string, object?>();
        var wantPair = new Dictionary<string, object?>();
        foreach (var a in probes)
        {
            gotPair[a.ToString()] = await Judge(events, ctx.Region, hostPair, a.ToString());
            wantPair[a.ToString()] = pair.Contains(a);
        }

        Ensure(gotPair.All(kv => Equals(kv.Value, wantPair[kv.Key])), $"cidr {Pair} verdicts {Repr(gotPair)}, expected {Repr(wantPair)}");
    }

    private static JsonObject Cidr(string operand) =>
        new() { ["detail"] = new JsonObject { ["client"] = new JsonArray(new JsonObject { ["cidr"] = operand }) } };

    private static IPAddress Offset(byte[] address, int delta)
    {
        var value = (uint)((address[0] << 24) | (address[1] << 16) | (address[2] << 8) | address[3]);
        value = (uint)(value + delta);
        return new IPAddress(new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value });
    }

    /// <summary>Result of TestEventPattern for an event whose detail.client is <paramref name="value"/>.</summary>
    private static async Task<bool> Judge(AmazonEventBridgeClient events, string region, JsonObject pattern, string value)
    {
        var @out = await Test(events, region, pattern, value);
        Ensure(@out.Result is not null, $"Result is not a boolean: {Repr(@out.Result)}");
        return @out.Result.Value;
    }

    private static Task<TestEventPatternResponse> Test(AmazonEventBridgeClient events, string region, JsonObject pattern, string value)
    {
        var @event = new JsonObject
        {
            ["id"] = "c4d5e6f7-a8b9-4c0d-9e1f-2a3b4c5d6e7f",
            ["source"] = "example.gateway",
            ["detail-type"] = "Session Opened",
            ["account"] = "111122223333",
            ["region"] = region,
            ["time"] = "2025-04-05T06:07:08Z",
            ["resources"] = new JsonArray(),
            ["detail"] = new JsonObject { ["client"] = value },
        };
        return events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(pattern), Event = Dumps(@event) });
    }
}
