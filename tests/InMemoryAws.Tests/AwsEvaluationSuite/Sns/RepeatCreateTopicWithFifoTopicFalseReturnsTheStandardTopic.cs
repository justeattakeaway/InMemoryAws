// Translated from behavioral/sns/check_repeat_create_topic_with_fifo_topic_false_returns_the_standard_topic.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.repeat-create-topic-with-fifo-topic-false-returns-the-standard-topic</summary>
[Category("AwsEvaluationSuite")]
public sealed class RepeatCreateTopicWithFifoTopicFalseReturnsTheStandardTopic
{
    /// <summary>
    /// A repeat CreateTopic naming FifoTopic "false" for a topic made without attributes, and one
    /// omitting it for a topic made with it, return the same standard topic and add no other.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns.repeat-create-topic-with-fifo-topic-false-returns-the-standard-topic")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var prefix = FidelityContext.UniqueName("sim2real-sns-repeatfalse-");
        var (plain, explicitName) = (prefix + "-plain", prefix + "-explicit");
        var plainArn = await CreateTopicNamed(ctx, plain, "repeat");
        var explicitArn = await CreateTopicNamed(ctx, explicitName, "repeat", new() { ["FifoTopic"] = "false" });
        foreach (var (name, arn) in new[] { (plain, plainArn), (explicitName, explicitArn) })
        {
            Ensure(IsArnOf(ctx, "sns", name, arn, "aws[a-z-]*"), $"TopicArn {Py.Repr(arn)} does not name the topic {Py.Repr(name)}");
        }

        var againPlain = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = plain, Attributes = new() { ["FifoTopic"] = "false" } })).TopicArn;
        Ensure(againPlain == plainArn,
            $"repeating CreateTopic with FifoTopic=false returned {Py.Repr(againPlain)}, not the existing topic");
        var againExplicit = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = explicitName })).TopicArn;
        Ensure(againExplicit == explicitArn,
            $"repeating CreateTopic without attributes returned {Py.Repr(againExplicit)}, not the existing topic");

        // ListTopics may show a new topic late: poll until both appear, then compare once.
        var budget = Within(ctx, 5.0, 60.0, 30.0);
        var clock = FidelityTime.StartNew();
        HashSet<string> both = [plainArn, explicitArn];
        HashSet<string> listed;
        while (true)
        {
            listed = await OwnTopics(ctx, prefix);
            if (both.IsSubsetOf(listed) || clock.Elapsed.TotalSeconds >= budget)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }

        Ensure(listed.SetEquals(both), $"expected only the two topics under the prefix, ListTopics shows {listed.Count}");
        foreach (var arn in both)
        {
            var attrs = await TopicAttributes(ctx, arn);
            Ensure(!attrs.ContainsKey("FifoTopic"),
                $"a standard topic reported FifoTopic={Py.Repr(attrs.GetValueOrDefault("FifoTopic"))}; expected it absent");
            Ensure(attrs["TopicArn"] == arn, $"GetTopicAttributes named {Py.Repr(attrs["TopicArn"])}");
        }
    }

    /// <summary>Every listed topic ARN whose name starts with <paramref name="prefix"/>, paging to the end.</summary>
    private static async Task<HashSet<string>> OwnTopics(FidelityContext ctx, string prefix)
    {
        var found = new HashSet<string>();
        await foreach (var page in ctx.Sns.Paginators.ListTopics(new ListTopicsRequest()).Responses)
        {
            found.UnionWith((page.Topics ?? []).Select(t => t.TopicArn)
                .Where(arn => arn[(arn.LastIndexOf(':') + 1)..].StartsWith(prefix, StringComparison.Ordinal)));
        }

        return found;
    }
}
