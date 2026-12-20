// Translated from behavioral/events__s3__sqs/check_rule_names_by_target_are_exactly_the_rules_whose_s3_events_reach_that_queue.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using Amazon.EventBridge;
using Amazon.EventBridge.Model;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using EventsTag = Amazon.EventBridge.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsS3Sqs;

/// <summary>events__s3__sqs.rule-names-by-target-are-exactly-the-rules-whose-s3-events-reach-that-queue</summary>
[Category("AwsEvaluationSuite")]
public sealed class RuleNamesByTargetAreExactlyTheRulesWhoseS3EventsReachThatQueue
{
    private const string Check = "rule-names-by-target-are-exactly-the-rules-whose-s3-events-reach-that-queue";

    /// <summary>
    /// ListRuleNamesByTarget pages, for each queue, exactly the rules whose S3 events reach it,
    /// and a rule whose target is removed leaves that queue's listing.
    /// Reference: https://docs.aws.amazon.com/eventbridge/latest/APIReference/API_ListRuleNamesByTarget.html
    /// </summary>
    [Test]
    [DisplayName("events__s3__sqs.rule-names-by-target-are-exactly-the-rules-whose-s3-events-reach-that-queue")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var ev = ctx.Events;
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;

        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-xsvc-bytarget-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, EventBridgeConfiguration = new EventBridgeConfiguration() });

        string[] labels = ["left", "right"];
        var urls = new Dictionary<string, string>(StringComparer.Ordinal);
        var arns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var label in labels)
        {
            (urls[label], arns[label]) = await EventsFidelity.CreateQueue(ctx, $"sim2real-xsvc-{label}-", Check);
        }

        var pattern = new JsonObject
        {
            ["source"] = new JsonArray("aws.s3"),
            ["detail-type"] = new JsonArray("Object Created"),
            ["detail"] = new JsonObject { ["bucket"] = new JsonObject { ["name"] = new JsonArray(bucket) } },
        }.ToJsonString();
        (string Key, string Queue)[] plan = [("one", "left"), ("two", "left"), ("three", "right")];
        var rules = new Dictionary<string, string>(StringComparer.Ordinal);
        var ruleArns = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, _) in plan)
        {
            var name = FidelityContext.UniqueName($"sim2real-xsvc-{key}-");
            rules[key] = name;
            ruleArns[key] = (await ev.PutRuleAsync(new PutRuleRequest { Name = name, EventPattern = pattern, Tags = [new EventsTag { Key = "sim2real", Value = Check }] })).RuleArn;
            ctx.OnCleanup(EventsFidelity.Teardown(() => ev.DeleteRuleAsync(new DeleteRuleRequest { Name = name }), "ResourceNotFoundException"));
        }

        foreach (var label in labels)
        {
            var sources = new JsonArray([.. plan.Where(p => p.Queue == label).Select(p => (JsonNode)ruleArns[p.Key])]);
            var policy = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                    ["Action"] = "sqs:SendMessage",
                    ["Resource"] = arns[label],
                    ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sources } },
                }),
            };
            await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = urls[label], Attributes = new() { ["Policy"] = policy.ToJsonString() } });
        }

        foreach (var (key, label) in plan)
        {
            var put = await ev.PutTargetsAsync(new PutTargetsRequest
            {
                Rule = rules[key],
                Targets = [new Target
                {
                    Id = "q",
                    Arn = arns[label],
                    InputTransformer = new InputTransformer { InputPathsMap = [], InputTemplate = "{\"rule\": \"<aws.events.rule-name>\"}" },
                }],
            });
            Ensure(put.FailedEntryCount == 0, $"PutTargets refused: [{string.Join(", ", (put.FailedEntries ?? []).Select(f => $"{f.TargetId}: {f.ErrorCode} {f.ErrorMessage}"))}]");
            var rule = rules[key];
            ctx.OnCleanup(EventsFidelity.Teardown(() => ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, Ids = ["q"] }), "ResourceNotFoundException"));
        }

        var want = labels.ToDictionary(l => l, l => plan.Where(p => p.Queue == l).Select(p => rules[p.Key]).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var label in labels)
        {
            var listed = await ListingSettles(ev, arns[label], want[label]);
            Ensure(
                listed.SetEquals(want[label]),
                $"{label} queue listed {listed.Count} rule(s), {listed.Intersect(want[label]).Count()} of the {want[label].Count} that target it");
        }

        var (_, pages) = await NamesByTarget(ev, arns["left"]);
        Ensure(pages >= 2, $"two rules at Limit=1 came back in {pages} page(s)");

        var heard = await Deliveries(ctx, bucket, urls, want, "first");
        foreach (var label in labels)
        {
            Ensure(
                heard[label].SetEquals(want[label]),
                $"{label} queue heard from {heard[label].Intersect(want[label]).Count()} of its {want[label].Count} listed rules and {heard[label].Except(want[label]).Count()} other(s)");
        }

        await ev.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rules["two"], Ids = ["q"] });
        var leftNow = await ListingSettles(ev, arns["left"], [rules["one"]]);
        Ensure(leftNow.SetEquals([rules["one"]]), $"after RemoveTargets the left queue still lists {leftNow.Count} rule(s)");
        var (remaining, _) = await NamesByTarget(ev, arns["right"]);
        Ensure(remaining.SetEquals(want["right"]), "removing a left target changed the right queue's listing");
    }

    /// <summary><c>_names_by_target(ev, target_arn)</c>: every rule name ListRuleNamesByTarget gives, one per page; (names, pages).</summary>
    private static async Task<(HashSet<string> Names, int Pages)> NamesByTarget(IAmazonEventBridge ev, string targetArn)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var pages = 0;
        string? token = null;
        while (true)
        {
            var page = await ev.ListRuleNamesByTargetAsync(new ListRuleNamesByTargetRequest { TargetArn = targetArn, Limit = 1, NextToken = token });
            pages++;
            var ruleNames = page.RuleNames ?? [];
            Ensure(ruleNames.Count <= 1, $"a Limit=1 page held {ruleNames.Count} names");
            names.UnionWith(ruleNames);
            token = page.NextToken;
            if (string.IsNullOrEmpty(token))
            {
                return (names, pages);
            }

            Ensure(pages < 20, "ListRuleNamesByTarget kept returning a NextToken");
        }
    }

    /// <summary><c>_listing_settles(ev, target_arn, want)</c>.</summary>
    private static async Task<HashSet<string>> ListingSettles(IAmazonEventBridge ev, string targetArn, HashSet<string> want, double budgetS = 60.0)
    {
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (names, _) = await NamesByTarget(ev, targetArn);
            if (names.SetEquals(want) || clock.Elapsed.TotalSeconds > budgetS)
            {
                return names;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary><c>_rules_heard(sqs, url)</c>.</summary>
    private static async Task<List<string>> RulesHeard(IAmazonSQS sqs, string url)
    {
        var got = await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 });
        var heard = new List<string>();
        foreach (var m in got.Messages ?? [])
        {
            heard.Add((string)JsonNode.Parse(m.Body)!["rule"]!);
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = m.ReceiptHandle });
        }

        return heard;
    }

    /// <summary><c>_deliveries</c>: upload fresh keys until every queue has heard each rule it wants; what each heard.</summary>
    private static async Task<Dictionary<string, HashSet<string>>> Deliveries(
        FidelityContext ctx, string bucket, Dictionary<string, string> urls, Dictionary<string, HashSet<string>> want, string stem)
    {
        var heard = urls.Keys.ToDictionary(l => l, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            await ctx.S3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = $"{stem}-{attempt}.txt", ContentBody = "x" });
            var until = clock.Elapsed.TotalSeconds + 20;
            while (clock.Elapsed.TotalSeconds < until)
            {
                foreach (var (label, url) in urls)
                {
                    heard[label].UnionWith(await RulesHeard(ctx.Sqs, url));
                }

                if (urls.Keys.All(l => want[l].IsSubsetOf(heard[l])))
                {
                    return heard;
                }
            }
        }

        return heard;
    }
}
