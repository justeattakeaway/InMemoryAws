// Translated from behavioral/sns/check_topic_name_length_limit_counts_the_fifo_suffix_256_accepted_257_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-name-length-limit-counts-the-fifo-suffix-256-accepted-257-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicNameLengthLimitCountsTheFifoSuffix256Accepted257Rejected
{
    private const string Check = "topic-name-length-limit-counts-the-fifo-suffix-256-accepted-257-rejected";

    // Every character class the name grammar admits: upper, lower, digit, underscore, hyphen.
    private const string Fill = "Zq7_-";

    /// <summary>
    /// A topic name may be 256 characters and not 257, and a FIFO topic's .fifo suffix counts
    /// toward those 256, for standard and FIFO topics alike; a refused name creates no topic.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-name-length-limit-counts-the-fifo-suffix-256-accepted-257-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var stem = FidelityContext.UniqueName("sim2real-nlen-");
        List<Tag> Tags() => [new() { Key = "sim2real", Value = Check }];
        var prefix = $"arn:aws:sns:{ctx.Region}:{ctx.Account}:";

        var stdMax = Padded(stem + "s", 256);
        var fifoMax = Padded(stem + "f", 256, ".fifo");
        var stdOver = Padded(stem + "t", 257);
        var fifoOver = Padded(stem + "g", 257, ".fifo");
        Ensure(new[] { stdMax, fifoMax, stdOver, fifoOver }.Select(n => n.Length).SequenceEqual([256, 256, 257, 257]), "assert");

        var stdArn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = stdMax, Tags = Tags() })).TopicArn;
        ctx.OnCleanup(DropTopic(sns, stdArn));
        Ensure(stdArn == prefix + stdMax,
            $"a 256-character name yielded an ARN of {stdArn.Length} characters not ending in it");
        var published = await sns.PublishAsync(new PublishRequest { TopicArn = stdArn, Message = "name-at-limit" });
        var messageId = published.MessageId ?? "";
        Ensure(LowercaseUuid.IsMatch(messageId),
            $"publish to the 256-character topic gave a MessageId of {messageId.Length} characters, " +
            "not a lowercase UUID");

        var fifoArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = fifoMax, Attributes = new() { ["FifoTopic"] = "true" }, Tags = Tags(),
        })).TopicArn;
        ctx.OnCleanup(DropTopic(sns, fifoArn));
        Ensure(fifoArn == prefix + fifoMax,
            "a 256-character FIFO name (suffix included) yielded an ARN not ending in that name");
        var fifoAttrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = fifoArn })).Attributes ?? [];
        Ensure(fifoAttrs.GetValueOrDefault("FifoTopic") == "true",
            $"the 256-character FIFO topic reads FifoTopic={Py.Repr(fifoAttrs.GetValueOrDefault("FifoTopic"))}");

        (string?, string?) expected = ("InvalidParameter", "Invalid parameter: Topic Name");
        var got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest { Name = stdOver, Tags = Tags() }));
        Ensure(got == expected, $"a 257-character standard name: expected {Py.Repr(expected)}, got {Py.Repr(got)}");
        got = await Refusal(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = fifoOver, Attributes = new() { ["FifoTopic"] = "true" }, Tags = Tags(),
        }));
        Ensure(got == expected,
            $"a 257-character FIFO name (251 + 1 + .fifo): expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        // The listing may trail the creates; read until both accepted topics are listed.
        var names = new HashSet<string>();
        for (var i = 0; i < 20; i++)
        {
            names = await OwnTopicNames(sns, stem);
            if (names.IsSupersetOf([stdMax, fifoMax]))
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(names.SetEquals([stdMax, fifoMax]),
            $"ListTopics holds {names.Count} topic(s) of this check with lengths " +
            $"{Py.Repr(names.Select(n => n.Length).Order().ToList())}; expected exactly the two 256-character names");
    }

    /// <summary><paramref name="stem"/> padded with <see cref="Fill"/> so that stem + padding + <paramref name="suffix"/> is <paramref name="total"/> long.</summary>
    private static string Padded(string stem, int total, string suffix = "")
    {
        var need = total - stem.Length - suffix.Length;
        var pad = string.Concat(Enumerable.Repeat(Fill, (need / Fill.Length) + 1))[..need];
        return stem + pad + suffix;
    }

    private static async Task<HashSet<string>> OwnTopicNames(AmazonSimpleNotificationServiceClient sns, string stem)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var page in sns.Paginators.ListTopics(new ListTopicsRequest()).Responses)
        {
            foreach (var t in page.Topics ?? [])
            {
                var name = t.TopicArn.Split(':', 6)[^1];
                if (name.StartsWith(stem, StringComparison.Ordinal))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    private static Func<Task> DropTopic(AmazonSimpleNotificationServiceClient sns, string arn) =>
        Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound");
}
