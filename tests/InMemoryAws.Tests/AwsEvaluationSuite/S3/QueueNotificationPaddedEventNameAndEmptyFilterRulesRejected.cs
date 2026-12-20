// Translated from behavioral/s3/check_queue_notification_padded_event_name_and_empty_filter_rules_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Security;
using System.Text.Json.Nodes;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.queue-notification-padded-event-name-and-empty-filter-rules-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class QueueNotificationPaddedEventNameAndEmptyFilterRulesRejected
{
    private const string Check = "queue-notification-padded-event-name-and-empty-filter-rules-rejected";
    private const string ConfigId = "inbound-created";

    /// <summary>
    /// A queue notification whose event name carries a trailing space, or whose key filter holds
    /// no rules, is refused and leaves the stored queue configuration exactly as it was.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/notification-how-to-event-types-and-destinations.html
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/notification-how-to-filtering.html
    /// </summary>
    [Test]
    [DisplayName("s3.queue-notification-padded-event-name-and-empty-filter-rules-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var sqs = ctx.Sqs;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ntfpad-");
        await S3Fidelity.TagBucket(s3, bucket, Check);
        var queue = FidelityContext.UniqueName("sim2real-ntfpad-q-");
        var url = (await sqs.CreateQueueAsync(new CreateQueueRequest { QueueName = queue, Tags = new Dictionary<string, string> { ["sim2real"] = Check } })).QueueUrl;
        ctx.OnCleanup(() => S3Fidelity.NotificationDeleteQueue(sqs, url));
        var queueArn = await S3Fidelity.NotificationQueueArn(sqs, url);
        Ensure(queueArn == $"arn:aws:sqs:{ctx.Region}:{ctx.Account}:{queue}", $"the queue ARN did not have the documented form: {Py.Repr(queueArn)}");
        var policy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["Service"] = "s3.amazonaws.com" },
                ["Action"] = "sqs:SendMessage",
                ["Resource"] = queueArn,
                ["Condition"] = new JsonObject
                {
                    ["ArnEquals"] = new JsonObject { ["aws:SourceArn"] = $"arn:aws:s3:::{bucket}" },
                    ["StringEquals"] = new JsonObject { ["aws:SourceAccount"] = ctx.Account },
                },
            }),
        };
        await sqs.SetQueueAttributesAsync(url, new Dictionary<string, string> { ["Policy"] = policy.ToJsonString() });

        await UntilAccepted(ctx, () => s3.PutBucketNotificationAsync(new PutBucketNotificationRequest
        {
            BucketName = bucket,
            QueueConfigurations = [S3Fidelity.QueueRule(ConfigId, queueArn, ["s3:ObjectCreated:*"], ("prefix", "inbound/"))],
        }));
        ctx.OnCleanup(async () =>
        {
            try
            {
                await s3.PutBucketNotificationAsync(new PutBucketNotificationRequest { BucketName = bucket });
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchBucket")
            {
            }
        });
        var baseline = await Stored(s3, bucket);
        Ensure(baseline.Count == 1, $"expected the one queue configuration stored, got {Py.Repr(baseline)}");
        var kept = (await S3Fidelity.StoredQueueRules(s3, bucket))[0];
        Ensure(kept.Id == ConfigId && kept.Queue == queueArn, $"the stored queue configuration was {Py.Repr(baseline[0])}");
        var events = (kept.Events ?? []).Select(e => e.Value).ToList();
        Ensure(events.SequenceEqual(["s3:ObjectCreated:*"]), $"the stored Events were {Py.Repr(events)}");

        // S3 stores the rule name capitalised, whatever case it was sent in.
        var filter = S3Fidelity.FilterRulesOf(kept);
        Ensure(filter.SequenceEqual([("Prefix", "inbound/")]), $"the stored Filter was {Py.Repr(filter)}");

        var got = await Refused(ctx, bucket, Config(queueArn, "s3:ObjectCreated:* ", "<FilterRule><Name>prefix</Name><Value>inbound/</Value></FilterRule>"));
        Ensure(got == ("InvalidArgument", "The event is not supported for notifications"), $"the event name 's3:ObjectCreated:* ' answered {S3Fidelity.Repr(got)}");
        var after = await Stored(s3, bucket);
        Ensure(after.SequenceEqual(baseline), $"the padded-event refusal changed the stored config to {Py.Repr(after)}");

        got = await Refused(ctx, bucket, Config(queueArn, "s3:ObjectCreated:*", string.Empty));
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"an empty FilterRules list answered {S3Fidelity.Repr(got)}");
        after = await Stored(s3, bucket);
        Ensure(after.SequenceEqual(baseline), $"the empty-rules refusal changed the stored config to {Py.Repr(after)}");
    }

    /// <summary>
    /// <c>_queue_config(queue_arn, [event], {"FilterRules": rules})</c> as botocore writes it: an empty
    /// rule list leaves an empty <c>S3Key</c>, which the .NET SDK would not send.
    /// </summary>
    private static string Config(string queueArn, string eventName, string filterRulesXml) =>
        $"<QueueConfiguration><Id>{ConfigId}</Id><Queue>{SecurityElement.Escape(queueArn)}</Queue><Event>{SecurityElement.Escape(eventName)}</Event>"
        + $"<Filter><S3Key>{filterRulesXml}</S3Key></Filter></QueueConfiguration>";

    /// <summary><c>_refused(fn)</c>: the (code, message) a raw PutBucketNotificationConfiguration meets.</summary>
    private static async Task<(string? Code, string? Message)> Refused(FidelityContext ctx, string bucket, string configurationXml)
    {
        var error = await S3Fidelity.PutNotificationConfigurationRaw(ctx, bucket, configurationXml)
            ?? throw Fail("the call was accepted where a refusal was expected");
        return (error.Fields.GetValueOrDefault("Code"), error.Fields.GetValueOrDefault("Message"));
    }

    /// <summary><c>_stored(s3, bucket)</c>: each stored queue configuration as (Id, QueueArn, Events, Filter).</summary>
    private static async Task<List<string>> Stored(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.StoredQueueRules(s3, bucket)).Select(r =>
            $"{{'Id': {Py.Repr(r.Id)}, 'QueueArn': {Py.Repr(r.Queue)}, 'Events': {Py.Repr((r.Events ?? []).Select(e => e.Value).ToList())}, 'Filter': {Py.Repr(S3Fidelity.FilterRulesOf(r))}}}")];

    /// <summary><c>_until_accepted(ctx, put)</c>: put() once S3 can deliver its test message under the queue policy just set.</summary>
    private static async Task UntilAccepted(FidelityContext ctx, Func<Task> put)
    {
        var budget = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 120.0));
        var clock = FidelityTime.StartNew();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var error = await FidelityContext.CaptureError(put);
            if (error is null)
            {
                return;
            }

            if (error.Code != "InvalidArgument" || attempt == 9 || clock.Elapsed.TotalSeconds > budget)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(2.0 * (attempt + 1), 10.0)));
        }
    }
}
