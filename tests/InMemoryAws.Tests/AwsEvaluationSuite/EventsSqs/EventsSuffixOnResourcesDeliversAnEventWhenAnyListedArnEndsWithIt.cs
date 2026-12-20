// Translated from behavioral/events__sqs/check_events_suffix_on_resources_delivers_an_event_when_any_listed_arn_ends_with_it.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperatorBesideTally;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-suffix-on-resources-delivers-an-event-when-any-listed-arn-ends-with-it</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsSuffixOnResourcesDeliversAnEventWhenAnyListedArnEndsWithIt
{
    private const string Check = "events-suffix-on-resources-delivers-an-event-when-any-listed-arn-ends-with-it";
    private const string Kind = "ledger change";
    private const string Matcher = """{"resources": [{"suffix": "/ledger"}]}""";
    private const string Primer = """["sub/ledger"]""";

    // case -> (resource paths that become table ARNs in the event's resources, whether the rule delivers it)
    private static readonly Case[] Cases =
    [
        new("second-arn-ends-with-it", """["audit-log", "ledger"]""", true),
        new("only-arn-ends-with-it", """["ledger"]""", true),
        new("suffix-mid-arn", """["ledger-archive"]""", false),
        new("other-case", """["LEDGER"]""", false),
        new("name-ends-without-separator", """["subledger"]""", false),
        new("no-resources", "[]", false),
    ];

    /// <summary>
    /// A suffix matcher on the top-level resources array delivers an event when any listed ARN ends
    /// with the operand and withholds one whose ARNs only hold it mid-string, in another case, without
    /// its separator, or that lists none; TestEventPattern gives each event the same verdict.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-suffix-on-resources-delivers-an-event-when-any-listed-arn-ends-with-it")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsOperatorBesideTally.Run(ctx, new Spec(Check, "sfxr", "sim2real.ledger-", Kind, null, Matcher, Primer, Cases, "suffix"));
    }
}
