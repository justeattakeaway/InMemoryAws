// Translated from behavioral/sns/check_topic_name_with_a_period_outside_the_fifo_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-name-with-a-period-outside-the-fifo-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicNameWithAPeriodOutsideTheFifoSuffixRejected
{
    private const string Check = "topic-name-with-a-period-outside-the-fifo-suffix-rejected";

    /// <summary>
    /// A period is legal in a topic name only as the .fifo suffix: a standard name holding one, and
    /// a FIFO name with another period before the suffix, are refused with InvalidParameter.
    /// </summary>
    [Test]
    [DisplayName("sns.topic-name-with-a-period-outside-the-fifo-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var stem = FidelityContext.UniqueName("sim2real-dot-");

        // Legal neighbours: an underscore where the period would go, for both topic types. The FIFO
        // one holds a period exactly once, as its .fifo suffix, which is the accepted boundary.
        var (stdName, fifoName) = ($"{stem}_v2", $"{stem}_v2.fifo");
        Ensure(!stdName.Contains('.', StringComparison.Ordinal) && fifoName.Count(c => c == '.') == 1 &&
            fifoName.EndsWith(".fifo", StringComparison.Ordinal), "");
        var stdOk = await TopicNamed(ctx, stdName, Check);
        EnsureTopicForm(ctx, stdOk, stdName);
        var fifoOk = await TopicNamed(ctx, fifoName, Check, new() { ["FifoTopic"] = "true" });
        EnsureTopicForm(ctx, fifoOk, fifoName);
        var partition = fifoOk.Split(':', 3)[1];

        var stdBad = $"{stem}.v2";
        var got = await CreateRefused(ctx, stdBad);
        var expected = ("InvalidParameter", "Invalid parameter: Topic Name");
        Ensure(got == expected, $"a standard name with a period: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        var fifoBad = $"{stem}.v2.fifo";
        got = await CreateRefused(ctx, fifoBad, new() { ["FifoTopic"] = "true" });
        Ensure(got == expected, $"a FIFO name with a period before .fifo: expected {Py.Repr(expected)}, got {Py.Repr(got)}");

        // A read cannot address a topic by a refused name: the name in the ARN fails the same rule.
        foreach (var bad in new[] { stdBad, fifoBad })
        {
            var (_, error) = await FidelityContext.Capture(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest
            {
                TopicArn = $"arn:{partition}:sns:{ctx.Region}:{ctx.Account}:{bad}",
            }));
            if (error is null)
            {
                throw Fail("GetTopicAttributes read a topic under a name CreateTopic refused");
            }

            var read = (error.Code, error.Message);
            Ensure(read == expected, $"reading the refused name {Py.Repr(bad)}: expected {Py.Repr(expected)}, got {Py.Repr(read)}");
        }

        await ListingSettles(ctx, [stdName, fifoName, stdBad, fifoBad], [stdName, fifoName]);
        // The period-only-as-suffix name is a real FIFO topic, and the underscore name a standard one.
        var fifoAttrs = await TopicAttributes(ctx, fifoOk);
        Ensure(fifoAttrs.GetValueOrDefault("FifoTopic") == "true", $"the FIFO neighbour reads FifoTopic {Py.Repr(fifoAttrs.GetValueOrDefault("FifoTopic"))}");
        var stdAttrs = await TopicAttributes(ctx, stdOk);
        Ensure(!stdAttrs.ContainsKey("FifoTopic"), $"the standard neighbour reads FifoTopic {Py.Repr(stdAttrs.GetValueOrDefault("FifoTopic"))}");
    }

    /// <summary>Holds the TopicArn of a CreateTopic response to this account, Region and the name sent.</summary>
    private static void EnsureTopicForm(FidelityContext ctx, string arn, string name) =>
        EnsureFullMatch(ArnPattern(ctx, "sns", name), arn,
            $"CreateTopic {Py.Repr(name)} returned a TopicArn not of the form arn:*:sns:<region>:<account>:<name>");

    /// <summary>(code, message) of a CreateTopic refusal; a created topic is deleted at cleanup, then reported.</summary>
    private static async Task<(string? Code, string? Message)> CreateRefused(
        FidelityContext ctx, string name, Dictionary<string, string>? attributes = null)
    {
        var error = await FidelityContext.CaptureError(() => TopicNamed(ctx, name, Check, attributes));
        return error is null
            ? throw Fail($"CreateTopic {Py.Repr(name)} was accepted where a refusal was expected")
            : (error.Code, error.Message);
    }

    /// <summary>Which of <paramref name="wanted"/> ListTopics returns, read over every page.</summary>
    private static async Task<HashSet<string>> NamesListed(FidelityContext ctx, HashSet<string> wanted)
    {
        var seen = new HashSet<string>();
        await foreach (var page in ctx.Sns.Paginators.ListTopics(new ListTopicsRequest()).Responses)
        {
            seen.UnionWith((page.Topics ?? []).Select(t => t.TopicArn.Split(':')[^1]).Where(wanted.Contains));
        }

        return seen;
    }

    /// <summary>Poll ListTopics until exactly <paramref name="expect"/> of <paramref name="wanted"/> is listed; a new topic may list late.</summary>
    private static async Task ListingSettles(FidelityContext ctx, HashSet<string> wanted, HashSet<string> expect)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: 60.0, reserve: 30.0);
        var started = FidelityTime.StartNew();
        while (true)
        {
            var seen = await NamesListed(ctx, wanted);
            if (seen.SetEquals(expect))
            {
                return;
            }

            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"ListTopics shows {Py.Repr(SortedSet(seen))} of ours, expected {Py.Repr(SortedSet(expect))}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
