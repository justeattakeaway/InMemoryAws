// Translated from behavioral/events__sqs/check_events_cidr_ipv4_block_withholds_an_inside_address_written_with_a_port_length_or_mapping.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperatorBesideTally;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-cidr-ipv4-block-withholds-an-inside-address-written-with-a-port-length-or-mapping</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsCidrIpv4BlockWithholdsAnInsideAddressWrittenWithAPortLengthOrMapping
{
    private const string Check = "events-cidr-ipv4-block-withholds-an-inside-address-written-with-a-port-length-or-mapping";
    private const string Kind = "connection log";
    private const string Matcher = """{"detail": {"client": [{"cidr": "10.8.0.0/16"}]}}""";
    private const string Primer = "\"10.8.200.1\"";

    // case -> (value of detail.client, whether the rule delivers it)
    private static readonly Case[] Cases =
    [
        new("plain-address", "\"10.8.3.4\"", true),
        new("with-port", "\"10.8.3.4:443\"", false),
        new("with-prefix-length", "\"10.8.3.4/32\"", false),
        new("leading-space", "\" 10.8.3.4\"", false),
        new("ipv4-mapped-ipv6", "\"::ffff:10.8.3.4\"", false),
        new("zero-padded-octet", "\"10.008.3.4\"", true),
        new("as-integer", "168297220", false),
    ];

    /// <summary>
    /// An IPv4 cidr matcher withholds an inside address written with a port, a prefix length, a
    /// leading space, as IPv4-mapped IPv6 or as a JSON integer, while it delivers the plain and the
    /// zero-padded-octet forms; TestEventPattern gives each event the same verdict.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-cidr-ipv4-block-withholds-an-inside-address-written-with-a-port-length-or-mapping")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsOperatorBesideTally.Run(ctx, new Spec(Check, "cidrv", "sim2real.conn-", Kind, "client", Matcher, Primer, Cases, "operator"));
    }
}
