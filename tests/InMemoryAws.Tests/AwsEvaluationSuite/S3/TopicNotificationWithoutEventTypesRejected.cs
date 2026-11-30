// Translated from behavioral/s3/check_topic_notification_without_event_types_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.topic-notification-without-event-types-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class TopicNotificationWithoutEventTypesRejected
{
    private const string Check = "topic-notification-without-event-types-rejected";

    /// <summary>
    /// A bucket notification to an SNS topic names the topic ARN and at least one event type: such a
    /// configuration is stored, one without event types is refused and changes nothing.
    /// </summary>
    [Test]
    [DisplayName("s3.topic-notification-without-event-types-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sns = ctx.Sns;
        var bucket = FidelityContext.UniqueName("sim2real-ntopic-");
        var topicArn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = FidelityContext.UniqueName("sim2real-ntopic-"),
            Tags = [new Amazon.SimpleNotificationService.Model.Tag { Key = "sim2real", Value = Check }],
        })).TopicArn;
        // Registered before the bucket so the topic outlives the configuration that names it.
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteTopic(sns, topicArn));
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "SNS:Publish",
                ["Resource"] = topicArn,
                ["Condition"] = new JsonObject
                {
                    ["ArnLike"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sns.SetTopicAttributesAsync(topicArn, "Policy", policy.ToJsonString());

        await S3NotificationRuleChecks.CreateNamedBucket(ctx, bucket, Check);

        await Put(s3, bucket, new TopicConfiguration { Id = "on-create", Topic = topicArn, Events = ["s3:ObjectCreated:*"] });
        var stored = await Topics(s3, bucket);
        var shape = stored.Select(t => (object?)new object?[] { t.Id, t.Topic == topicArn, Events(t) }).ToList();
        Ensure(
            Py.Equal(shape, new List<object?> { new object?[] { "on-create", true, new[] { "s3:ObjectCreated:*" } } }),
            $"the topic configuration read back as {Py.Repr(shape)}");

        var got = await S3Fidelity.ErrorPair(
            () => Put(s3, bucket, new TopicConfiguration { Id = "on-remove", Topic = topicArn, Events = [] }),
            "expected the call to be refused, but it succeeded");
        var want = ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema");
        Ensure(got == want, $"a topic configuration with no event types gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(want)}");
        var after = (await Topics(s3, bucket)).Select(t => (object?)new object?[] { t.Id, Events(t) }).ToList();
        Ensure(
            Py.Equal(after, new List<object?> { new object?[] { "on-create", new[] { "s3:ObjectCreated:*" } } }),
            $"the refused configuration changed the stored one: {Py.Repr(after)}");

        await Put(s3, bucket, new TopicConfiguration { Id = "on-remove", Topic = topicArn, Events = ["s3:ObjectRemoved:Delete"] });
        var final = (await Topics(s3, bucket)).Select(t => (object?)new object?[] { t.Id, Events(t) }).ToList();
        Ensure(
            Py.Equal(final, new List<object?> { new object?[] { "on-remove", new[] { "s3:ObjectRemoved:Delete" } } }),
            $"the configuration with one event type did not replace the stored one: {Py.Repr(final)}");
    }

    private static Task Put(IAmazonS3 s3, string bucket, TopicConfiguration topic) =>
        s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket, TopicConfigurations = [topic] });

    private static async Task<List<TopicConfiguration>> Topics(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketNotificationAsync(new GetBucketNotificationRequest { BucketName = bucket })).TopicConfigurations ?? [];

    private static string[] Events(TopicConfiguration topic) => [.. (topic.Events ?? []).Select(e => (string)e)];
}
