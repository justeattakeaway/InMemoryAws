// Translated from behavioral/events__sns__sqs/check_topic_policy_source_arn_withholds_a_sibling_rules_delivery_until_named.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.EventBridge.Model;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSnsSqs;

/// <summary>events__sns__sqs.topic-policy-source-arn-withholds-a-sibling-rules-delivery-until-named</summary>
[Category("AwsEvaluationSuite")]
public sealed partial class TopicPolicySourceArnWithholdsASiblingRulesDeliveryUntilNamed
{
    private const string Check = "topic-policy-source-arn-withholds-a-sibling-rules-delivery-until-named";

    /// <summary>
    /// A topic policy scoped by aws:SourceArn to one rule lets only that rule's event through:
    /// a sibling rule's delivery is denied into its target DLQ until the policy names it too.
    /// </summary>
    [Test]
    [DisplayName("events__sns__sqs.topic-policy-source-arn-withholds-a-sibling-rules-delivery-until-named")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var tag = Tags(Check);

        var bus = FidelityContext.UniqueName("sim2real-xsvc-srcarn-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = tag })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));
        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-srcarn-"),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));

        var (inboxUrl, inboxArn) = await Queue(ctx, "sim2real-xsvc-srcarn-in-");
        await AllowSend(sqs, inboxUrl, inboxArn, "sns.amazonaws.com", topic);
        var sub = (await sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = "sqs", Endpoint = inboxArn, ReturnSubscriptionArn = true })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        var (dlqUrl, dlqArn) = await Queue(ctx, "sim2real-xsvc-srcarn-dlq-");

        var source = FidelityContext.UniqueName("sim2real.audit.");
        var pattern = Dumps(new JsonObject { ["source"] = new JsonArray(source) });
        var rules = new Dictionary<string, (string Name, string Arn)>();
        foreach (var label in new[] { "named", "sibling" })
        {
            var name = FidelityContext.UniqueName($"sim2real-xsvc-srcarn-{label}-");
            rules[label] = (name, (await events.PutRuleAsync(new PutRuleRequest { Name = name, EventBusName = bus, EventPattern = pattern, Tags = tag })).RuleArn);
            ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = name, EventBusName = bus }), NotFound));
        }

        await AllowSend(sqs, dlqUrl, dlqArn, "events.amazonaws.com", rules["sibling"].Arn);
        await Admit(sns, topic, [rules["named"].Arn]);

        foreach (var (label, (name, _)) in rules)
        {
            var target = new Target
            {
                Id = "topic",
                Arn = topic,
                InputTransformer = new InputTransformer { InputPathsMap = new() { ["n"] = "$.detail.n" }, InputTemplate = $"\"{label} <n>\"" },
            };
            if (label == "sibling")
            {
                target.DeadLetterConfig = new DeadLetterConfig { Arn = dlqArn };
                target.RetryPolicy = new RetryPolicy { MaximumRetryAttempts = 0, MaximumEventAgeInSeconds = 60 };
            }

            var put = await events.PutTargetsAsync(new PutTargetsRequest { Rule = name, EventBusName = bus, Targets = [target] });
            Ensure(put.FailedEntryCount == 0, $"PutTargets failed: {FailedTargets(put)}");
            ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = name, EventBusName = bus, Ids = ["topic"] }), NotFound));
        }

        async Task Emit(string n)
        {
            var sent = await events.PutEventsAsync(new PutEventsRequest
            {
                Entries = [new PutEventsRequestEntry { EventBusName = busArn, Source = source, DetailType = "Audit", Detail = Dumps(new JsonObject { ["n"] = n }) }],
            });
            Ensure(sent.FailedEntryCount == 0, $"PutEvents failed: {EntriesRepr(sent)}");
        }

        var first = FidelityContext.UniqueName("e-");
        await Emit(first);
        var started = FidelityTime.StartNew();

        // The sibling's failed delivery lands in its DLQ; the named rule's arrives in the inbox.
        var inbox = new List<string>();
        var dead = new List<Message>();
        TimeSpan? latency = null;
        var timeoutS = BudgetSeconds(ctx, 150.0, 120.0);
        while (latency is null || dead.Count == 0)
        {
            inbox.AddRange(await Texts(sqs, inboxUrl));
            dead.AddRange(await Received(sqs, dlqUrl));
            if (latency is null && inbox.Contains($"\"named {first}\""))
            {
                latency = started.Elapsed;
            }

            if (started.Elapsed.TotalSeconds > timeoutS)
            {
                if (timeoutS < 150.0 && !inbox.Any(t => t.StartsWith("\"sibling ", StringComparison.Ordinal)))
                {
                    throw new TimeoutException("expected the named rule's delivery and one dead letter: the run budget ended first; not graded");
                }

                throw Fail($"expected the named rule's delivery and one dead letter; inbox {Repr(inbox)}, {dead.Count} dead letter(s)");
            }
        }

        Ensure(dead.Count == 1, $"one event failed once, yet {dead.Count} dead letters arrived");
        var letter = dead[0];
        Ensure(letter.Body == $"\"sibling {first}\"", $"the dead letter should carry the transformed input, got {Repr(letter.Body)}");
        var attrs = (letter.MessageAttributes ?? []).ToDictionary(kv => kv.Key, kv => kv.Value.StringValue);
        Ensure(
            (attrs.GetValueOrDefault("RULE_ARN"), attrs.GetValueOrDefault("TARGET_ARN")) == (rules["sibling"].Arn, topic),
            "the dead letter should name the sibling rule and the topic target; rule matches " +
            $"{Repr(attrs.GetValueOrDefault("RULE_ARN") == rules["sibling"].Arn)}, target matches " +
            $"{Repr(attrs.GetValueOrDefault("TARGET_ARN") == topic)}");
        var denial =
            $"User: events.amazonaws.com is not authorized to perform: SNS:Publish on resource: " +
            $"{topic} because no resource-based policy allows the SNS:Publish action (Service: " +
            $"AmazonSNS; Status Code: 403; Error Code: AuthorizationError; Request ID: <id>; " +
            $"Proxy: null)";
        var got = (attrs.GetValueOrDefault("ERROR_CODE"), RequestId().Replace(attrs.GetValueOrDefault("ERROR_MESSAGE") ?? "", "Request ID: <id>"));
        Ensure(got == ("NO_PERMISSIONS", denial), $"the dead letter's error should be ('NO_PERMISSIONS', {Repr(denial)}), got {Repr(got)}");

        var window = FidelityTime.StartNew();
        var windowLength = TimeSpan.FromSeconds(Math.Max(10.0, 3 * latency.Value.TotalSeconds));
        while (window.Elapsed < windowLength)
        {
            inbox.AddRange(await Texts(sqs, inboxUrl));
        }

        var leaked = inbox.Where(t => t.StartsWith("\"sibling ", StringComparison.Ordinal)).ToList();
        Ensure(leaked.Count == 0, $"the sibling rule's denied event still reached the topic: {Repr(leaked)}");
        Ensure(inbox.SequenceEqual([$"\"named {first}\""]), $"the inbox should hold the one named delivery, got {Repr(inbox)}");

        // Restore: naming the sibling rule too lets its next event through to the same inbox.
        await Admit(sns, topic, [rules["named"].Arn, rules["sibling"].Arn]);
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var retry = FidelityContext.UniqueName("r-");
            await Emit(retry);
            var wait = FidelityTime.StartNew();
            var waitLength = TimeSpan.FromSeconds(Math.Max(20.0, 3 * latency.Value.TotalSeconds));
            while (wait.Elapsed < waitLength)
            {
                if ((await Texts(sqs, inboxUrl)).Contains($"\"sibling {retry}\""))
                {
                    return;
                }
            }

            await Received(sqs, dlqUrl);
        }

        throw Fail("the sibling rule's events never reached the topic after it was admitted");
    }

    [GeneratedRegex("Request ID: [^;)]+")]
    private static partial Regex RequestId();

    private static async Task<(string Url, string Arn)> Queue(FidelityContext ctx, string prefix)
    {
        var sqs = ctx.Sqs;
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName(prefix), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url }), QueueGone));
        var arn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        return (url, arn);
    }

    private static Task AllowSend(AmazonSQSClient sqs, string url, string arn, string service, string sourceArn) =>
        sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = url,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = service },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = arn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = sourceArn } },
                    }),
                }),
            },
        });

    /// <summary>Replace the topic policy with one letting EventBridge publish only for <paramref name="ruleArns"/>.</summary>
    private static Task Admit(AmazonSimpleNotificationServiceClient sns, string topic, List<string> ruleArns) =>
        sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic,
            AttributeName = "Policy",
            AttributeValue = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "events.amazonaws.com" },
                    ["Action"] = "sns:Publish",
                    ["Resource"] = topic,
                    ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray([.. ruleArns.Select(a => (JsonNode)a)]) } },
                }),
            }),
        });

    private static async Task<List<Message>> Received(AmazonSQSClient sqs, string url)
    {
        var got = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1, MessageAttributeNames = ["All"] })).Messages ?? [];
        foreach (var msg in got)
        {
            await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = url, ReceiptHandle = msg.ReceiptHandle });
        }

        return got;
    }

    private static async Task<List<string>> Texts(AmazonSQSClient sqs, string url) =>
        [.. (await Received(sqs, url)).Select(m => JsonNode.Parse(m.Body)!["Message"]!.GetValue<string>())];

    /// <summary>A wait's timeout: <paramref name="capS"/>, cut to time left less <paramref name="reserveS"/>, never under half of it.</summary>
    private static double BudgetSeconds(FidelityContext ctx, double capS, double reserveS)
    {
        var left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, Math.Max(left - reserveS, left / 2)));
    }
}
