// Translated from behavioral/sns__sqs/check_topic_and_subscription_attribute_validation_messages_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Text.Json.Nodes;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.SnsSqs;

/// <summary>sns__sqs.topic-and-subscription-attribute-validation-messages-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicAndSubscriptionAttributeValidationMessagesRejected
{
    private const string Check = "topic-and-subscription-attribute-validation-messages-rejected";

    /// <summary>
    /// SNS refuses duplicate or missing statement ids, a bare topic name as TopicArn, a 101-char
    /// DisplayName, SignatureVersion 3, a 366-day archive and a topic as dead-letter target with
    /// InvalidParameter and exact reasons, while each legal neighbour is accepted and nothing changes.
    /// </summary>
    [Test]
    [DisplayName("sns__sqs.topic-and-subscription-attribute-validation-messages-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        List<Amazon.SimpleNotificationService.Model.Tag> Labels() => [new() { Key = "sim2real", Value = Check }];
        var account = ctx.Account;
        var region = ctx.Region;
        var @base = FidelityContext.UniqueName("sim2real-tav-");

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest { Name = @base, Tags = Labels() })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));
        Ensure(topic == $"arn:aws:sns:{region}:{account}:{@base}", $"unexpected TopicArn {Py.Repr(topic)}");

        // Policy: two statements with distinct ids are accepted; missing or repeated ids are not.
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic, AttributeName = "Policy", AttributeValue = Policy(topic, account, "grant-one", "grant-two"),
        });
        var uniqueId = ("InvalidParameter", "Invalid parameter: Every policy statement must have a unique ID");
        var got = await Refused(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic, AttributeName = "Policy", AttributeValue = Policy(topic, account, null, null),
        }));
        Ensure(got == uniqueId, $"two statements without Sid gave {Py.Repr(got)}");
        got = await Refused(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = topic, AttributeName = "Policy", AttributeValue = Policy(topic, account, "grant-one", "grant-one"),
        }));
        Ensure(got == uniqueId, $"two statements with one Sid gave {Py.Repr(got)}");

        // TopicArn: the bare topic name is refused, the same update through the ARN is accepted.
        got = await Refused(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = @base, AttributeName = "DisplayName", AttributeValue = "by-name",
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: TopicArn Reason: An ARN must have at least 6 elements, not 1"),
            $"SetTopicAttributes with a bare topic name gave {Py.Repr(got)}");
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = topic, AttributeName = "DisplayName", AttributeValue = "by-arn" });
        var attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = topic })).Attributes;
        Ensure(attrs.GetValueOrDefault("DisplayName") == "by-arn", $"DisplayName read back {Py.Repr(attrs.GetValueOrDefault("DisplayName"))}");
        var sids = Statements(JsonNode.Parse(attrs["Policy"])!["Statement"])
            .Select(s => s?["Sid"]?.GetValue<string>()).Order(StringComparer.Ordinal).ToList();
        Ensure(sids.SequenceEqual(["grant-one", "grant-two"]), $"refused policies changed the stored one: {Py.Repr(sids)}");

        // CreateTopic: DisplayName of 100 characters and SignatureVersion 2 are accepted together.
        var okName = @base + "-ok";
        var ok = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = okName, Tags = Labels(), Attributes = new() { ["DisplayName"] = new string('d', 100), ["SignatureVersion"] = "2" },
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = ok }), "NotFound"));
        Ensure(ok == $"arn:aws:sns:{region}:{account}:{okName}", $"unexpected TopicArn {Py.Repr(ok)}");
        var okAttrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = ok })).Attributes;
        Ensure((okAttrs.GetValueOrDefault("DisplayName"), okAttrs.GetValueOrDefault("SignatureVersion")) == (new string('d', 100), "2"),
            $"control topic read back {Py.Repr(okAttrs.GetValueOrDefault("DisplayName"))} / {Py.Repr(okAttrs.GetValueOrDefault("SignatureVersion"))}");

        var longName = @base + "-dn";
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = $"arn:aws:sns:{region}:{account}:{longName}" }), "NotFound"));
        got = await Refused(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = longName, Tags = Labels(), Attributes = new() { ["DisplayName"] = new string('d', 101), ["SignatureVersion"] = "2" },
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: DisplayName"),
            $"a 101-character DisplayName gave {Py.Repr(got)}");
        await AssertNoTopic(sns, $"arn:aws:sns:{region}:{account}:{longName}", "DisplayName");

        var sigName = @base + "-sv";
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = $"arn:aws:sns:{region}:{account}:{sigName}" }), "NotFound"));
        got = await Refused(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = sigName, Tags = Labels(), Attributes = new() { ["DisplayName"] = new string('d', 100), ["SignatureVersion"] = "3" },
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: SignatureVersion: " +
                "Invalid value '[3]'. Must be 1 or 2."), $"SignatureVersion 3 gave {Py.Repr(got)}");
        await AssertNoTopic(sns, $"arn:aws:sns:{region}:{account}:{sigName}", "SignatureVersion");

        // FIFO ArchivePolicy: 365 days is accepted, 366 is refused.
        var fifoName = @base + "-k.fifo";
        var fifo = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = fifoName, Tags = Labels(),
            Attributes = new() { ["FifoTopic"] = "true", ["ArchivePolicy"] = """{"MessageRetentionPeriod": 365}""" },
        })).TopicArn;
        ctx.OnCleanup(Teardown(async () =>
        {
            // A topic with an ArchivePolicy cannot be deleted; an empty policy turns archiving off first.
            await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = fifo, AttributeName = "ArchivePolicy", AttributeValue = "{}" });
            await sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = fifo });
        }, "NotFound"));
        Ensure(fifo == $"arn:aws:sns:{region}:{account}:{fifoName}", $"unexpected TopicArn {Py.Repr(fifo)}");
        var archive = JsonNode.Parse((await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = fifo })).Attributes["ArchivePolicy"])!;
        Ensure(PyInt(archive["MessageRetentionPeriod"]) == 365, $"ArchivePolicy read back {ReprJson(archive)}");

        var overName = @base + "-x.fifo";
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = $"arn:aws:sns:{region}:{account}:{overName}" }), "NotFound"));
        got = await Refused(() => sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = overName, Tags = Labels(),
            Attributes = new() { ["FifoTopic"] = "true", ["ArchivePolicy"] = """{"MessageRetentionPeriod": 366}""" },
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: ArchivePolicy: " +
                "MessageRetentionPeriod value is invalid"), $"a 366-day ArchivePolicy gave {Py.Repr(got)}");
        await AssertNoTopic(sns, $"arn:aws:sns:{region}:{account}:{overName}", "ArchivePolicy");

        // Subscribe RedrivePolicy: a topic as dead-letter target is refused, a queue is accepted.
        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = @base + "-q", Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(queueUrl), QueueGone));
        var dlqUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = @base + "-dlq", Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(dlqUrl), QueueGone));
        var queueArn = $"arn:aws:sqs:{region}:{account}:{@base}-q";
        var dlqArn = $"arn:aws:sqs:{region}:{account}:{@base}-dlq";
        var readArn = await QueueArn(ctx, dlqUrl);
        Ensure(readArn == dlqArn, $"dead-letter queue ARN {Py.Repr(readArn)}");

        got = await Refused(() => sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RedrivePolicy"] = new JsonObject { ["deadLetterTargetArn"] = topic }.ToJsonString() },
        }));
        Ensure(got == ("InvalidParameter", "Invalid parameter: Attributes Reason: RedrivePolicy: " +
                "deadLetterTargetArn must be a SQS queue"), $"a topic as DLQ target gave {Py.Repr(got)}");
        var subs = await ByTopic(ctx, topic);
        Ensure(subs.Count == 0, $"the refused Subscribe left subscriptions: {Py.Repr(subs.Select(s => Row(s)).ToList())}");

        var sub = (await sns.SubscribeAsync(new SubscribeRequest
        {
            TopicArn = topic, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true,
            Attributes = new() { ["RedrivePolicy"] = new JsonObject { ["deadLetterTargetArn"] = dlqArn }.ToJsonString() },
        })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));
        Ensure(sub.StartsWith(topic + ":", StringComparison.Ordinal) && sub.Length == topic.Length + 37, $"SubscriptionArn {Py.Repr(sub)}");
        var redrive = (await sns.GetSubscriptionAttributesAsync(new GetSubscriptionAttributesRequest { SubscriptionArn = sub }))
            .Attributes?.GetValueOrDefault("RedrivePolicy");
        Ensure(JsonNode.DeepEquals(JsonNode.Parse(string.IsNullOrEmpty(redrive) ? "{}" : redrive), new JsonObject { ["deadLetterTargetArn"] = dlqArn }),
            $"subscription RedrivePolicy read back {Py.Repr(redrive)}");
    }

    /// <summary>(code, message) of the refusal <paramref name="fn"/> raises; an acceptance fails.</summary>
    private static async Task<(string? Code, string? Message)> Refused<T>(Func<Task<T>> fn)
        where T : class
    {
        var (result, error) = await FidelityContext.Capture(fn);
        if (error is null)
        {
            throw Fail($"expected InvalidParameter, but the call was accepted: {result}");
        }

        return (error.Code, error.Message);
    }

    /// <summary>A topic policy with one Publish grant to the owner per entry; null leaves the Sid out.</summary>
    private static string Policy(string topicArn, string account, params string?[] sids)
    {
        var statements = new JsonArray();
        foreach (var sid in sids)
        {
            var st = new JsonObject
            {
                ["Effect"] = "Allow", ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "SNS:Publish", ["Resource"] = topicArn,
            };
            if (sid is not null)
            {
                st["Sid"] = sid;
            }

            statements.Add(st);
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements }.ToJsonString();
    }

    private static IEnumerable<JsonNode?> Statements(JsonNode? statement) =>
        statement is JsonArray list ? (IEnumerable<JsonNode?>)list : [statement];

    /// <summary>Python's <c>int(x)</c> of a JSON number or numeric string.</summary>
    private static long? PyInt(JsonNode? node) => node switch
    {
        JsonValue v when v.TryGetValue<long>(out var n) => n,
        JsonValue v when v.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };

    private static async Task AssertNoTopic(Amazon.SimpleNotificationService.AmazonSimpleNotificationServiceClient sns, string arn, string what)
    {
        var got = await Refused(() => sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn }));
        Ensure(got == ("NotFound", "Topic does not exist"),
            $"after the refused {what} the topic should not exist; GetTopicAttributes gave {Py.Repr(got)}");
    }
}
