// Translated from behavioral/events/check_describe_event_bus_name_over_1600_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.describe-event-bus-name-over-1600-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeEventBusNameOver1600CharactersRejected
{
    private const string Check = "describe-event-bus-name-over-1600-characters-rejected";
    private const int NameMax = 1600;

    /// <summary>
    /// DescribeEventBus refuses a Name longer than 1600 characters with a validation error,
    /// while the bus's own name, its legal neighbour, resolves before and after the refusal.
    /// </summary>
    [Test]
    [DisplayName("events.describe-event-bus-name-over-1600-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-desclen-bus-");

        var created = await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var described = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus });
        Ensure(
            (described.Name, described.Arn) == (bus, created.EventBusArn),
            $"describing the new bus returned name {Repr(described.Name)} and an ARN " +
            $"{(described.Arn == created.EventBusArn ? "equal" : "different")} to CreateEventBus's");

        var over = bus + new string('x', NameMax + 1 - bus.Length);
        var got = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = over }));
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{over}' at 'name' failed to satisfy constraint: " +
            $"Member must have length less than or equal to {NameMax}");
        Ensure(got == expected, $"a {over.Length}-character Name gave {Repr(got)}, expected {Repr(expected)}");

        var again = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus });
        Ensure(again.Arn == created.EventBusArn, "the bus no longer resolves by its own name");
    }
}
