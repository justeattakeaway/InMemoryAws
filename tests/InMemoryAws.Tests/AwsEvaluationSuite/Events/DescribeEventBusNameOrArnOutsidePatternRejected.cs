// Translated from behavioral/events/check_describe_event_bus_name_or_arn_outside_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.describe-event-bus-name-or-arn-outside-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class DescribeEventBusNameOrArnOutsidePatternRejected
{
    private const string Check = "describe-event-bus-name-or-arn-outside-pattern-rejected";
    private const string NameOrArn = @"(arn:aws[\w-]*:events:[a-z]+-[a-z]+-[\w-]+:[0-9]{12}:event-bus\/)?[/\.\-_A-Za-z0-9]+";

    /// <summary>
    /// DescribeEventBus resolves an owned bus by name and by its full ARN, but refuses a name with a
    /// character outside the pattern and an ARN whose account is not 12 digits, quoting the pattern.
    /// </summary>
    [Test]
    [DisplayName("events.describe-event-bus-name-or-arn-outside-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-evbdesc-");
        var created = await events.CreateEventBusAsync(new CreateEventBusRequest { Name = name, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        var arn = created.EventBusArn;

        var byName = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name });
        var byArn = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = arn });
        Ensure(
            (byName.Name, byName.Arn) == (name, arn),
            $"by name the bus reads as {Repr(byName.Name)} with an ARN equal to the created one: {Repr(byName.Arn == arn)}");
        Ensure(
            (byArn.Name, byArn.Arn) == (name, arn),
            $"by ARN the bus reads as {Repr(byArn.Name)} with an ARN equal to the created one: {Repr(byArn.Arn == arn)}");

        var shortAccount = $"arn:aws:events:{ctx.Region}:{ctx.Account[..11]}:event-bus/{name}";
        foreach (var bad in new[] { $"{name}#hash", shortAccount })
        {
            var got = await Refusal(
                () => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bad }),
                answer => $"DescribeEventBus({Repr(bad)}) was expected to be refused but returned {answer.Arn}");
            var want = (
                "ValidationException",
                $"1 validation error detected: Value '{bad}' at 'name' failed to satisfy constraint: " +
                $"Member must satisfy regular expression pattern: {NameOrArn}");
            var shown = $"answered {Repr(got)}, expected {Repr(want)}".Replace(ctx.Account[..11], "<account>", StringComparison.Ordinal);
            Ensure(got == want, $"DescribeEventBus of a malformed name {shown}");
        }

        var again = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name });
        Ensure(again.Arn == arn, "the bus no longer resolves by name after the refused reads");
    }
}
