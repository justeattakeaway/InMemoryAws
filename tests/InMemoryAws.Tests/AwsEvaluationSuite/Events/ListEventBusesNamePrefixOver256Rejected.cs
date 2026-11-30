// Translated from behavioral/events/check_list_event_buses_name_prefix_over_256_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-event-buses-name-prefix-over-256-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListEventBusesNamePrefixOver256Rejected
{
    private const string Check = "list-event-buses-name-prefix-over-256-rejected";
    private const int Limit = 256;

    // A fixed prefix one character past the limit, so the refusal text is the same on every run.
    private static readonly string TooLong = "sim2real-prefix-" + new string('q', Limit + 1 - "sim2real-prefix-".Length);

    /// <summary>
    /// ListEventBuses takes a NamePrefix of up to 256 characters, which matches a bus whose whole
    /// 256-character name it is, and refuses a 257-character NamePrefix outright.
    /// </summary>
    [Test]
    [DisplayName("events.list-event-buses-name-prefix-over-256-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var stem = FidelityContext.UniqueName("sim2real-np-");
        var bus = stem + new string('z', Limit - stem.Length);
        Ensure(bus.Length == Limit, $"bus name is {bus.Length} characters, expected {Limit}");

        var arn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = Tags(Check) })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        Ensure(arn.EndsWith($":event-bus/{bus}", StringComparison.Ordinal), "the created bus ARN does not end in its 256-character name");

        var atLimit = await Converge(() => Listed(ctx, bus), v => v.Contains(bus), "the new bus listed under its full name");
        Ensure(
            atLimit.SequenceEqual([bus]),
            $"a {Limit}-character NamePrefix equal to the bus name listed {atLimit.Count} bus(es), " +
            $"matching the own bus: {Repr(atLimit.Contains(bus))}");
        var shorter = await Listed(ctx, bus[..^1]);
        Ensure(shorter.Contains(bus), "a 255-character NamePrefix of the bus name does not list the bus");

        var (code, message) = await Refusal(() => events.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = TooLong }));
        var expected = (
            "ValidationException",
            $"1 validation error detected: Value '{TooLong}' at 'namePrefix' failed to satisfy " +
            $"constraint: Member must have length less than or equal to {Limit}");
        Ensure((code, message) == expected, $"a {TooLong.Length}-character NamePrefix gave {Repr((code, message))}");

        await events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus });
        var gone = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = bus }));
        Ensure(
            gone == ("ResourceNotFoundException", $"Event bus {bus} does not exist."),
            $"DescribeEventBus after delete gave code {Repr(gone.Code)}, message of {gone.Message?.Length} characters");
        await Converge(() => Listed(ctx, bus), v => !v.Contains(bus), "the deleted bus dropping out of its full-name listing");
    }

    /// <summary>Every bus name ListEventBuses returns for <paramref name="prefix"/>, across all pages.</summary>
    private static async Task<List<string>> Listed(FidelityContext ctx, string prefix)
    {
        var names = new List<string>();
        string? token = null;
        do
        {
            var page = await ctx.Events.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = prefix, NextToken = token });
            names.AddRange((page.EventBuses ?? []).Select(b => b.Name));
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return names;
    }

    /// <summary>Re-read until <paramref name="done"/> holds, a bounded wait for list visibility after a write.</summary>
    private static async Task<List<string>> Converge(Func<Task<List<string>>> read, Func<List<string>, bool> done, string what)
    {
        var value = new List<string>();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            value = await read();
            if (done(value))
            {
                return value;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 10)));
        }

        throw Fail($"{what} never held; the last read listed {value.Count} bus(es)");
    }
}
