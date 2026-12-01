// Translated from behavioral/events__sqs/check_events_rule_cidr_list_delivers_only_addresses_inside_either_block.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsRuleBesideControl;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-rule-cidr-list-delivers-only-addresses-inside-either-block</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsRuleCidrListDeliversOnlyAddressesInsideEitherBlock
{
    private const string Check = "events-rule-cidr-list-delivers-only-addresses-inside-either-block";

    // The pattern's matcher, applied under the run's own source.
    private const string Matcher = """{"detail": {"client": [{"cidr": "198.51.100.0/25"}, {"cidr": "10.20.0.0/16"}]}}""";

    // case label -> (detail fields beside the label, whether the matcher accepts the event)
    private static readonly Case[] Cases =
    [
        new("first-of-block", """{"client": "198.51.100.0"}""", true),
        new("last-of-block", """{"client": "198.51.100.127"}""", true),
        new("past-block", """{"client": "198.51.100.128"}""", false),
        new("other-network", """{"client": "203.0.113.5"}""", false),
        new("last-of-second-block", """{"client": "10.20.255.255"}""", true),
        new("past-second-block", """{"client": "10.21.0.0"}""", false),
        new("truncated-address", """{"client": "198.51.100"}""", false),
        new("address-as-number", """{"client": 198}""", false),
    ];

    /// <summary>
    /// A rule whose pattern lists a /25 and a /16 cidr delivers an event only when its address lies
    /// inside either block, never the address just past one, a truncated address or a number, and
    /// TestEventPattern gives the same verdict for each event.
    ///
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-rule-cidr-list-delivers-only-addresses-inside-either-block")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsRuleBesideControl.Run(ctx, new Spec(Check, "cidr", "sim2real.cidr-", "client report", Parse(Matcher), Cases, "rule"));
    }
}
