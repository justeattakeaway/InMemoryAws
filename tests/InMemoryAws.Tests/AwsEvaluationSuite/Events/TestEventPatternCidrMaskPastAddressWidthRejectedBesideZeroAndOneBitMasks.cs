// Translated from behavioral/events/check_test_event_pattern_cidr_mask_past_address_width_rejected_beside_zero_and_one_bit_masks.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Net;
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-cidr-mask-past-address-width-rejected-beside-zero-and-one-bit-masks</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternCidrMaskPastAddressWidthRejectedBesideZeroAndOneBitMasks
{
    private const string Prefix = "Event pattern is not valid. Reason: ";

    // (mask, its sibling under one bit less, addresses spanning both halves of that shorter block)
    private static readonly (string Low, string High, string[] Addresses)[] Halves =
    [
        ("8000::/1", "::/1", ["8000::", "ffff:ffff::1", "7fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff", "2001:db8::1"]),
        ("10.0.0.0/31", "10.0.0.2/31", ["10.0.0.0", "10.0.0.1", "10.0.0.2", "10.0.0.3"]),
        ("2001:db8::/127", "2001:db8::2/127", ["2001:db8::", "2001:db8::1", "2001:db8::2", "2001:db8::3"]),
    ];

    // Each /0 mask with addresses it matches, one of them from the other family.
    private static readonly (string Zero, string[] Addresses)[] Zero =
    [
        ("0.0.0.0/0", ["203.0.113.77", "0.0.0.0", "192.168.255.255", "2001:db8::9"]),
        ("::/0", ["2001:db8:ffff::1", "::", "192.0.2.10"]),
    ];

    // (masks at and past the address width, refusal reason, the longest accepted mask, an address
    // it holds, the next address, which it does not)
    private static readonly (string[] Refused, string Reason, string Neighbour, string Inside, string Outside)[] TooLong =
    [
        (["10.0.0.0/32", "10.0.0.0/33"], "IPv4 mask bits must be < 32", "10.0.0.0/31", "10.0.0.1", "10.0.0.2"),
        (["2001:db8::/128", "2001:db8::/129"], "IPv6 mask bits must be < 128", "2001:db8::/127", "2001:db8::1", "2001:db8::2"),
    ];

    /// <summary>
    /// A cidr mask as long as the address width or longer is refused per family while the mask one
    /// bit shorter matches; two sibling masks partition their shorter block, and /0 spans both families.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-cidr-mask-past-address-width-rejected-beside-zero-and-one-bit-masks")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;

        async Task<bool?> Matches(string operand, string address) =>
            (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Pattern(operand), Event = Envelope(ctx, address) })).Result;

        var (notPartitioned, offArithmetic) = (new List<object?>(), new List<object?>());
        foreach (var (low, high, addresses) in Halves)
        {
            foreach (var address in addresses)
            {
                var got = (await Matches(low, address), await Matches(high, address));
                if (got.Item1 == got.Item2)
                {
                    notPartitioned.Add((low, high, address, got));
                }

                var ip = IPAddress.Parse(address);
                var want = ((bool?)IPNetwork.Parse(low).Contains(ip), (bool?)IPNetwork.Parse(high).Contains(ip));
                if (got != want)
                {
                    offArithmetic.Add((low, high, address, got, want));
                }
            }
        }

        Ensure(notPartitioned.Count == 0, $"(mask, sibling, address, verdicts) where the siblings do not split the block: {Repr(notPartitioned)}");
        Ensure(offArithmetic.Count == 0, $"(mask, sibling, address, got, prefix arithmetic) verdicts: {Repr(offArithmetic)}");

        var unmatched = new List<object?>();
        foreach (var (zero, addresses) in Zero)
        {
            foreach (var address in addresses)
            {
                if (await Matches(zero, address) != true)
                {
                    unmatched.Add((zero, address));
                }
            }
        }

        Ensure(unmatched.Count == 0, $"(/0 mask, address) pairs that did not match: {Repr(unmatched)}");

        foreach (var (refused, reason, neighbour, inside, outside) in TooLong)
        {
            var held = (await Matches(neighbour, inside), await Matches(neighbour, outside));
            Ensure(held == (true, false), $"cidr {Repr(neighbour)} answered {Repr(held)} for ({Repr(inside)}, {Repr(outside)}), expected (True, False)");
            var expected = ("InvalidEventPatternException", Prefix + reason);
            foreach (var operand in refused)
            {
                var got = await Refusal(
                    () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Pattern(operand), Event = Envelope(ctx, inside) }),
                    r => $"the call was expected to be refused but returned {r}");
                Ensure(got == expected, $"cidr {Repr(operand)} answered {Repr(got)}, expected {Repr(expected)}");
            }
        }
    }

    private static string Envelope(FidelityContext ctx, string address) => Dumps(new JsonObject
    {
        ["id"] = "0d9a3c1e-5b7f-4e2a-9c60-2f4b8a1d7e35",
        ["version"] = "0",
        ["detail-type"] = "Peer Connected",
        ["source"] = "example.network",
        ["account"] = ctx.Account,
        ["time"] = "2024-03-09T12:00:00Z",
        ["region"] = ctx.Region,
        ["resources"] = new JsonArray(),
        ["detail"] = new JsonObject { ["peer"] = address },
    });

    private static string Pattern(string operand) =>
        Dumps(new JsonObject { ["detail"] = new JsonObject { ["peer"] = new JsonArray(new JsonObject { ["cidr"] = operand }) } });
}
