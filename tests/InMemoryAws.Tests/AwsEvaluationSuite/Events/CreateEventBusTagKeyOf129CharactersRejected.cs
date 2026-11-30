// Translated from behavioral/events/check_create_event_bus_tag_key_of_129_characters_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.create-event-bus-tag-key-of-129-characters-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateEventBusTagKeyOf129CharactersRejected
{
    private const string Check = "create-event-bus-tag-key-of-129-characters-rejected";

    /// <summary>
    /// CreateEventBus stores a tag key of exactly 128 characters and refuses a 129-character key,
    /// creating no bus for the refused request.
    /// </summary>
    [Test]
    [DisplayName("events.create-event-bus-tag-key-of-129-characters-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var longestKey = string.Concat(Enumerable.Repeat("Tk", 64));
        var storedBus = FidelityContext.UniqueName("sim2real-tagkey-ok-");
        var created = await ev.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = storedBus,
            Tags = [new Tag { Key = longestKey, Value = "at-limit" }, new Tag { Key = "sim2real", Value = Check }],
        });
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = storedBus }), NotFound));
        var arn = created.EventBusArn;
        Ensure(
            arn == $"arn:aws:events:{ctx.Region}:{ctx.Account}:event-bus/{storedBus}",
            $"CreateEventBus returned an ARN of unexpected form: {Repr(arn)}");
        var stored = await BusTags(ev, arn, longestKey);
        Ensure(
            stored.TryGetValue(longestKey, out var value) && value == "at-limit",
            $"the 128-character tag key was not stored with its value; tags read back: {Repr(Sorted(stored.Keys))}");

        var tooLongKey = longestKey + "x";
        var refusedBus = FidelityContext.UniqueName("sim2real-tagkey-no-");
        ctx.OnCleanup(Teardown(() => ev.DeleteEventBusAsync(new DeleteEventBusRequest { Name = refusedBus }), NotFound));
        var got = await Refusal(
            () => ev.CreateEventBusAsync(new CreateEventBusRequest
            {
                Name = refusedBus,
                Tags = [new Tag { Key = tooLongKey, Value = "past-limit" }, new Tag { Key = "sim2real", Value = Check }],
            }),
            answer => $"the call was expected to be refused but returned {answer.EventBusArn}");
        Ensure(
            got == (
                "ValidationException",
                $"1 validation error detected: Value '{tooLongKey}' at 'tags.1.member.key' failed to " +
                "satisfy constraint: Member must have length less than or equal to 128"),
            $"a 129-character tag key was answered with {Repr(got)}");

        var absent = await Refusal(() => ev.DescribeEventBusAsync(new DescribeEventBusRequest { Name = refusedBus }));
        Ensure(
            absent == ("ResourceNotFoundException", $"Event bus {refusedBus} does not exist."),
            $"the refused CreateEventBus left a readable bus behind: {Repr(absent)}");
    }

    /// <summary>The bus's tags once <paramref name="wantKey"/> is among them, read for at most 60 s.</summary>
    private static async Task<Dictionary<string, string>> BusTags(Amazon.EventBridge.AmazonEventBridgeClient ev, string arn, string wantKey)
    {
        var started = FidelityTime.StartNew();
        while (true)
        {
            var found = ((await ev.ListTagsForResourceAsync(new ListTagsForResourceRequest { ResourceARN = arn })).Tags ?? [])
                .ToDictionary(t => t.Key, t => t.Value);
            if (found.ContainsKey(wantKey) || started.Elapsed > TimeSpan.FromSeconds(60))
            {
                return found;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
