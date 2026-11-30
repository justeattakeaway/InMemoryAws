// Translated from behavioral/events/check_create_event_bus_tag_value_over_256_chars_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.EventBridge.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Events;

/// <summary>events.create-event-bus-tag-value-over-256-chars-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateEventBusTagValueOver256CharsRejected
{
    private const string Check = "create-event-bus-tag-value-over-256-chars-rejected";

    /// <summary>
    /// CreateEventBus refuses a tag value of 257 characters and creates no bus, while the same call
    /// with a 256-character value creates it, and both that value and an empty one read back intact.
    /// </summary>
    [Test]
    [DisplayName("events.create-event-bus-tag-value-over-256-chars-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var name = FidelityContext.UniqueName("sim2real-tagbus-");
        var longValue = string.Concat(Enumerable.Repeat("boundaryvalue", 20))[..256];
        Tag Owner() => new() { Key = "sim2real", Value = Check };

        // Registered first: a wrongly accepted refused call would otherwise leave this bus behind.
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = name }), NotFound));
        var over = longValue + "z";
        var got = await Refusal(() => events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = name,
            Tags = [Owner(), new Tag { Key = "limit", Value = over }],
        }));
        var want = (
            "ValidationException",
            $"1 validation error detected: Value '{over}' at 'tags.2.member.value' failed to " +
            "satisfy constraint: Member must have length less than or equal to 256");
        Ensure(got == want, $"a 257-character tag value answered {Repr(got)}, expected {Repr(want)}");

        var absent = await Refusal(() => events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name }));
        var wantAbsent = ("ResourceNotFoundException", $"Event bus {name} does not exist.");
        Ensure(absent == wantAbsent, $"after the refused create, DescribeEventBus answered {Repr(absent)}, expected {Repr(wantAbsent)}");

        var created = await events.CreateEventBusAsync(new CreateEventBusRequest
        {
            Name = name,
            Tags = [Owner(), new Tag { Key = "limit", Value = longValue }, new Tag { Key = "blank", Value = "" }],
        });
        var arn = created.EventBusArn;
        Ensure(
            arn == $"arn:aws:events:{ctx.Region}:{ctx.Account}:event-bus/{name}",
            $"the created bus has ARN of shape {Repr(arn.Split(':').Take(3).ToList())}, not this bus's ARN");
        var described = await events.DescribeEventBusAsync(new DescribeEventBusRequest { Name = name });
        Ensure(described.Name == name, $"DescribeEventBus named {Repr(described.Name)}");

        var read = ((await events.ListTagsForResourceAsync(new ListTagsForResourceRequest { ResourceARN = arn })).Tags ?? [])
            .ToDictionary(t => t.Key, t => t.Value ?? "");
        var wantTags = new Dictionary<string, string> { ["sim2real"] = Check, ["limit"] = longValue, ["blank"] = "" };
        Ensure(
            read.Count == wantTags.Count && wantTags.All(kv => read.TryGetValue(kv.Key, out var v) && v == kv.Value),
            $"ListTagsForResource returned {Repr(read.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => (kv.Key, kv.Value)).ToList())}, expected the three tags sent");
        Ensure(read["limit"].Length == 256, $"the 256-character value read back as {read["limit"].Length}");
    }
}
