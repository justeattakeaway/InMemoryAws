// Translated from behavioral/events/check_test_event_pattern_cidr_misses_addresses_beside_an_ipv6_prefix.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-cidr-misses-addresses-beside-an-ipv6-prefix</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternCidrMissesAddressesBesideAnIpv6Prefix
{
    private const string Prefix = "2001:db8:42:a00::/56";

    /// <summary>
    /// An IPv6 `cidr` operand misses the addresses just below and above its prefix, the same
    /// prefix bits under a sibling /56, and an IPv4-mapped form, while its first and last match.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-cidr-misses-addresses-beside-an-ipv6-prefix")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // ipaddress's str() of the first address, first + 0xABCD and the last address of the /56.
        string[] neighbours = ["2001:db8:42:a00::", "2001:db8:42:a00::abcd", "2001:db8:42:aff:ffff:ffff:ffff:ffff"];
        // .exploded of first - 1, last + 1, the sibling /56's first + 5, and ::ffff:198.51.100.7.
        string[] misses =
        [
            "2001:0db8:0042:09ff:ffff:ffff:ffff:ffff",
            "2001:0db8:0042:0b00:0000:0000:0000:0000",
            "2001:0db8:0042:0b00:0000:0000:0000:0005",
            "0000:0000:0000:0000:0000:ffff:c633:6407",
        ];

        var pattern = new JsonObject { ["detail"] = new JsonObject { ["peer"] = new JsonArray(new JsonObject { ["cidr"] = Prefix }) } };
        var gotIn = new Dictionary<string, bool>();
        foreach (var a in neighbours)
        {
            gotIn[a] = await Verdict(ctx, pattern, a);
        }

        Ensure(gotIn.Values.All(v => v), $"cidr {Prefix} must match each address inside, got {Repr(gotIn)}");
        var gotOut = new Dictionary<string, bool>();
        foreach (var a in misses)
        {
            gotOut[a] = await Verdict(ctx, pattern, a);
        }

        var matched = Sorted(gotOut.Where(kv => kv.Value).Select(kv => kv.Key));
        Ensure(matched.Count == 0, $"cidr {Prefix} matched addresses outside it: {Repr(matched)}");
    }

    /// <summary>TestEventPattern's Result for an event whose detail carries `peer = value`.</summary>
    private static Task<bool> Verdict(FidelityContext ctx, JsonObject pattern, string value) =>
        EventsFidelity.Verdict(ctx, pattern, new JsonObject
        {
            ["id"] = "9c8b7a6f-5e4d-4c3b-a291-807f6e5d4c3b",
            ["source"] = "example.vpn",
            ["detail-type"] = "Tunnel Up",
            ["account"] = "111122223333",
            ["region"] = "us-west-2",
            ["time"] = "2024-11-12T13:14:15Z",
            ["resources"] = new JsonArray(),
            ["detail"] = new JsonObject { ["peer"] = value },
        });
}
