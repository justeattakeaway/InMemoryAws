// Translated from behavioral/events/check_delete_rule_name_over_64_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.delete-rule-name-over-64-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteRuleNameOver64CharsRejected
{
    private const string Check = "delete-rule-name-over-64-chars-rejected";

    // A field, not a literal: the SDK's analyzer refuses an empty literal name (boto3's parameter_validation=False).
    private static readonly string EmptyName = string.Empty;

    /// <summary>
    /// DeleteRule refuses a 65-character and an empty name without touching the 64-character rule
    /// the long name extends; that rule then deletes by its own name and is gone afterwards.
    /// </summary>
    [Test]
    [DisplayName("events.delete-rule-name-over-64-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;

        var bus = FidelityContext.UniqueName("sim2real-delbus-");
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var @base = FidelityContext.UniqueName("sim2real-delrule-");
        var rule = (@base + "-" + new string('r', 64))[..64];
        Ensure(rule.Length == 64, $"rule name has {rule.Length} characters, expected 64");
        await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            State = RuleState.DISABLED,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray("sim2real.delete.bounds") }),
            Tags = Tags(Check),
        });
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));

        var over = rule + "x";
        var got = await Refusal(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = over, EventBusName = bus }));
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{over}' at 'name' failed to satisfy constraint: " +
            "Member must have length less than or equal to 64");
        Ensure(got == want, $"a 65-character rule name answered {Repr(got)}, expected {Repr(want)}");

        var (code, message) = await Refusal(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = EmptyName, EventBusName = bus }));
        // An empty name breaks two constraints; the clause order is not documented, so compare as a set.
        message ??= "";
        var colon = message.IndexOf(": ", StringComparison.Ordinal);
        var header = colon < 0 ? message : message[..colon];
        var body = colon < 0 ? "" : message[(colon + 2)..];
        const string clause = "Value '' at 'name' failed to satisfy constraint: Member must ";
        var wantClauses = new HashSet<string>
        {
            clause + @"satisfy regular expression pattern: [\.\-_A-Za-z0-9]+",
            clause + "have length greater than or equal to 1",
        };
        var clauses = body.Split("; ").ToHashSet();
        Ensure(
            code == "ValidationException" && header == "2 validation errors detected" && clauses.SetEquals(wantClauses),
            $"an empty rule name answered {Repr((code, header, clauses))}, expected {Repr(("ValidationException", "2 validation errors detected", wantClauses))}");

        var kept = await events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus });
        Ensure(
            kept.Name == rule && kept.State == RuleState.DISABLED,
            $"after the refused deletes the rule read back as {Repr(kept.Name)}/{Repr(kept.State?.Value)}");

        await events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus });
        var gone = await Refusal(() => events.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }));
        var wantGone = ("ResourceNotFoundException", $"Rule {rule} does not exist on EventBus {bus}.");
        Ensure(gone == wantGone, $"the deleted rule read back as {Repr(gone)}, expected {Repr(wantGone)}");
    }
}
