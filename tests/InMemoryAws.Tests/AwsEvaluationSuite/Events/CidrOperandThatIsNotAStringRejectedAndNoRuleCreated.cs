// Translated from behavioral/events/check_cidr_operand_that_is_not_a_string_rejected_and_no_rule_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperandRefusals;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.cidr-operand-that-is-not-a-string-rejected-and-no-rule-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class CidrOperandThatIsNotAStringRejectedAndNoRuleCreated
{
    private const string Check = "cidr-operand-that-is-not-a-string-rejected-and-no-rule-created";
    private const string Op = "cidr";
    private const string Field = "sourceIp";

    // AWS words a non-string cidr operand with the prefix matcher's reason.
    private const string Reason = "prefix match pattern must be a string";

    // operand, then the offset from its first character to the column the parser reports
    private static readonly (string Operand, int Past)[] Refused =
    [
        ("null", 4),
        ("true", 4),
        ("24", 2),
        ("""["10.1.0.0/16"]""", 1),
        ("{}", 1),
    ];

    // field value -> whether the string block "10.1.0.0/16" admits it
    private static readonly (string Value, bool Want)[] Verdicts =
    [
        ("\"10.1.200.3\"", true),
        ("\"10.2.0.1\"", false),
        ("""["192.0.2.1", "10.1.0.9"]""", true),
        ("\"ten.one\"", false),
        ("null", false),
    ];

    /// <summary>
    /// A cidr operand of null, boolean, number, array or object is refused by PutRule and
    /// TestEventPattern and makes no rule; the string block admits only addresses inside it.
    /// </summary>
    [Test]
    [DisplayName("events.cidr-operand-that-is-not-a-string-rejected-and-no-rule-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-cidr-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        for (var idx = 0; idx < Refused.Length; idx++)
        {
            var (operandJson, past) = Refused[idx];
            var operand = JsonNode.Parse(operandJson);
            var body = Pattern(Field, Op, operand);
            var rule = $"{bus}-n{idx}";
            var text = Message(body, Op, operand, Reason, past);
            var (code, msg) = await ErrorOf(
                () => ev.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED }),
                () => ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus })));
            Ensure(code == "InvalidEventPatternException", $"PutRule of {body} was refused with {Repr(code)}");
            Ensure(msg == text, $"PutRule of {body} said {Repr(msg)}; expected {Repr(text)}");
            (code, msg) = await ErrorOf(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }), () => { });
            Ensure(code == "ResourceNotFoundException", $"rule {Repr(rule)} after its refusal: {Repr(code)}");
            Ensure(msg is not null && msg.Contains(rule, StringComparison.Ordinal), $"reading the refused rule {Repr(rule)} said {Repr(msg)}, not naming it");
            (code, msg) = await ErrorOf(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Event(ctx, new JsonObject { [Field] = "10.1.0.1" }) }),
                () => { });
            Ensure(code == "InvalidEventPatternException", $"TestEventPattern of {body} gave {Repr(code)}");
            Ensure(msg == text, $"TestEventPattern of {body} said {Repr(msg)}; expected {Repr(text)}");
        }

        var block = Pattern(Field, Op, "10.1.0.0/16");
        var blockRule = $"{bus}-block";
        await ev.PutRuleAsync(new PutRuleRequest { Name = blockRule, EventBusName = bus, EventPattern = block, State = RuleState.DISABLED });
        ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = blockRule, EventBusName = bus }));
        var saved = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = blockRule, EventBusName = bus })).EventPattern;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(saved), JsonNode.Parse(block)), $"the rule saved {Repr(saved)}, not {Repr(block)}");
        var verdicts = new List<KeyValuePair<string, bool?>>();
        foreach (var (value, _) in Verdicts)
        {
            var result = (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = saved, Event = Event(ctx, new JsonObject { [Field] = JsonNode.Parse(value) }) })).Result;
            verdicts.Add(new(Key(value), result));
        }

        var wanted = Verdicts.Select(v => new KeyValuePair<string, bool?>(Key(v.Value), v.Want)).ToList();
        Ensure(verdicts.SequenceEqual(wanted), $"the saved cidr pattern decided {ReprVerdicts(verdicts)}, expected {ReprVerdicts(wanted)}");
    }

    private static string Event(FidelityContext ctx, JsonNode detail) =>
        EventsOperandRefusals.Event(ctx, "c18f5a3b-2d6e-4b9a-a0f7-6e4d3c2b1a09", "ConnectionOpened", "sim2real.network", "2026-06-04T21:15:00Z", detail);

    /// <summary><c>call</c>'s error as (code, message); an accepted call runs <paramref name="whenAccepted"/> and fails.</summary>
    private static Task<(string? Code, string? Message)> ErrorOf<T>(Func<Task<T>> call, Action whenAccepted)
        where T : Amazon.Runtime.AmazonWebServiceResponse =>
        Refusal(call, whenAccepted, answer => $"the request was accepted where a refusal was expected: {answer}");
}
