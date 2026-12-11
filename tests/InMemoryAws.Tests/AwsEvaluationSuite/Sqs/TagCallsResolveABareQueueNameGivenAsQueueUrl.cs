// Translated from behavioral/sqs/check_tag_calls_resolve_a_bare_queue_name_given_as_queue_url.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 763441b).
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sqs;

/// <summary>sqs.tag-calls-resolve-a-bare-queue-name-given-as-queue-url</summary>
[Category("AwsEvaluationSuite")]
public sealed class TagCallsResolveABareQueueNameGivenAsQueueUrl
{
    private const string Check = "tag-calls-resolve-a-bare-queue-name-given-as-queue-url";
    private const string MissingCode = "AWS.SimpleQueueService.NonExistentQueue";
    private const string MissingText = "The specified queue does not exist.";

    /// <summary>
    /// A caller's own queue name given as QueueUrl addresses that queue for ListQueueTags, TagQueue
    /// and UntagQueue, as its resolved URL does; a name no queue has is refused as missing.
    /// </summary>
    [Test]
    [DisplayName("sqs.tag-calls-resolve-a-bare-queue-name-given-as-queue-url")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName("sim2real-behav-tagaddr-");
        var created = (await sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Tags = new() { ["sim2real"] = Check, ["owner-team"] = "harbour" },
        })).QueueUrl;
        ctx.OnCleanup(() => sqs.DeleteQueueAsync(created));

        var url = (await sqs.GetQueueUrlAsync(new GetQueueUrlRequest { QueueName = name })).QueueUrl;
        Ensure(url == created, $"GetQueueUrl('{name}') gave '{url}'; CreateQueue gave '{created}'");
        Ensure(url != name && url.EndsWith("/" + name, StringComparison.Ordinal), $"the resolved URL '{url}' must end in /{name}");

        var byUrl = await TagsWhen(sqs, url, t => t.GetValueOrDefault("owner-team") == "harbour");
        Ensure(Same(byUrl, new() { ["sim2real"] = Check, ["owner-team"] = "harbour" }),
            $"ListQueueTags on the resolved URL returned {Show(byUrl)}");
        var byName = await TagsWhen(sqs, name, t => t.GetValueOrDefault("owner-team") == "harbour");
        Ensure(Same(byName, byUrl), $"ListQueueTags by name returned {Show(byName)}; by URL {Show(byUrl)}");

        // Writes through the name land on the queue the URL addresses.
        await sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = name, Tags = new() { ["probe-step"] = "via-name" } });
        var seen = await TagsWhen(sqs, url, t => t.GetValueOrDefault("probe-step") == "via-name");
        Ensure(Same(seen, new() { ["sim2real"] = Check, ["owner-team"] = "harbour", ["probe-step"] = "via-name" }),
            $"TagQueue by name should add probe-step on the URL's queue: tags are {Show(seen)}");
        await sqs.UntagQueueAsync(new UntagQueueRequest { QueueUrl = name, TagKeys = ["owner-team"] });
        seen = await TagsWhen(sqs, url, t => !t.ContainsKey("owner-team"));
        Ensure(Same(seen, new() { ["sim2real"] = Check, ["probe-step"] = "via-name" }),
            $"UntagQueue by name should drop owner-team on the URL's queue: tags are {Show(seen)}");

        var absent = name + "-never-made";
        foreach (var (label, call) in new (string, Func<Task<(string?, string?)>>)[]
        {
            ("ListQueueTags", () => Refusal(() => sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = absent }))),
            ("TagQueue", () => Refusal(() => sqs.TagQueueAsync(new TagQueueRequest { QueueUrl = absent, Tags = new() { ["probe-step"] = "stray" } }))),
        })
        {
            var got = await call();
            Ensure(got == (MissingCode, MissingText),
                $"{label} given a name no queue has: expected ('{MissingCode}', '{MissingText}'), " +
                $"got {got}");
        }

        var final = await TagsWhen(sqs, url, _ => true);
        Ensure(Same(final, new() { ["sim2real"] = Check, ["probe-step"] = "via-name" }),
            $"a refused TagQueue on a missing name must not touch this queue: tags are {Show(final)}");
    }

    private static bool Same(Dictionary<string, string> got, Dictionary<string, string> want) =>
        got.Count == want.Count && want.All(p => got.TryGetValue(p.Key, out var v) && v == p.Value);

    private static string Show(Dictionary<string, string> tags) =>
        "{" + string.Join(", ", tags.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";

    /// <summary>(code, message) of the ClientError call() raises; a success fails the check.</summary>
    private static async Task<(string?, string?)> Refusal<T>(Func<Task<T>> call)
        where T : class
    {
        var (answer, error) = await FidelityContext.Capture(call);
        if (error is not null)
        {
            return (error.Code, error.Message);
        }

        throw Fail($"the call was expected to be refused but answered {answer}");
    }

    /// <summary>ListQueueTags on address until ready(tags) holds; the matching read is returned.</summary>
    private static async Task<Dictionary<string, string>> TagsWhen(AmazonSQSClient sqs, string address, Func<Dictionary<string, string>, bool> ready, double budgetSeconds = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var seen = (await sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = address })).Tags ?? [];
            if (ready(seen))
            {
                return seen;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetSeconds))
            {
                throw Fail($"tags on '{address}' never converged within {budgetSeconds}s: {Show(seen)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
