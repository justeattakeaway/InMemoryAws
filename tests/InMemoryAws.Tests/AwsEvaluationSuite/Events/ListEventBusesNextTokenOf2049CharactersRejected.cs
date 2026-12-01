// Translated from behavioral/events/check_list_event_buses_next_token_of_2049_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.list-event-buses-next-token-of-2049-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class ListEventBusesNextTokenOf2049CharactersRejected
{
    private const string Check = "list-event-buses-next-token-of-2049-characters-rejected";

    /// <summary>
    /// ListEventBuses follows its own one-bus pages to every bus under a prefix, refuses a NextToken
    /// longer than 2048 characters on length, and refuses a 2048-character forged token as invalid.
    /// </summary>
    [Test]
    [DisplayName("events.list-event-buses-next-token-of-2049-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var prefix = FidelityContext.UniqueName("sim2real-pages-");
        var own = new HashSet<string> { $"{prefix}-a", $"{prefix}-b" };
        foreach (var name in Sorted(own))
        {
            await ev.CreateEventBusAsync(new CreateEventBusRequest { Name = name, Tags = Tags(Check) });
            ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        }

        var seen = await PagedNamesOnceComplete(ctx, prefix, own);
        Ensure(
            Sorted(seen).SequenceEqual(Sorted(own)),
            $"paging with Limit=1 under the prefix returned {Repr(seen)}, expected each of {Repr(Sorted(own))} once");

        var forged = new string('N', 2048);
        var got = await Refusal(() => ev.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = prefix, NextToken = forged }));
        Ensure(
            got == ("ValidationException", "Parameter NextToken is not valid."),
            $"a forged NextToken of exactly 2048 characters was answered with {Repr(got)}");

        var tooLong = forged + "N";
        got = await Refusal(() => ev.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = prefix, NextToken = tooLong }));
        Ensure(
            got == (
                "ValidationException",
                $"1 validation error detected: Value '{tooLong}' at 'nextToken' failed to satisfy " +
                "constraint: Member must have length less than or equal to 2048"),
            $"a 2049-character NextToken was answered with {Repr(got)}");
    }

    /// <summary>Every bus name under <paramref name="prefix"/>, read one bus per page by following each NextToken.</summary>
    private static async Task<List<string>> WalkOnePerPage(FidelityContext ctx, string prefix)
    {
        var names = new List<string>();
        string? token = null;
        for (var i = 0; i < 10; i++)
        {
            var page = await ctx.Events.ListEventBusesAsync(new ListEventBusesRequest { NamePrefix = prefix, Limit = 1, NextToken = token });
            var buses = page.EventBuses ?? [];
            Ensure(buses.Count <= 1, $"Limit=1 returned {buses.Count} buses on one page");
            names.AddRange(buses.Select(b => b.Name));
            if (string.IsNullOrEmpty(page.NextToken))
            {
                return names;
            }

            token = page.NextToken;
        }

        throw Fail($"ten one-bus pages still ended in a NextToken; names so far {Repr(names)}");
    }

    /// <summary>The paged names once they hold every bus in <paramref name="own"/>, or the last read after 60 s.</summary>
    private static async Task<List<string>> PagedNamesOnceComplete(FidelityContext ctx, string prefix, HashSet<string> own)
    {
        var started = FidelityTime.StartNew();
        while (true)
        {
            var names = await WalkOnePerPage(ctx, prefix);
            if (Sorted(names).SequenceEqual(Sorted(own)) || started.Elapsed > TimeSpan.FromSeconds(60))
            {
                return names;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3)); // a new bus may reach the listing after its create returns
        }
    }
}
