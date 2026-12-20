// Translated from behavioral/sns__sqs/check_queue_policy_scoped_to_one_topic_dead_letters_another_topics_notification.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.queue-policy-scoped-to-one-topic-dead-letters-another-topics-notification</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueuePolicyScopedToOneTopicDeadLettersAnotherTopicsNotification
{
    private const string Check = "queue-policy-scoped-to-one-topic-dead-letters-another-topics-notification";

    private const string Uuid = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    /// <summary>
    /// A queue granting SNS only for one topic's aws:SourceArn refuses a second topic's delivery,
    /// which that subscription's RedrivePolicy dead-letters intact; naming the second topic too in the
    /// queue policy then lets its notifications reach the queue.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.queue-policy-scoped-to-one-topic-dead-letters-another-topics-notification")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;

        var grantedTopic = await NewTopic(ctx, "sim2real-xsvc-granted-");
        var otherTopic = await NewTopic(ctx, "sim2real-xsvc-other-");

        var (inboxUrl, inboxArn) = await NewQueue(ctx, "sim2real-xsvc-inbox-");
        var (dlqUrl, dlqArn) = await NewQueue(ctx, "sim2real-xsvc-dlq-");
        await AllowTopics(ctx, inboxUrl, inboxArn, [grantedTopic]);
        await AllowTopics(ctx, dlqUrl, dlqArn, [grantedTopic, otherTopic]);

        var redrive = new JsonObject { ["deadLetterTargetArn"] = dlqArn };
        var grantedSub = await SubscribeWithRedrive(ctx, grantedTopic, inboxArn, redrive);
        var otherSub = await SubscribeWithRedrive(ctx, otherTopic, inboxArn, redrive);

        var grantedMarker = $"granted-{Guid.NewGuid()}";
        var otherMarker = $"other-{Guid.NewGuid()}";
        await sns.PublishAsync(new PublishRequest { TopicArn = grantedTopic, Message = grantedMarker });
        var otherId = (await sns.PublishAsync(new PublishRequest { TopicArn = otherTopic, Message = otherMarker })).MessageId;
        Ensure(Regex.IsMatch(otherId, $"^{Uuid}$"), $"Publish returned a MessageId of length {otherId.Length}");

        // Positive control on the same queue: the topic its policy names is delivered.
        var started = FidelityTime.StartNew();
        var delivered = await AwaitBody(ctx, inboxUrl, grantedMarker, capS: 120.0);
        var latency = started.Elapsed.TotalSeconds;
        Ensure(delivered is not null,
            "the queue policy names the granted topic, yet its notification never reached the queue");
        Ensure(Get(delivered, "TopicArn") == grantedTopic,
            $"the delivered envelope names TopicArn of shape {Py.Repr(ArnShape(Get(delivered, "TopicArn")))}, " +
            "not the granted topic");

        var dead = await AwaitBody(ctx, dlqUrl, otherMarker, capS: 120.0);
        Ensure(dead is not null,
            "the refused topic's notification never reached its subscription's dead-letter queue");
        Ensure(Get(dead, "Type") == "Notification", $"dead-lettered Type was {Py.Repr(Get(dead, "Type"))}");
        Ensure(Get(dead, "MessageId") == otherId,
            "the dead-lettered envelope must carry the MessageId Publish returned; " +
            $"same id: {Py.Repr(Get(dead, "MessageId") == otherId)}");
        Ensure(Get(dead, "TopicArn") == otherTopic,
            $"the dead-lettered envelope names TopicArn of shape {Py.Repr(ArnShape(Get(dead, "TopicArn")))}, " +
            "not the refused topic");
        Ensure(UnsubscribeArn(dead) == otherSub,
            "the dead-lettered envelope's UnsubscribeURL must name the refused subscription; " +
            $"names the granted one: {Py.Repr(UnsubscribeArn(dead) == grantedSub)}");

        // Absence over a window derived from the control's measured latency.
        var window = Math.Max(10.0, 3.0 * latency);
        var strayInbox = await BodiesOver(ctx, inboxUrl, window);
        var strayDlq = await BodiesOver(ctx, dlqUrl, window);
        Ensure(!strayInbox.Contains(otherMarker),
            $"the queue whose policy excludes the topic received its notification: {Py.Repr(strayInbox)}");
        Ensure(!strayDlq.Contains(grantedMarker),
            $"a delivered notification was dead-lettered too: {Py.Repr(strayDlq)}");

        // Restore: name the second topic as well, and the same subscription now delivers.
        await AllowTopics(ctx, inboxUrl, inboxArn, [grantedTopic, otherTopic]);
        var landed = await DeliverAfterGrant(ctx, otherTopic, inboxUrl, dlqUrl);
        Ensure(Get(landed, "TopicArn") == otherTopic,
            $"after the grant the queue received TopicArn of shape {Py.Repr(ArnShape(Get(landed, "TopicArn")))}");
        var lateDead = await BodiesOver(ctx, dlqUrl, window);
        Ensure(!lateDead.Contains(Get(landed, "Message")),
            $"a notification the queue accepted was also dead-lettered: {Py.Repr(lateDead)}");
    }

    private static async Task<string> NewTopic(FidelityContext ctx, string prefix)
    {
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = name, Tags = [new() { Key = "sim2real", Value = Check }] })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound"));
        Ensure(arn == $"arn:aws:sns:{ctx.Region}:{ctx.Account}:{name}", $"CreateTopic returned a TopicArn of shape {Py.Repr(ArnShape(arn))}");
        return arn;
    }

    private static async Task<(string Url, string Arn)> NewQueue(FidelityContext ctx, string prefix)
    {
        var sqs = ctx.Sqs;
        var name = FidelityContext.UniqueName(prefix);
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = name, Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(url), "AWS.SimpleQueueService.NonExistentQueue"));
        var arn = await QueueArn(ctx, url);
        Ensure(arn == $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{name}", $"GetQueueAttributes returned a QueueArn of shape {Py.Repr(ArnShape(arn))}");
        return (url, arn);
    }

    /// <summary>Grant sns.amazonaws.com SendMessage on the queue, conditioned on the listed topics only.</summary>
    private static async Task AllowTopics(FidelityContext ctx, string url, string queueArn, string[] topics)
    {
        var statement = new JsonObject
        {
            ["Sid"] = "SnsTopicsMaySend",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
            ["Action"] = "sqs:SendMessage",
            ["Resource"] = queueArn,
            ["Condition"] = new JsonObject
            {
                ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = new JsonArray(topics.Select(t => (JsonNode?)t).ToArray()) },
            },
        };
        var policy = new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) }.ToJsonString();
        await ctx.Sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest { QueueUrl = url, Attributes = new() { ["Policy"] = policy } });
    }

    private static async Task<string> SubscribeWithRedrive(FidelityContext ctx, string topic, string queueArn, JsonObject redrive)
    {
        var sns = ctx.Sns;
        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        Ensure(Regex.IsMatch(sub, "^" + Regex.Escape(topic) + ":" + Uuid + "$"),
            "Subscribe returned a SubscriptionArn that is not the topic's ARN followed by a UUID");
        await sns.SetSubscriptionAttributesAsync(new SetSubscriptionAttributesRequest
        {
            SubscriptionArn = sub, AttributeName = "RedrivePolicy", AttributeValue = redrive.ToJsonString(),
        });
        var stored = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub })).Attributes;
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(stored["RedrivePolicy"]), redrive),
            $"the subscription reads back RedrivePolicy {Py.Repr(stored["RedrivePolicy"])}, not the one set");
        return sub;
    }

    /// <summary>
    /// Publish until a notification reaches the queue; a dead-lettered one means the new policy
    /// has not propagated yet, so publish a fresh one (at most six attempts).
    /// </summary>
    private static async Task<JsonObject> DeliverAfterGrant(FidelityContext ctx, string topic, string inboxUrl, string dlqUrl)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var marker = $"after-grant-{Guid.NewGuid()}";
            await ctx.Sns.PublishAsync(new PublishRequest { TopicArn = topic, Message = marker });
            var deadline = FidelityTime.StartNew();
            var budget = TimeSpan.FromSeconds(BudgetS(ctx, 60.0));
            var deadLettered = false;
            while (deadline.Elapsed < budget)
            {
                foreach (var env in await ReceiveEnvelopes(ctx, inboxUrl))
                {
                    if (Get(env, "Message") == marker)
                    {
                        return env;
                    }
                }

                if ((await ReceiveEnvelopes(ctx, dlqUrl)).Any(env => Get(env, "Message") == marker))
                {
                    deadLettered = true;
                    break;
                }
            }

            if (!deadLettered)
            {
                throw Fail("a notification published after the grant reached neither queue");
            }
        }

        throw Fail("six notifications published after the grant were all dead-lettered");
    }

    /// <summary>One short receive, deleting and decoding what came back.</summary>
    private static async Task<List<JsonObject>> ReceiveEnvelopes(FidelityContext ctx, string url)
    {
        var sqs = ctx.Sqs;
        var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = url, MaxNumberOfMessages = 10, WaitTimeSeconds = 1 })).Messages ?? [];
        var output = new List<JsonObject>();
        foreach (var m in msgs)
        {
            await sqs.DeleteMessageAsync(url, m.ReceiptHandle);
            output.Add(JsonNode.Parse(m.Body)!.AsObject());
        }

        return output;
    }

    private static async Task<JsonObject?> AwaitBody(FidelityContext ctx, string url, string marker, double capS)
    {
        var deadline = FidelityTime.StartNew();
        var budget = TimeSpan.FromSeconds(BudgetS(ctx, capS));
        while (deadline.Elapsed < budget)
        {
            foreach (var env in await ReceiveEnvelopes(ctx, url))
            {
                if (Get(env, "Message") == marker)
                {
                    return env;
                }
            }
        }

        return null;
    }

    /// <summary>Every notification body the queue yields over the whole window.</summary>
    private static async Task<List<string?>> BodiesOver(FidelityContext ctx, string url, double windowS)
    {
        var left = ctx.TimeLeftSeconds;
        Ensure(left - 15.0 >= windowS, $"only {Py.Repr(left)} s remain for a {windowS:0} s absence window");
        var seen = new List<string?>();
        var deadline = FidelityTime.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(windowS))
        {
            seen.AddRange((await ReceiveEnvelopes(ctx, url)).Select(env => Get(env, "Message")));
        }

        return seen;
    }

    private static string? UnsubscribeArn(JsonObject envelope)
    {
        var query = new Uri(Get(envelope, "UnsubscribeURL")!).Query;
        var values = System.Web.HttpUtility.ParseQueryString(query).GetValues("SubscriptionArn");
        return values is { Length: > 0 } ? values[0] : null;
    }

    private static string ArnShape(string? arn)
    {
        var parts = (arn ?? "").Split(':');
        return parts.Length >= 6 ? string.Join(':', parts[..3].Concat(["<region>", "<account>", "<name>"])) : "?";
    }

    private static double BudgetS(FidelityContext ctx, double capS) => Math.Max(1.0, Math.Min(capS, ctx.TimeLeftSeconds - 15.0));
}
