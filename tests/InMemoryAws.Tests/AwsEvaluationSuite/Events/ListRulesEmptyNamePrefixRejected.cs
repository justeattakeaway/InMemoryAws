// Translated from behavioral/events/check_list_rules_empty_name_prefix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-rules-empty-name-prefix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListRulesEmptyNamePrefixRejected
{
    private const string Check = "list-rules-empty-name-prefix-rejected";

    private static readonly HashSet<string> PrefixMessages =
    [
        "2 validation errors detected: " +
        "Value '' at 'namePrefix' failed to satisfy constraint: Member must have length greater than or equal to 1; " +
        @"Value '' at 'namePrefix' failed to satisfy constraint: Member must satisfy regular expression pattern: [\.\-_A-Za-z0-9]+",
        "2 validation errors detected: " +
        @"Value '' at 'namePrefix' failed to satisfy constraint: Member must satisfy regular expression pattern: [\.\-_A-Za-z0-9]+; " +
        "Value '' at 'namePrefix' failed to satisfy constraint: Member must have length greater than or equal to 1",
    ];

    // A field, not a literal: the SDK's analyzer refuses an empty literal prefix (boto3's parameter_validation=False).
    private static readonly string EmptyPrefix = string.Empty;

    /// <summary>
    /// ListRules refuses an empty NamePrefix as both too short and off-pattern, naming the two
    /// violated constraints, while a one-character prefix still lists the bus's rule.
    /// </summary>
    [Test]
    [DisplayName("events.list-rules-empty-name-prefix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-behav-evlr-bus-");
        var rule = FidelityContext.UniqueName("sim2real-behav-evlr-rule-");

        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.behav.list-prefix") }),
            State = RuleState.DISABLED,
        });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var (code, message) = await Refusal(() => events.ListRulesAsync(new ListRulesRequest { EventBusName = bus, NamePrefix = EmptyPrefix }));
        Ensure(code == "ValidationException", $"an empty NamePrefix was refused with {Repr(code)}");
        Ensure(message is not null && PrefixMessages.Contains(message), $"refusal message was {Repr(message)}");

        var shortest = await RuleNames(ctx, bus, rule[..1]);
        Ensure(shortest.SequenceEqual([rule]), $"a one-character prefix listed {Repr(shortest)}");
        var full = await RuleNames(ctx, bus, rule);
        Ensure(full.SequenceEqual([rule]), $"the full rule name as a prefix listed {Repr(full)}");
    }

    private static async Task<List<string>> RuleNames(FidelityContext ctx, string bus, string namePrefix)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await ctx.Events.ListRulesAsync(new ListRulesRequest { EventBusName = bus, NamePrefix = namePrefix, NextToken = token });
            names.AddRange((page.Rules ?? []).Select(r => r.Name));
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return Sorted(names);
    }
}
