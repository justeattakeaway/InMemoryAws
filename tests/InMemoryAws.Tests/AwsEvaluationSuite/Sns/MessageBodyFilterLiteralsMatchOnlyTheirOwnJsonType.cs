// Translated from behavioral/sns/check_message_body_filter_literals_match_only_their_own_json_type.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsCheckSteps;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.message-body-filter-literals-match-only-their-own-json-type</summary>
[Category("AwsEvaluationSuite")]
public sealed class MessageBodyFilterLiteralsMatchOnlyTheirOwnJsonType
{
    private const string Check = "message-body-filter-literals-match-only-their-own-json-type";

    // One filter per JSON literal kind: the policy value, and the string spelling of the same value.
    private static readonly (string Kind, string Literal)[] Cases = [("boolean", "true"), ("null", "null"), ("number", "42")];

    /// <summary>
    /// A message-body filter listing true, null or a number matches that JSON literal only: a body
    /// carrying the same value as a string ("true", "null", "42") is withheld.
    /// Reference: https://docs.aws.amazon.com/sns/latest/dg/subscription-filter-policy-constraints.html
    /// </summary>
    [Test]
    [DisplayName("sns.message-body-filter-literals-match-only-their-own-json-type")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var topicArn = await CreateTopicNamed(ctx, FidelityContext.UniqueName("sim2real-lit-topic-"), Check);
        Ensure(IsTopicArnWithPrefix(ctx, "sim2real-lit-topic-", topicArn),
            $"CreateTopic returned an ARN of an unexpected shape: {Py.Repr(ArnHead(topicArn))}");

        var (controlUrl, controlArn) = await CreateQueue(ctx, "sim2real-lit-all-", Check, topicArn);
        await SubscribeUuid(ctx, topicArn, controlArn, new() { ["RawMessageDelivery"] = "true" });
        var filtered = new Dictionary<string, string>();
        foreach (var (kind, literal) in Cases)
        {
            var (url, arn) = await CreateQueue(ctx, $"sim2real-lit-{kind}-", Check, topicArn);
            await SubscribeUuid(ctx, topicArn, arn, new()
            {
                ["RawMessageDelivery"] = "true", ["FilterPolicy"] = $$"""{"{{kind}}": [{{literal}}]}""", ["FilterPolicyScope"] = "MessageBody",
            });
            filtered[kind] = url;
        }

        async Task Publish(string id, string kind, string json) => await sns.PublishAsync(new PublishRequest
        {
            TopicArn = topicArn, Message = $$"""{"id": "{{id}}", "{{kind}}": {{json}}}""",
        });

        // Typed bodies are published until each filter has delivered its own; that also proves it live.
        var typed = Cases.ToDictionary(c => c.Kind, _ => new HashSet<string>());
        var pending = Cases.Select(c => c.Kind).ToHashSet();
        for (var round = 0; round < 8; round++)
        {
            foreach (var (kind, literal) in Cases.Where(c => pending.Contains(c.Kind)))
            {
                var bodyId = FidelityContext.UniqueName($"typed-{kind}-");
                typed[kind].Add(bodyId);
                await Publish(bodyId, kind, literal);
            }

            var deadline = FidelityTime.StartNew();
            while (pending.Count > 0 && deadline.Elapsed < TimeSpan.FromSeconds(20))
            {
                foreach (var kind in SortedSet(pending))
                {
                    if (typed[kind].Overlaps(await Ids(ctx, filtered[kind])))
                    {
                        pending.Remove(kind);
                    }
                }
            }

            if (pending.Count == 0)
            {
                break;
            }
        }

        Ensure(pending.Count == 0, $"filters {Py.Repr(SortedSet(pending))} never delivered a body carrying their own JSON literal");

        var spelled = Cases.ToDictionary(c => c.Kind, c => FidelityContext.UniqueName($"string-{c.Kind}-"));
        foreach (var (kind, literal) in Cases)
        {
            await Publish(spelled[kind], kind, $"\"{literal}\"");
        }

        var budget = Within(ctx, 10.0, 120.0, 60.0);
        var start = FidelityTime.StartNew();
        var controlSeen = new HashSet<string>();
        var seen = Cases.ToDictionary(c => c.Kind, _ => new HashSet<string>());
        while (!controlSeen.IsSupersetOf(spelled.Values))
        {
            if (Past(start, budget))
            {
                throw Fail($"the unfiltered queue never received every string-spelled body in {Seconds(budget)}s; " +
                    $"missing {Py.Repr(SortedSet(spelled.Values.Except(controlSeen)))}");
            }

            controlSeen.UnionWith(await Ids(ctx, controlUrl));
            await ReadFiltered(ctx, filtered, seen);
        }

        var window = Math.Max(10.0, 3.0 * start.Elapsed.TotalSeconds);
        var hold = FidelityTime.StartNew();
        while (hold.Elapsed.TotalSeconds < window)
        {
            await ReadFiltered(ctx, filtered, seen);
        }

        foreach (var (kind, literal) in Cases)
        {
            Ensure(!seen[kind].Contains(spelled[kind]),
                $"the filter listing the JSON {kind} {literal} delivered the body whose value was the string {Py.Repr(literal)}");
        }

        // A typed body published after the window still reaches each filter: the filters kept matching.
        var again = Cases.ToDictionary(c => c.Kind, c => FidelityContext.UniqueName($"again-{c.Kind}-"));
        foreach (var (kind, literal) in Cases)
        {
            await Publish(again[kind], kind, literal);
        }

        start = FidelityTime.StartNew();
        while (Cases.Any(c => !seen[c.Kind].Contains(again[c.Kind])))
        {
            if (Past(start, budget))
            {
                var missing = SortedSet(Cases.Select(c => c.Kind).Where(k => !seen[k].Contains(again[k])));
                throw Fail($"filters {Py.Repr(missing)} stopped delivering their own JSON literal");
            }

            await ReadFiltered(ctx, filtered, seen);
        }
    }

    /// <summary>The <c>id</c> of every JSON body received in one short long-poll; each message is deleted.</summary>
    private static async Task<List<string>> Ids(FidelityContext ctx, string url) =>
        (await TakeBodies(ctx, url)).Select(b => (string)JsonNode.Parse(b)!["id"]!).ToList();

    private static async Task ReadFiltered(FidelityContext ctx, Dictionary<string, string> filtered, Dictionary<string, HashSet<string>> seen)
    {
        foreach (var (kind, url) in filtered)
        {
            seen[kind].UnionWith(await Ids(ctx, url));
        }
    }
}
