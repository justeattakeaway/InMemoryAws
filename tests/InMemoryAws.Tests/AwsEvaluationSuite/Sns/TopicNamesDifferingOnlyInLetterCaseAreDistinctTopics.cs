// Translated from behavioral/sns/check_topic_names_differing_only_in_letter_case_are_distinct_topics.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsShapedResources;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.topic-names-differing-only-in-letter-case-are-distinct-topics</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicNamesDifferingOnlyInLetterCaseAreDistinctTopics
{
    private const string Check = "topic-names-differing-only-in-letter-case-are-distinct-topics";

    /// <summary>
    /// Topic names are case-sensitive: a name and its lower-case form create two topics with two
    /// ARNs, and a publish to either reaches only the queue subscribed to that topic.
    /// Reference: https://docs.aws.amazon.com/sns/latest/api/API_CreateTopic.html
    /// </summary>
    [Test]
    [DisplayName("sns.topic-names-differing-only-in-letter-case-are-distinct-topics")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var mixed = FidelityContext.UniqueName("sim2real-CaseTopic-");
        #pragma warning disable CA1308 // The lower-case form is what the check is about.
        var lower = mixed.ToLowerInvariant();
        #pragma warning restore CA1308
        Ensure(mixed != lower, $"the generated name {Py.Repr(mixed)} has no upper-case letter to fold");
        string[] names = [mixed, lower];

        var arns = new Dictionary<string, string>();
        foreach (var name in names)
        {
            arns[name] = await TopicNamed(ctx, name, Check);
        }

        Ensure(names.All(n => arns[n] == $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{n}"),
            $"CreateTopic minted {Py.Repr(arns)}, expected each ARN to keep its own case");

        foreach (var (name, arn) in arns)
        {
            var echoed = (await TopicAttributes(ctx, arn))["TopicArn"];
            Ensure(echoed == arn, $"GetTopicAttributes on the {Py.Repr(name)} topic answered for {Py.Repr(echoed)}");
        }

        var urls = new Dictionary<string, string>();
        foreach (var (label, name) in new[] { ("mixed", mixed), ("lower", lower) })
        {
            var (url, qarn) = await QueueNamed(ctx, FidelityContext.UniqueName($"sim2real-case-{label}-"), Check,
                gone: ["AWS.SimpleQueueService.NonExistentQueue"]);
            await AllowTopic(ctx, url, qarn, arns[name]);
            await Subscribe(ctx, arns[name], qarn);
            urls[name] = url;
        }

        var bodies = names.ToDictionary(name => name, name => $"to-{name}");
        var start = FidelityTime.StartNew();
        foreach (var (name, body) in bodies)
        {
            await sns.PublishAsync(new PublishRequest { TopicArn = arns[name], Message = body });
        }

        var seen = new Dictionary<string, HashSet<string>>();
        var slowest = 0.0;
        foreach (var name in names)
        {
            (var latency, seen[name]) = await Latency(ctx, urls[name], bodies[name], start);
            slowest = Math.Max(slowest, latency);
        }

        // Standard topics do not order deliveries, so a cross-delivery is watched for on both queues
        // over a window sized from this run's own slowest measured delivery.
        var window = FidelityTime.StartNew();
        while (window.Elapsed < TimeSpan.FromSeconds(Math.Max(10.0, 3.0 * slowest)))
        {
            foreach (var name in names)
            {
                seen[name].UnionWith(await EnvelopeMessages(ctx, urls[name], waitSeconds: 1));
            }
        }

        foreach (var (name, other) in new[] { (mixed, lower), (lower, mixed) })
        {
            Ensure(!seen[name].Contains(bodies[other]),
                $"the queue of the {Py.Repr(name)} topic received the other topic's message: {Py.Repr(SortedSet(seen[name]))}");
            Ensure(seen[name].SetEquals([bodies[name]]),
                $"the queue of the {Py.Repr(name)} topic received {Py.Repr(SortedSet(seen[name]))}");
        }

        await sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arns[lower] });
        var (_, error) = await FidelityContext.Capture(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arns[lower] }));
        if (error is null)
        {
            throw Fail("the deleted lower-case topic still answers GetTopicAttributes");
        }

        var err = (error.Code, error.Message);
        Ensure(err == ("NotFound", "Topic does not exist"), $"the deleted lower-case topic answered {Py.Repr(err)}");
        var kept = (await TopicAttributes(ctx, arns[mixed]))["TopicArn"];
        Ensure(kept == arns[mixed], $"deleting the lower-case topic disturbed the mixed-case one: {Py.Repr(kept)}");
    }

    /// <summary>Seconds from <paramref name="start"/> until <paramref name="wanted"/> reached the queue, and the bodies read on the way.</summary>
    private static async Task<(double Seconds, HashSet<string> Seen)> Latency(
        FidelityContext ctx, string url, string wanted, FidelityStopwatch start, double budgetS = 90.0)
    {
        var budget = BoundedWait(ctx, floor: 5.0, cap: budgetS, reserve: 30.0);
        var started = FidelityTime.StartNew();
        var seen = new HashSet<string>();
        while (!seen.Contains(wanted))
        {
            if (started.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"waited for {Py.Repr(wanted)} at the queue, saw only {Py.Repr(SortedSet(seen))}");
            }

            seen.UnionWith(await EnvelopeMessages(ctx, url, waitSeconds: 1));
        }

        return (start.Elapsed.TotalSeconds, seen);
    }
}
