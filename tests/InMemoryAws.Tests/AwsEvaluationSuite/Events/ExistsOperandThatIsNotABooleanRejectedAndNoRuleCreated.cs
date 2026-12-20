// Translated from behavioral/events/check_exists_operand_that_is_not_a_boolean_rejected_and_no_rule_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperandRefusals;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.exists-operand-that-is-not-a-boolean-rejected-and-no-rule-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class ExistsOperandThatIsNotABooleanRejectedAndNoRuleCreated
{
    private const string Check = "exists-operand-that-is-not-a-boolean-rejected-and-no-rule-created";
    private const string Op = "exists";
    private const string Field = "coupon";
    private const string Reason = "exists match pattern must be either true or false.";

    // refused operand, and the step from its first character to the reported column
    private static readonly (string Operand, int Past)[] Refused =
    [
        ("null", 4),
        ("1", 1),
        ("0", 1),
        ("[true]", 1),
        ("{}", 1),
    ];

    // detail of the event -> verdict of {"exists": true}; {"exists": false} decides the opposite
    private static readonly (string Detail, bool Present)[] Presence =
    [
        ("""{"coupon": "SPRING"}""", true),
        ("""{"coupon": 0}""", true),
        ("""{"coupon": null}""", true),
        ("""{"coupon": ["a"]}""", true),
        ("""{"coupon": []}""", false),
        ("""{"coupon": {"code": "SPRING"}}""", false),
        ("""{"other": "SPRING"}""", false),
    ];

    /// <summary>
    /// An exists operand of null, 1, 0, an array or an object is refused by PutRule and
    /// TestEventPattern with no rule created; the boolean operands split events by leaf presence.
    /// </summary>
    [Test]
    [DisplayName("events.exists-operand-that-is-not-a-boolean-rejected-and-no-rule-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-exs-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        for (var j = 0; j < Refused.Length; j++)
        {
            var (operandJson, past) = Refused[j];
            var operand = JsonNode.Parse(operandJson);
            var body = Pattern(Field, Op, operand);
            var rule = $"{bus}-bad{j}";
            var said = Message(body, Op, operand, Reason, past);
            var (code, msg) = await Attempt(
                () => ev.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED }),
                () => ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus })));
            Ensure(code == "InvalidEventPatternException", $"PutRule {body} gave {Repr(code)}");
            Ensure(msg == said, $"PutRule {body} said {Repr(msg)}; expected {Repr(said)}");
            (code, msg) = await Attempt(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }), () => { });
            Ensure(code == "ResourceNotFoundException", $"rule {Repr(rule)} refused at PutRule gave {Repr(code)}");
            Ensure(msg is not null && msg.Contains(rule, StringComparison.Ordinal), $"rule {Repr(rule)}, refused at PutRule, reads back as {Repr(msg)}");
            (code, msg) = await Attempt(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Event(ctx, new JsonObject { [Field] = "SPRING" }) }),
                () => { });
            Ensure(code == "InvalidEventPatternException", $"TestEventPattern {body} gave {Repr(code)}");
            Ensure(msg == said, $"TestEventPattern {body} said {Repr(msg)}; expected {Repr(said)}");
        }

        var stored = new Dictionary<bool, string>();
        foreach (var flag in new[] { true, false })
        {
            var body = Pattern(Field, Op, flag);
            var rule = $"{bus}-{(flag ? "true" : "false")}";
            await ev.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED });
            ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }));
            stored[flag] = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus })).EventPattern;
            Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored[flag]), JsonNode.Parse(body)), $"rule {Repr(rule)} stored {Repr(stored[flag])}, sent {Repr(body)}");
        }

        foreach (var (detail, present) in Presence)
        {
            var @event = Event(ctx, JsonNode.Parse(detail)!);
            var yes = (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = stored[true], Event = @event })).Result;
            var no = (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = stored[false], Event = @event })).Result;
            Ensure(
                yes == present && no == !present,
                $"detail {Repr(JsonNode.Parse(detail))}: exists true/false gave {Repr((yes, no))}, expected {Repr((present, !present))}");
        }
    }

    private static string Event(FidelityContext ctx, JsonNode detail) =>
        EventsOperandRefusals.Event(ctx, "e4b7c2a1-9d3f-4c6e-8b5a-1f0e2d3c4b6a", "CheckoutCompleted", "sim2real.shop", "2026-07-05T10:05:00Z", detail);

    /// <summary>(code, message) of the refusal; a call that succeeds runs <paramref name="accepted"/> and fails the check.</summary>
    private static Task<(string? Code, string? Message)> Attempt<T>(Func<Task<T>> call, Action accepted)
        where T : Amazon.Runtime.AmazonWebServiceResponse =>
        Refusal(call, accepted, reply => $"expected the request to be refused; it returned {reply}");
}
