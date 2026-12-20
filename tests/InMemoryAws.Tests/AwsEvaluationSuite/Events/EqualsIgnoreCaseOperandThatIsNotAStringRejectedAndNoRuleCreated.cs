// Translated from behavioral/events/check_equals_ignore_case_operand_that_is_not_a_string_rejected_and_no_rule_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperandRefusals;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.equals-ignore-case-operand-that-is-not-a-string-rejected-and-no-rule-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class EqualsIgnoreCaseOperandThatIsNotAStringRejectedAndNoRuleCreated
{
    private const string Check = "equals-ignore-case-operand-that-is-not-a-string-rejected-and-no-rule-created";
    private const string Op = "equals-ignore-case";
    private const string Field = "customer";
    private const string Reason = "equals-ignore-case match pattern must be a string";

    // (operand, characters past the operand's first character where the parser reports the error)
    private static readonly (string Operand, int Past)[] Refused =
    [
        ("null", 4),
        ("true", 4),
        ("""["ada", "lin"]""", 1),
        ("""{"prefix": "ad"}""", 1),
    ];

    // event value of the field -> verdict of the legal string operand "AdA"
    private static readonly (string Value, bool Want)[] Verdicts =
    [
        ("\"ada\"", true),
        ("\"ADA\"", true),
        ("\"adam\"", false),
        ("""["lin", "aDa"]""", true),
        ("null", false),
        ("""{"name": "ada"}""", false),
    ];

    /// <summary>
    /// An equals-ignore-case operand of null, boolean, array or object is refused by PutRule and
    /// TestEventPattern and creates no rule, while the string operand stores and folds case.
    /// </summary>
    [Test]
    [DisplayName("events.equals-ignore-case-operand-that-is-not-a-string-rejected-and-no-rule-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-eic-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        for (var i = 0; i < Refused.Length; i++)
        {
            var (operandJson, past) = Refused[i];
            var operand = JsonNode.Parse(operandJson);
            var body = Pattern(Field, Op, operand);
            var name = $"{bus}-r{i}";
            var want = Message(body, Op, operand, Reason, past);
            var (code, msg) = await Attempt(
                () => ev.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED }),
                () => ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus })));
            Ensure(code == "InvalidEventPatternException", $"PutRule with {body} gave code {Repr(code)}");
            Ensure(msg == want, $"PutRule with {body} gave message {Repr(msg)}, expected {Repr(want)}");
            (code, msg) = await Attempt(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = name, EventBusName = bus }), () => { });
            Ensure(code == "ResourceNotFoundException", $"after the refused PutRule, DescribeRule {Repr(name)} gave {Repr(code)}");
            Ensure(msg is not null && msg.Contains(name, StringComparison.Ordinal), $"DescribeRule of the refused rule said {Repr(msg)}, not naming it");
            (code, msg) = await Attempt(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Event(ctx, new JsonObject { [Field] = "ada" }) }),
                () => { });
            Ensure(code == "InvalidEventPatternException", $"TestEventPattern with {body} gave code {Repr(code)}");
            Ensure(msg == want, $"TestEventPattern with {body} gave {Repr(msg)}, expected {Repr(want)}");
        }

        // The legal neighbour: the same operator with a string operand.
        var legal = Pattern(Field, Op, "AdA");
        var okName = $"{bus}-ok";
        await ev.PutRuleAsync(new PutRuleRequest { Name = okName, EventBusName = bus, EventPattern = legal, State = RuleState.DISABLED });
        ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = okName, EventBusName = bus }));
        var stored = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = okName, EventBusName = bus })).EventPattern;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(legal)), $"the rule stored {Repr(stored)}, sent {Repr(legal)}");
        var seen = new List<KeyValuePair<string, bool?>>();
        foreach (var (value, _) in Verdicts)
        {
            var res = await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = stored, Event = Event(ctx, new JsonObject { [Field] = JsonNode.Parse(value) }) });
            seen.Add(new(Key(value), res.Result));
        }

        var wantVerdicts = Verdicts.Select(v => new KeyValuePair<string, bool?>(Key(v.Value), v.Want)).ToList();
        Ensure(seen.SequenceEqual(wantVerdicts), $"verdicts of the stored pattern were {ReprVerdicts(seen)}, expected {ReprVerdicts(wantVerdicts)}");

        // A string operand that spells a number does not match the number itself.
        var number = await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = Pattern(Field, Op, "42"), Event = Event(ctx, new JsonObject { [Field] = 42 }) });
        Ensure(number.Result == false, $"operand \"42\" against the number 42 gave {Repr(number.Result)}");
    }

    private static string Event(FidelityContext ctx, JsonNode detail) =>
        EventsOperandRefusals.Event(ctx, "5c0f7a1e-3b2d-4e8f-9a6c-0d1e2f3a4b5c", "CustomerUpdated", "sim2real.crm", "2026-03-01T12:00:00Z", detail);

    /// <summary>(code, message) of the error <c>call</c> raises; a success runs <paramref name="onSuccess"/> and fails.</summary>
    private static Task<(string? Code, string? Message)> Attempt<T>(Func<Task<T>> call, Action onSuccess)
        where T : Amazon.Runtime.AmazonWebServiceResponse =>
        Refusal(call, onSuccess, result => $"the call was expected to be refused but succeeded: {result}");
}
