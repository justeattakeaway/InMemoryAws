// Translated from behavioral/events/check_delete_event_bus_empty_name_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.delete-event-bus-empty-name-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DeleteEventBusEmptyNameRejected
{
    private const string Check = "delete-event-bus-empty-name-rejected";

    // AWS reports the two violated constraints in either order.
    private static readonly HashSet<string> NameMessages =
    [
        "2 validation errors detected: " +
        "Value '' at 'name' failed to satisfy constraint: Member must have length greater than or equal to 1; " +
        @"Value '' at 'name' failed to satisfy constraint: Member must satisfy regular expression pattern: [/\.\-_A-Za-z0-9]+",
        "2 validation errors detected: " +
        @"Value '' at 'name' failed to satisfy constraint: Member must satisfy regular expression pattern: [/\.\-_A-Za-z0-9]+; " +
        "Value '' at 'name' failed to satisfy constraint: Member must have length greater than or equal to 1",
    ];

    // A field, not a literal: the SDK's analyzer refuses an empty literal name (boto3's parameter_validation=False).
    private static readonly string EmptyName = string.Empty;

    /// <summary>
    /// DeleteEventBus refuses an empty Name as both too short and off-pattern and deletes nothing;
    /// the same call naming the bus then removes it.
    /// </summary>
    [Test]
    [DisplayName("events.delete-event-bus-empty-name-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var bus = FidelityContext.UniqueName("sim2real-behav-evdb-");

        var arn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var (code, message) = await Refusal(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = EmptyName }));
        Ensure(code == "ValidationException", $"an empty Name was refused with {Repr(code)}");
        Ensure(message is not null && NameMessages.Contains(message), $"refusal message was {Repr(message)}");

        var kept = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus });
        Ensure(kept.Arn == arn, $"after the refused delete the bus described as {Repr(kept.Arn)}");

        await events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus });
        (code, message) = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus }));
        Ensure(code == "ResourceNotFoundException", $"describing the deleted bus gave {Repr(code)}");
        Ensure(message == $"Event bus {bus} does not exist.", $"not-found message was {Repr(message)}");
    }
}
