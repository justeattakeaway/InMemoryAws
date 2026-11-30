// Translated from behavioral/sns/check_create_topic_maximum_message_size_outside_range_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.create-topic-maximum-message-size-outside-range-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateTopicMaximumMessageSizeOutsideRangeRejected
{
    private const string Check = "create-topic-maximum-message-size-outside-range-rejected";

    private const int Lowest = 1024;

    private const int Highest = 1024 * 1024;

    /// <summary>
    /// CreateTopic takes MaximumMessageSize from 1024 to 1048576 bytes: both ends are stored,
    /// one past either end is refused and creates no topic.
    /// </summary>
    [Test]
    [DisplayName("sns.create-topic-maximum-message-size-outside-range-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var partition = ctx.CallerArn.Split(':')[1];

        foreach (var value in new[] { Lowest, Highest })
        {
            var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
            {
                Name = FidelityContext.UniqueName("sim2real-sns-szok-"),
                Attributes = new() { ["MaximumMessageSize"] = $"{value}" },
                Tags = [new() { Key = "sim2real", Value = Check }],
            })).TopicArn;
            ctx.OnCleanup(DropTopic(ctx, arn));
            var stored = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes.GetValueOrDefault("MaximumMessageSize");
            Ensure(stored == $"{value}", $"MaximumMessageSize={value} was stored as {Py.Repr(stored)}");
        }

        foreach (var value in new[] { Lowest - 1, Highest + 1 })
        {
            var name = FidelityContext.UniqueName("sim2real-sns-szbad-");
            var got = await RefusedCreate(ctx, name, value);
            (string?, string?) want = (
                "InvalidParameter",
                "Invalid parameter: Attributes Reason: MaximumMessageSize: " +
                $"{value} is not an integer between {Lowest} and {Highest} bytes");
            Ensure(got == want, $"MaximumMessageSize={value}: unexpected refusal {Py.Repr(got)}");
            var absent = await NotFound(ctx, $"arn:{partition}:sns:{ctx.Region}:{ctx.Account}:{name}");
            Ensure(absent == ("NotFound", "Topic does not exist"),
                $"reading the topic a refused create named: unexpected answer {Py.Repr(absent)}");
        }
    }

    /// <summary>DeleteTopic for <paramref name="arn"/>; any error other than the topic being gone raises.</summary>
    private static Func<Task> DropTopic(FidelityContext ctx, string arn) =>
        SnsFidelity.Teardown(() => ctx.Sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound");

    /// <summary>(code, message) of a CreateTopic with <c>MaximumMessageSize=value</c>; a success fails.</summary>
    private static async Task<(string?, string?)> RefusedCreate(FidelityContext ctx, string name, int value)
    {
        var (made, error) = await FidelityContext.Capture(() => ctx.Sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["MaximumMessageSize"] = $"{value}" },
            Tags = [new() { Key = "sim2real", Value = Check }],
        }));
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        ctx.OnCleanup(DropTopic(ctx, made!.TopicArn));
        throw Fail($"CreateTopic accepted MaximumMessageSize={value}");
    }

    /// <summary>(code, message) GetTopicAttributes raises for <paramref name="arn"/>; a topic that exists fails.</summary>
    private static async Task<(string?, string?)> NotFound(FidelityContext ctx, string arn)
    {
        var (found, error) = await FidelityContext.Capture(() => ctx.Sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn }));
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"a refused CreateTopic left a topic behind: {Py.Repr(found!.Attributes.Keys.Order(StringComparer.Ordinal).ToList())}");
    }
}
