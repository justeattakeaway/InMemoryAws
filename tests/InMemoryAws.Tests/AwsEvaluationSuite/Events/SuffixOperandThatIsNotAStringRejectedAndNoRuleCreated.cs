// Translated from behavioral/events/check_suffix_operand_that_is_not_a_string_rejected_and_no_rule_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperandRefusals;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.suffix-operand-that-is-not-a-string-rejected-and-no-rule-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class SuffixOperandThatIsNotAStringRejectedAndNoRuleCreated
{
    private const string Check = "suffix-operand-that-is-not-a-string-rejected-and-no-rule-created";
    private const string Op = "suffix";
    private const string Field = "fileName";

    // (operand, reason AWS gives, characters past the operand's first character it reports)
    private static readonly (string Operand, string Reason, int Past)[] Refused =
    [
        ("null", "suffix match pattern must be a string", 4),
        ("true", "suffix match pattern must be a string", 4),
        ("""[".png"]""", "suffix match pattern must be a string", 1),
        ("{}", "Suffix expression name not found", 2),
    ];

    // event value of the field -> verdict of the legal operand ".png"
    private static readonly (string Value, bool Want)[] Verdicts =
    [
        ("\"photo.png\"", true),
        ("\".png\"", true),
        ("\"photo.PNG\"", false),
        ("\"photo.png.bak\"", false),
        ("""["notes.txt", "photo.png"]""", true),
        ("null", false),
        ("7", false),
    ];

    /// <summary>
    /// A suffix operand of null, boolean, array or empty object is refused on PutRule and
    /// TestEventPattern with no rule left behind; the string operand matches only string endings.
    /// </summary>
    [Test]
    [DisplayName("events.suffix-operand-that-is-not-a-string-rejected-and-no-rule-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-sfx-");
        await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }));

        for (var n = 0; n < Refused.Length; n++)
        {
            var (operandJson, reason, past) = Refused[n];
            var operand = JsonNode.Parse(operandJson);
            var body = Pattern(Field, Op, operand);
            var rule = $"{bus}-bad{n}";
            var expected = Message(body, Op, operand, reason, past);
            var (code, msg) = await RefusedCall(
                () => ev.PutRuleAsync(new PutRuleRequest { Name = rule, EventBusName = bus, EventPattern = body, State = RuleState.DISABLED }),
                () => ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus })));
            Ensure((code, msg) == ("InvalidEventPatternException", expected), $"PutRule {body}: got {Repr((code, msg))}, expected InvalidEventPatternException {Repr(expected)}");
            (code, msg) = await RefusedCall(() => ev.DescribeRuleAsync(new DescribeRuleRequest { Name = rule, EventBusName = bus }), () => { });
            Ensure(code == "ResourceNotFoundException", $"the refused rule {Repr(rule)} gave {Repr(code)}");
            Ensure(msg is not null && msg.Contains(rule, StringComparison.Ordinal), $"the refused rule {Repr(rule)} reads back as {Repr(msg)}");
            (code, msg) = await RefusedCall(
                () => ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = body, Event = Event(ctx, new JsonObject { [Field] = "photo.png" }) }),
                () => { });
            Ensure((code, msg) == ("InvalidEventPatternException", expected), $"TestEventPattern {body}: got {Repr((code, msg))}, expected {Repr(expected)}");
        }

        var good = Pattern(Field, Op, ".png");
        var goodRule = $"{bus}-good";
        await ev.PutRuleAsync(new PutRuleRequest { Name = goodRule, EventBusName = bus, EventPattern = good, State = RuleState.DISABLED });
        ctx.OnCleanup(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = goodRule, EventBusName = bus }));
        var kept = (await ev.DescribeRuleAsync(new DescribeRuleRequest { Name = goodRule, EventBusName = bus })).EventPattern;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(kept), JsonNode.Parse(good)), $"stored pattern {Repr(kept)} differs from {Repr(good)}");
        var got = new List<KeyValuePair<string, bool?>>();
        foreach (var (value, _) in Verdicts)
        {
            got.Add(new(Key(value), (await ev.TestEventPatternAsync(new TestEventPatternRequest { EventPattern = kept, Event = Event(ctx, new JsonObject { [Field] = JsonNode.Parse(value) }) })).Result));
        }

        var want = Verdicts.Select(v => new KeyValuePair<string, bool?>(Key(v.Value), v.Want)).ToList();
        Ensure(got.SequenceEqual(want), $"the stored suffix pattern decided {ReprVerdicts(got)}, expected {ReprVerdicts(want)}");

        // The object form is legal once it names equals-ignore-case, and then it folds case.
        var folded = (await ev.TestEventPatternAsync(new TestEventPatternRequest
        {
            EventPattern = Pattern(Field, Op, new JsonObject { ["equals-ignore-case"] = ".PnG" }),
            Event = Event(ctx, new JsonObject { [Field] = "photo.png" }),
        })).Result;
        Ensure(folded == true, $"suffix with equals-ignore-case on a lower-case ending gave {Repr(folded)}");
    }

    private static string Event(FidelityContext ctx, JsonNode detail) =>
        EventsOperandRefusals.Event(ctx, "a7e2c4d9-6f1b-4a3c-8e5d-2b9c0f1e3a7d", "ObjectUploaded", "sim2real.storage", "2026-04-02T08:30:00Z", detail);

    /// <summary>Code and message of the error <c>call</c> raises; on success, <paramref name="ifAccepted"/> then fail.</summary>
    private static Task<(string? Code, string? Message)> RefusedCall<T>(Func<Task<T>> call, Action ifAccepted)
        where T : Amazon.Runtime.AmazonWebServiceResponse =>
        Refusal(call, ifAccepted, @out => $"expected a refusal, got a success: {@out}");
}
