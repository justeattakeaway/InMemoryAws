// Translated from behavioral/events/check_test_event_pattern_cidr_by_json_type_of_the_event_value.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Net;
using System.Text.Json.Nodes;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-cidr-by-json-type-of-the-event-value</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternCidrByJsonTypeOfTheEventValue
{
    private const string Prefix = "198.51.100.0/25";

    /// <summary>
    /// A `cidr` operand matches a string address inside its prefix and an array holding one, while
    /// a JSON number, a null, a boolean, an object and an all-outside array never match.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-cidr-by-json-type-of-the-event-value")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // ipaddress: the network address plus 17, and the broadcast address (.127) plus 3.
        const string inside = "198.51.100.17";
        const string outside = "198.51.100.130";
        Ensure(InPrefix(inside) && !InPrefix(outside), $"setup: {Repr(inside)} must be inside and {Repr(outside)} outside {Prefix}");
        var pattern = Parse("""{"detail": {"clientIp": [{"cidr": "198.51.100.0/25"}]}}""");
        var insideAsInteger = BitConverter.ToUInt32([.. IPAddress.Parse(inside).GetAddressBytes().Reverse()]);

        // The legal neighbour of every non-string value: the same address as a JSON string.
        (string Label, JsonNode? Value, bool Want)[] cases =
        [
            ("a string address inside the prefix", inside, true),
            ("an array with one element inside the prefix", new JsonArray(outside, inside), true),
            ("a string address outside the prefix", outside, false),
            ("the inside address as its 32-bit integer", insideAsInteger, false),
            ("a JSON null", null, false),
            ("a JSON boolean", true, false),
            ("an object wrapping the inside address", new JsonObject { ["v"] = inside }, false),
            ("an array whose elements are all outside", new JsonArray(outside, "203.0.113.4"), false),
        ];
        var verdicts = new Dictionary<string, bool>();
        foreach (var (label, value, _) in cases)
        {
            verdicts[label] = await Verdict(ctx, pattern, value);
        }

        var wrong = new JsonObject();
        foreach (var (label, value, want) in cases.Where(c => verdicts[c.Label] != c.Want))
        {
            wrong[label] = new JsonObject { ["value"] = value?.DeepClone(), ["expected"] = want, ["got"] = verdicts[label] };
        }

        Ensure(wrong.Count == 0, $"cidr {Prefix} gave the wrong verdict for {Dumps(wrong)}");
    }

    private static bool InPrefix(string address)
    {
        var bytes = IPAddress.Parse(address).GetAddressBytes();
        return bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100 && bytes[3] < 128;
    }

    /// <summary>TestEventPattern's Result for an event whose detail carries `clientIp = value`.</summary>
    private static Task<bool> Verdict(FidelityContext ctx, JsonObject pattern, JsonNode? value) =>
        EventsFidelity.Verdict(ctx, pattern, new JsonObject
        {
            ["id"] = "4f1c3a52-7d0e-4b3a-9c61-0a2b3c4d5e6f",
            ["source"] = "example.network",
            ["detail-type"] = "Connection",
            ["account"] = "111122223333",
            ["region"] = "us-west-2",
            ["time"] = "2024-03-01T12:00:00Z",
            ["resources"] = new JsonArray(),
            ["detail"] = new JsonObject { ["clientIp"] = value?.DeepClone() },
        });
}
