// Translated from behavioral/events/check_put_rule_and_create_archive_or_patterns_over_one_thousand_combinations_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.put-rule-and-create-archive-or-patterns-over-one-thousand-combinations-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutRuleAndCreateArchiveOrPatternsOverOneThousandCombinationsRejected
{
    private const string Check = "put-rule-and-create-archive-or-patterns-over-one-thousand-combinations-rejected";

    private static readonly (string? Code, string? Message) TooMany = (
        "InvalidEventPatternException",
        "Event pattern is not valid. Reason: Or operator is producing over 1000 rule combinations");

    /// <summary>
    /// PutRule and CreateArchive accept a pattern whose `$or` arrays multiply to 1000 combinations
    /// and refuse one at 1100, storing no rule or archive and leaving an existing rule's pattern as is.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events.put-rule-and-create-archive-or-patterns-over-one-thousand-combinations-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var source = FidelityContext.UniqueName("sim2real.orcombo.");
        var atLimit = ThreeWayOr(source, 10, 10, 10);
        var pastLimit = Dumps(ThreeWayOr(source, 10, 10, 11));
        Ensure(pastLimit.Length < 2048, "the refused pattern must stay under the size bound");

        var (bus, busArn) = await CreateBus(ctx, "sim2real-orcombo-bus-", Check);

        // The neighbour at the bound: a rule holding exactly 1000 combinations is stored as sent.
        var kept = FidelityContext.UniqueName("sim2real-orcombo-kept-");
        await events.PutRuleAsync(new PutRuleRequest { Name = kept, EventBusName = bus, EventPattern = Dumps(atLimit), Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = kept, EventBusName = bus }), NotFound));
        var stored = Parse((await events.DescribeRuleAsync(new DescribeRuleRequest { Name = kept, EventBusName = bus })).EventPattern);
        Ensure(JsonNode.DeepEquals(stored, atLimit), $"the 1000-combination rule was stored as {Repr(stored)}");

        // A new rule past the bound is refused and never created.
        var fresh = FidelityContext.UniqueName("sim2real-orcombo-new-");
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = fresh, EventBusName = bus }), NotFound));
        var got = await Refused(() => events.PutRuleAsync(new PutRuleRequest { Name = fresh, EventBusName = bus, EventPattern = pastLimit }));
        Ensure(got == TooMany, $"PutRule with 1100 combinations returned {Repr(got)}");
        var missing = await Refused(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = fresh, EventBusName = bus }));
        Ensure(
            missing == ("ResourceNotFoundException", $"Rule {fresh} does not exist on EventBus {bus}."),
            $"reading the refused rule returned {Repr(missing)}");

        // Replacing the stored rule's pattern past the bound is refused; the rule keeps its pattern.
        got = await Refused(() => events.PutRuleAsync(new PutRuleRequest { Name = kept, EventBusName = bus, EventPattern = pastLimit }));
        Ensure(got == TooMany, $"PutRule replacing a pattern with 1100 combinations returned {Repr(got)}");
        var after = Parse((await events.DescribeRuleAsync(new DescribeRuleRequest { Name = kept, EventBusName = bus })).EventPattern);
        Ensure(JsonNode.DeepEquals(after, atLimit), $"after the refused update the rule holds {Repr(after)}");

        // The archive surface draws the same line.
        var archived = FidelityContext.UniqueName("sim2real-orcombo-arc-");
        await events.CreateArchiveAsync(new CreateArchiveRequest { ArchiveName = archived, EventSourceArn = busArn, EventPattern = Dumps(atLimit), RetentionDays = 1 });
        ctx.OnCleanup(Teardown(() => events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = archived }), NotFound));
        var held = Parse((await events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = archived })).EventPattern);
        Ensure(JsonNode.DeepEquals(held, atLimit), $"the 1000-combination archive holds {Repr(held)}");

        var refusedArchive = FidelityContext.UniqueName("sim2real-orcombo-noarc-");
        ctx.OnCleanup(Teardown(() => events.DeleteArchiveAsync(new DeleteArchiveRequest { ArchiveName = refusedArchive }), NotFound));
        got = await Refused(() => events.CreateArchiveAsync(new CreateArchiveRequest
        {
            ArchiveName = refusedArchive, EventSourceArn = busArn, EventPattern = pastLimit, RetentionDays = 1,
        }));
        Ensure(got == TooMany, $"CreateArchive with 1100 combinations returned {Repr(got)}");
        var absent = await Refused(() => events.DescribeArchiveAsync(new DescribeArchiveRequest { ArchiveName = refusedArchive }));
        Ensure(
            absent == ("ResourceNotFoundException", $"Archive {refusedArchive} does not exist."),
            $"reading the refused archive returned {Repr(absent)}");
    }

    private static Task<(string? Code, string? Message)> Refused<T>(Func<Task<T>> call)
        where T : class =>
        Refusal(call, answer => $"the request was accepted, but AWS refuses it: {answer}");

    /// <summary>A pattern whose three nested `$or` arrays yield colours * sizes * shapes combinations.</summary>
    private static JsonObject ThreeWayOr(string source, int colours, int sizes, int shapes) => new()
    {
        ["source"] = new JsonArray(source),
        ["detail"] = new JsonObject
        {
            ["$or"] = Alternatives("colour", "c", colours),
            ["dims"] = new JsonObject
            {
                ["$or"] = Alternatives("size", "s", sizes),
                ["form"] = new JsonObject { ["$or"] = Alternatives("shape", "p", shapes) },
            },
        },
    };

    private static JsonArray Alternatives(string field, string letter, int count) =>
        new([.. Enumerable.Range(0, count).Select(i => (JsonNode)new JsonObject { [field] = new JsonArray($"{letter}{i}") })]);
}
