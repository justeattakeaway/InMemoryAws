// Translated from behavioral/events__sqs/check_events_cidr_on_a_key_inside_an_array_of_objects_delivers_when_any_element_is_inside.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsOperatorBesideTally;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSqs;

/// <summary>events__sqs.events-cidr-on-a-key-inside-an-array-of-objects-delivers-when-any-element-is-inside</summary>
[Category("AwsEvaluationSuite")]
public sealed class EventsCidrOnAKeyInsideAnArrayOfObjectsDeliversWhenAnyElementIsInside
{
    private const string Check = "events-cidr-on-a-key-inside-an-array-of-objects-delivers-when-any-element-is-inside";
    private const string Kind = "route trace";
    private const string Matcher = """{"detail": {"hops": {"addr": [{"cidr": "10.20.0.0/16"}]}}}""";
    private const string Primer = """[{"addr": "10.20.0.1"}]""";

    // case -> (value of detail.hops, whether the rule delivers it)
    private static readonly Case[] Cases =
    [
        new("second-element-inside", """[{"addr": "203.0.113.5"}, {"addr": "10.20.140.7"}]""", true),
        new("block-last-address", """[{"addr": "10.20.255.255"}]""", true),
        new("nested-address-list", """[{"addr": ["192.0.2.1", "10.20.9.9"]}]""", true),
        new("just-past-block", """[{"addr": "10.21.0.0"}]""", false),
        new("just-before-block", """[{"addr": "10.19.255.255"}]""", false),
        new("no-element-inside", """[{"addr": "198.51.100.1"}, {"addr": "192.0.2.1"}]""", false),
        new("inside-under-another-key", """[{"via": "10.20.0.1", "addr": "192.0.2.1"}]""", false),
        new("empty-array", "[]", false),
    ];

    /// <summary>
    /// A cidr matcher on a key of the objects in an array delivers the event when any element holds an
    /// address inside the block, its last address and a nested list included, and withholds one whose
    /// only inside address sits under another key; TestEventPattern gives each event the same verdict.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-create-pattern-operators.html
    /// </summary>
    [Test]
    [DisplayName("events__sqs.events-cidr-on-a-key-inside-an-array-of-objects-delivers-when-any-element-is-inside")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        await EventsOperatorBesideTally.Run(ctx, new Spec(Check, "cidra", "sim2real.trace-", Kind, "hops", Matcher, Primer, Cases, "operator"));
    }
}
