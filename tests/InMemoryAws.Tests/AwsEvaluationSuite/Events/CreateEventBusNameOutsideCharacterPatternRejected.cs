// Translated from behavioral/events/check_create_event_bus_name_outside_character_pattern_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.create-event-bus-name-outside-character-pattern-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateEventBusNameOutsideCharacterPatternRejected
{
    private const string Check = "create-event-bus-name-outside-character-pattern-rejected";
    private const string Pattern = @"[/\.\-_A-Za-z0-9]+";

    /// <summary>
    /// CreateEventBus refuses a name holding a character outside [/.-_A-Za-z0-9] and creates
    /// nothing, while a name that uses each allowed punctuation mark except '/' is created.
    /// </summary>
    [Test]
    [DisplayName("events.create-event-bus-name-outside-character-pattern-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var stem = FidelityContext.UniqueName("sim2real-evbpat-");

        var legal = $"{stem}.dot_under-dash";
        await events.CreateEventBusAsync(new CreateEventBusRequest { Name = legal, Tags = Tags(Check) });
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = legal }), NotFound));
        var described = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = legal });
        Ensure(described.Name == legal, $"the legal bus reads back as {Repr(described.Name)}");
        Ensure(
            described.Arn == $"arn:aws:events:{ctx.Region}:{ctx.Account}:event-bus/{legal}",
            $"the legal bus has ARN of unexpected form ({described.Arn.Length} chars)");

        foreach (var bad in new[] { $"{stem}@at", $"{stem} space", $"{stem}:colon" })
        {
            var got = await CreateRefused(ctx, bad);
            var want = (
                "ValidationException",
                $"1 validation error detected: Value '{bad}' at 'name' failed to satisfy constraint: " +
                $"Member must satisfy regular expression pattern: {Pattern}");
            Ensure(got == want, $"CreateEventBus({Repr(bad)}) answered {Repr(got)}, expected {Repr(want)}");
        }

        var listed = await BusesWithPrefix(ctx, stem);
        Ensure(listed.SequenceEqual([legal]), $"buses under the check's prefix are {Repr(listed)}, expected only the legal one");
    }

    /// <summary>(code, message) of a CreateEventBus expected to fail; a created bus is torn down, then raises.</summary>
    private static async Task<(string? Code, string? Message)> CreateRefused(FidelityContext ctx, string name)
    {
        var events = ctx.Events;
        var (got, error) = await FidelityContext.Capture(() => events.CreateEventBusAsync(new CreateEventBusRequest { Name = name, Tags = Tags(Check) }));
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        throw Fail($"CreateEventBus({Repr(name)}) was expected to be refused but returned {got!.EventBusArn}");
    }

    private static async Task<List<string>> BusesWithPrefix(FidelityContext ctx, string prefix)
    {
        var found = new List<string>();
        string? token = null;
        do
        {
            var page = await ctx.Events.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = prefix, NextToken = token });
            found.AddRange((page.EventBuses ?? []).Select(b => b.Name));
            token = page.NextToken;
        }
        while (!string.IsNullOrEmpty(token));

        return Sorted(found);
    }
}
