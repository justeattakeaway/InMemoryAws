// Translated from behavioral/events/check_test_event_pattern_equals_ignore_case_matches_source_resources_and_or_branches.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.test-event-pattern-equals-ignore-case-matches-source-resources-and-or-branches</summary>
[Category("AwsEvaluationSuite")]
public sealed class TestEventPatternEqualsIgnoreCaseMatchesSourceResourcesAndOrBranches
{
    private const string ArchiveArn = "arn:aws:s3:::example-ledger-archive/Quarter-Four";

    /// <summary>
    /// `equals-ignore-case` matches a differently cased `source`, one element of `resources`,
    /// either operand of a two-operand list, a deep detail leaf and one `$or` branch.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.test-event-pattern-equals-ignore-case-matches-source-resources-and-or-branches")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        Task<bool> Judge(string pattern, string source = "example.ledger", string[]? resources = null, string? detail = null) =>
            JudgeEvent(events, ctx.Region, Parse(pattern), source, resources, detail);

        var bySource = """{"source": [{"equals-ignore-case": "EXAMPLE.Ledger"}]}""";
        var got = await Judge(bySource, source: "example.ledger");
        Ensure(got, $"equals-ignore-case on source gave {Repr(got)} for 'example.ledger'");

        // Legal neighbour: the plain string operand on the same field holds to the exact casing.
        var exact = """{"source": ["EXAMPLE.Ledger"]}""";
        var gotExact = await Judge(exact, source: "example.ledger");
        Ensure(!gotExact, $"the exact operand 'EXAMPLE.Ledger' gave {Repr(gotExact)} for 'example.ledger'");

        var byResource = Dumps(new JsonObject { ["resources"] = new JsonArray(new JsonObject { ["equals-ignore-case"] = ArchiveArn.ToUpperInvariant() }) });
        got = await Judge(byResource, resources: ["arn:aws:s3:::example-other", ArchiveArn]);
        Ensure(got, $"equals-ignore-case on one resources element gave {Repr(got)}");

        var two = """{"detail": {"stage": [{"equals-ignore-case": "draft"}, {"equals-ignore-case": "Posted"}]}}""";
        var gotTwo = new Dictionary<string, object?>();
        foreach (var v in new[] { "DRAFT", "posted", "voided" })
        {
            gotTwo[v] = await Judge(two, detail: Dumps(new JsonObject { ["stage"] = v }));
        }

        var wantTwo = new Dictionary<string, object?> { ["DRAFT"] = true, ["posted"] = true, ["voided"] = false };
        Ensure(gotTwo.All(kv => Equals(kv.Value, wantTwo[kv.Key])), $"two equals-ignore-case operands gave {Repr(gotTwo)}, want {Repr(wantTwo)}");

        var deep = """{"detail": {"entry": {"meta": {"currency": [{"equals-ignore-case": "eur"}]}}}}""";
        got = await Judge(deep, detail: """{"entry": {"meta": {"currency": "EuR"}}}""");
        Ensure(got, $"equals-ignore-case on a nested leaf gave {Repr(got)} for 'EuR'");

        var either = """{"detail": {"$or": [{"region-code": [{"equals-ignore-case": "north"}]}, {"desk": [{"equals-ignore-case": "Treasury"}]}]}}""";
        var gotOr = new Dictionary<string, object?>
        {
            ["second"] = await Judge(either, detail: """{"region-code": "south", "desk": "TREASURY"}"""),
            ["first"] = await Judge(either, detail: """{"region-code": "North", "desk": "audit"}"""),
            ["neither"] = await Judge(either, detail: """{"region-code": "south", "desk": "audit"}"""),
        };
        var wantOr = new Dictionary<string, object?> { ["second"] = true, ["first"] = true, ["neither"] = false };
        Ensure(gotOr.All(kv => Equals(kv.Value, wantOr[kv.Key])), $"$or of equals-ignore-case gave {Repr(gotOr)}, want {Repr(wantOr)}");
    }

    /// <summary>Result of TestEventPattern for one envelope built from the given fields.</summary>
    private static async Task<bool> JudgeEvent(AmazonEventBridgeClient events, string region, JsonObject pattern, string source, string[]? resources, string? detail)
    {
        var @event = new JsonObject
        {
            ["id"] = "3f1e2d4c-5b6a-4978-8a9b-c0d1e2f3a4b5",
            ["source"] = source,
            ["detail-type"] = "Ledger Entry",
            ["account"] = "111122223333",
            ["region"] = region,
            ["time"] = "2025-02-03T04:05:06Z",
            ["resources"] = new JsonArray([.. (resources ?? []).Select(r => (JsonNode?)r)]),
            ["detail"] = detail is null ? new JsonObject() : JsonNode.Parse(detail),
        };
        var @out = await events.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Dumps(pattern), Event = Dumps(@event) });
        Ensure(@out.Result is not null, $"Result is not a boolean: {Repr(@out.Result)}");
        return @out.Result.Value;
    }
}
