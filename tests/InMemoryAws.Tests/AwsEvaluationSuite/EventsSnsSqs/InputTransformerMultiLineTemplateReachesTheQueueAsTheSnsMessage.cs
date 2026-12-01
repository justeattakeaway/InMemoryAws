// Translated from behavioral/events__sns__sqs/check_input_transformer_multi_line_template_reaches_the_queue_as_the_sns_message.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.EventBridge.Model;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsFidelity;
using static InMemoryAws.Tests.AwsEvaluationSuite.EventsPatternMatrix;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.EventsSnsSqs;

/// <summary>events__sns__sqs.input-transformer-multi-line-template-reaches-the-queue-as-the-sns-message</summary>
[Category("AwsEvaluationSuite")]
public sealed class InputTransformerMultiLineTemplateReachesTheQueueAsTheSnsMessage
{
    private const string Check = "input-transformer-multi-line-template-reaches-the-queue-as-the-sns-message";

    // Each quoted line is one line of text output; the rule-name variable is reserved.
    private const string Template = "\"Order <order> is <status>\"\n\"Matched by <aws.events.rule-name>\"";

    /// <summary>
    /// A rule's multi-line string input template reaches an SNS topic target as the notification
    /// Message, each quoted line filled from the event and the reserved rule-name variable.
    /// </summary>
    [Test]
    [DisplayName("events__sns__sqs.input-transformer-multi-line-template-reaches-the-queue-as-the-sns-message")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var events = ctx.Events;
        var sns = ctx.Sns;
        var sqs = ctx.Sqs;
        var tag = Tags(Check);

        var bus = FidelityContext.UniqueName("sim2real-xsvc-xform-");
        var busArn = (await events.CreateEventBusAsync(new CreateEventBusRequest { Name = bus, Tags = tag })).EventBusArn;
        ctx.OnCleanup(Teardown(() => events.DeleteEventBusAsync(new DeleteEventBusRequest { Name = bus }), NotFound));

        var topic = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-xsvc-xform-"),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        ctx.OnCleanup(Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = topic }), "NotFound"));
        var queueUrl = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = FidelityContext.UniqueName("sim2real-xsvc-xform-"), Tags = new() { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(Teardown(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = queueUrl }), QueueGone));
        var queueArn = (await sqs.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = queueUrl, AttributeNames = ["QueueArn"] })).Attributes["QueueArn"];
        await sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = queueUrl,
            Attributes = new()
            {
                ["Policy"] = Dumps(new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Principal"] = new JsonObject { ["Service"] = "sns.amazonaws.com" },
                        ["Action"] = "sqs:SendMessage",
                        ["Resource"] = queueArn,
                        ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = topic } },
                    }),
                }),
            },
        });
        var sub = (await sns.SubscribeAsync(new SubscribeRequest { TopicArn = topic, Protocol = "sqs", Endpoint = queueArn, ReturnSubscriptionArn = true })).SubscriptionArn;
        ctx.OnCleanup(Teardown(() => sns.UnsubscribeAsync(new UnsubscribeRequest { SubscriptionArn = sub }), "NotFound"));

        var rule = FidelityContext.UniqueName("sim2real-xsvc-xform-");
        var source = FidelityContext.UniqueName("sim2real.orders.");
        var ruleArn = (await events.PutRuleAsync(new PutRuleRequest
        {
            Name = rule,
            EventBusName = bus,
            Tags = tag,
            EventPattern = Dumps(new JsonObject { ["source"] = new JsonArray(source), ["detail-type"] = new JsonArray("OrderChanged") }),
        })).RuleArn;
        ctx.OnCleanup(Teardown(() => events.DeleteRuleAsync(new DeleteRuleRequest { Name = rule, EventBusName = bus }), NotFound));
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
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
                    ["Condition"] = new JsonObject { ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = ruleArn } },
                }),
            }),
        });
        var put = await events.PutTargetsAsync(new PutTargetsRequest
        {
            Rule = rule,
            EventBusName = bus,
            Targets =
            [
                new Target
                {
                    Id = "topic",
                    Arn = topic,
                    InputTransformer = new InputTransformer
                    {
                        InputPathsMap = new() { ["order"] = "$.detail.order", ["status"] = "$.detail.status" },
                        InputTemplate = Template,
                    },
                },
            ],
        });
        Ensure(put.FailedEntryCount == 0, $"PutTargets reported failures: {FailedTargets(put)}");
        ctx.OnCleanup(Teardown(() => events.RemoveTargetsAsync(new RemoveTargetsRequest { Rule = rule, EventBusName = bus, Ids = ["topic"] }), NotFound));

        var order = FidelityContext.UniqueName("ord-");
        var sent = await events.PutEventsAsync(new PutEventsRequest
        {
            Entries =
            [
                new PutEventsRequestEntry
                {
                    EventBusName = busArn,
                    Source = source,
                    DetailType = "OrderChanged",
                    Detail = Dumps(new JsonObject { ["order"] = order, ["status"] = "shipped", ["total"] = 12 }),
                },
            ],
        });
        Ensure(sent.FailedEntryCount == 0, $"PutEvents reported failures: {EntriesRepr(sent)}");

        var envelope = await Notification(ctx, queueUrl);
        var type = (string?)envelope["Type"];
        var topicArn = (string?)envelope["TopicArn"];
        Ensure(
            (type, topicArn) == ("Notification", topic),
            $"the queue should hold a Notification from the rule's topic, got {Repr(type)} from a {(topicArn == topic ? "matching" : "different")} topic");
        var expected = $"\"Order {order} is shipped\"\n\"Matched by {rule}\"";
        var message = (string?)envelope["Message"];
        Ensure(
            message == expected,
            $"the Message should be the filled template, each line still quoted; expected {Repr(expected)}, got {Repr(message)}");
        Ensure(!envelope.ContainsKey("Subject"), $"a rule target publishes without a Subject, got {Repr(envelope["Subject"])}");
    }

    /// <summary>The first SNS envelope received from the queue, inside the check's remaining time.</summary>
    private static async Task<JsonObject> Notification(FidelityContext ctx, string queueUrl)
    {
        var sqs = ctx.Sqs;
        var started = FidelityTime.StartNew();
        var deadline = TimeSpan.FromSeconds(Math.Min(120.0, ctx.TimeLeftSeconds - 30));
        while (true)
        {
            var msgs = (await sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl, MaxNumberOfMessages = 1, WaitTimeSeconds = 2 })).Messages ?? [];
            if (msgs.Count > 0)
            {
                await sqs.DeleteMessageAsync(new DeleteMessageRequest { QueueUrl = queueUrl, ReceiptHandle = msgs[0].ReceiptHandle });
                return Parse(msgs[0].Body);
            }

            if (started.Elapsed > deadline)
            {
                throw Fail("no notification reached the queue from the rule's topic target");
            }
        }
    }
}
