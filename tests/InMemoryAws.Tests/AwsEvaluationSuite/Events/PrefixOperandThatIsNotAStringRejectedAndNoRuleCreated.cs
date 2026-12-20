// Translated from behavioral/events/check_prefix_operand_that_is_not_a_string_rejected_and_no_rule_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperandRefusals;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.prefix-operand-that-is-not-a-string-rejected-and-no-rule-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class PrefixOperandThatIsNotAStringRejectedAndNoRuleCreated
{
    private const string Check = "prefix-operand-that-is-not-a-string-rejected-and-no-rule-created";
    private const string Op = "prefix";
    private const string Field = "region";
    private const string NotString = "prefix match pattern must be a string";

    // Each refused operand, the reason, and how far past its first character the parser points.
    private static readonly (string Operand, string Reason, int Past)[] Refused =
    [
        ("10", NotString, 2),
        ("null", NotString, 4),
        ("false", NotString, 5),
        ("""["us-"]""", NotString, 1),
        ("{}", "Prefix expression name not found", 2),
    ];

    // Values of the field and whether the string operand "us-" matches them.
    private static readonly (string Value, bool Want)[] Verdicts =
    [
        ("\"us-west-2\"", true),
        ("\"us-\"", true),
        ("\"US-WEST-2\"", false),
        ("\"eu-us-1\"", false),
        ("""["eu-west-1", "us-east-1"]""", true),
        ("null", false),
    ];

    /// <summary>
    /// A prefix operand that is a number, null, boolean, array or empty object is refused by PutRule
    /// and TestEventPattern and leaves no rule; the string operand matches string starts only.
    /// </summary>
    [Test]
    [DisplayName("events.prefix-operand-that-is-not-a-string-rejected-and-no-rule-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-pfx-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        for (var k = 0; k < Refused.Length; k++)
        {
            var (operandJson, reason, past) = Refused[k];
            var operand = JsonNode.Parse(operandJson);
            var body = Pattern(Field, Op, operand);
            var rule = $"{bus}-x{k}";
            var text = Message(body, Op, operand, reason, past);
            var got = await RefusalOf(
                () => ev.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED }),
                () => ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus })));
            Ensure(got == ("InvalidEventPatternException", text), $"PutRule of {body} answered {Repr(got)}; expected InvalidEventPatternException {Repr(text)}");
            var (code, msg) = await RefusalOf(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }), () => { });
            Ensure(code == "ResourceNotFoundException", $"refused rule {Repr(rule)} gave {Repr(code)}");
            Ensure(msg is not null && msg.Contains(rule, StringComparison.Ordinal), $"a rule {Repr(rule)} whose PutRule was refused reads back as {Repr(msg)}");
            got = await RefusalOf(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Event(ctx, new JsonObject { [Field] = "us-west-2" }) }),
                () => { });
            Ensure(got == ("InvalidEventPatternException", text), $"TestEventPattern of {body} answered {Repr(got)}; expected {Repr(text)}");
        }

        var good = Pattern(Field, Op, "us-");
        var okRule = $"{bus}-ok";
        await ev.PutRuleAsync(new PutRuleRequest { Name = okRule, EventBusName = bus, EventPattern = good, State = RuleState.DISABLED });
        ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = okRule, EventBusName = bus }));
        var held = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = okRule, EventBusName = bus })).EventPattern;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(held), JsonNode.Parse(good)), $"the rule holds {Repr(held)}, not {Repr(good)}");
        var decided = new List<KeyValuePair<string, bool?>>();
        foreach (var (value, _) in Verdicts)
        {
            decided.Add(new(Key(value), (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = held, Event = Event(ctx, new JsonObject { [Field] = JsonNode.Parse(value) }) })).Result));
        }

        var expected = Verdicts.Select(v => new KeyValuePair<string, bool?>(Key(v.Value), v.Want)).ToList();
        Ensure(decided.SequenceEqual(expected), $"the stored prefix pattern decided {ReprVerdicts(decided)}, expected {ReprVerdicts(expected)}");

        // A string operand spelling digits never matches a JSON number that starts with them.
        var digits = (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Pattern(Field, Op, "12"), Event = Event(ctx, new JsonObject { [Field] = 123 }) })).Result;
        Ensure(digits == false, $"prefix \"12\" against the number 123 gave {Repr(digits)}");
    }

    private static string Event(FidelityContext ctx, JsonNode detail) =>
        EventsOperandRefusals.Event(ctx, "3e9b1d70-8c4a-4f2e-b6d1-7a5c9e0f2b48", "SiteRegistered", "sim2real.sites", "2026-05-03T16:45:00Z", detail);

    /// <summary>The error code and message <c>call</c> is refused with; a success calls <paramref name="accepted"/> and fails.</summary>
    private static Task<(string? Code, string? Message)> RefusalOf<T>(Func<Task<T>> call, Action accepted)
        where T : Amazon.Runtime.AmazonWebServiceResponse =>
        Refusal(call, accepted, resp => $"the call should have been refused but returned {resp}");
}
