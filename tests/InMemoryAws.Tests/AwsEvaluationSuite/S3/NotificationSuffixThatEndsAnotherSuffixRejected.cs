// Translated from behavioral/s3/check_notification_suffix_that_ends_another_suffix_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-suffix-that-ends-another-suffix-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationSuffixThatEndsAnotherSuffixRejected
{
    private const string Check = "notification-suffix-that-ends-another-suffix-rejected";
    private const string OverlapMessage =
        "Configuration is ambiguously defined. Cannot have overlapping suffixes in two rules if the "
        + "prefixes are overlapping for the same event type.";

    /// <summary>
    /// Two queue rules for one event type whose suffixes are jpg and pg are refused as overlapping,
    /// leaving the stored rules intact, while jpg beside png, or pg on another event type, is accepted.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-suffix-that-ends-another-suffix-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-sfx-");

        var tags = new Dictionary<string, string> { ["sim2real"] = Check };
        var (_, arnJpg) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-sfxq-", $"arn:aws:s3:::{bucket}", "ArnEquals", tags);
        var (_, arnOther) = await S3Fidelity.GrantedEventQueue(ctx, "sim2real-sfxq-", $"arn:aws:s3:::{bucket}", "ArnEquals", tags);
        await s3.PutBucketAsync(new PutBucketRequest
        {
            BucketName = bucket,
            UseClientRegion = false,
            PutBucketConfiguration = new PutBucketConfiguration { LocationConstraint = new BucketLocationConstraint(ctx.Region) },
        });
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        await S3Fidelity.TagBucket(s3, bucket, Check);

        const string created = "s3:ObjectCreated:*";
        const string removed = "s3:ObjectRemoved:*";

        // Legal neighbour: jpg and png cannot end one string together, so they do not overlap.
        await S3Fidelity.PutQueueRules(s3, bucket, [Rule(arnJpg, created, "jpg", "jpg-created"), Rule(arnOther, created, "png", "png-created")]);
        var before = await Stored(s3, bucket);
        Ensure(
            Py.Equal(before, new Dictionary<string, object?> { ["jpg-created"] = Shape(created, "jpg"), ["png-created"] = Shape(created, "png") }),
            $"the accepted jpg/png rules read back as {Py.Repr(before)}");

        var (code, message) = await S3Fidelity.ErrorPair(
            () => S3Fidelity.PutQueueRules(s3, bucket, [Rule(arnJpg, created, "jpg", "jpg-created"), Rule(arnOther, created, "pg", "pg-created")]),
            "the call was accepted");
        Ensure(
            (code, message) == ("InvalidArgument", OverlapMessage),
            $"suffixes jpg and pg for one event type must be refused as overlapping; got {S3Fidelity.Repr((code, message))}");
        var after = await Stored(s3, bucket);
        Ensure(Py.Equal(after, before), $"the refused configuration changed the stored rules: {Py.Repr(before)} -> {Py.Repr(after)}");

        // The same suffix pair on different event types does not overlap.
        await S3Fidelity.PutQueueRules(s3, bucket, [Rule(arnJpg, created, "jpg", "jpg-created"), Rule(arnOther, removed, "pg", "pg-removed")]);
        var final = await Stored(s3, bucket);
        Ensure(
            Py.Equal(final, new Dictionary<string, object?> { ["jpg-created"] = Shape(created, "jpg"), ["pg-removed"] = Shape(removed, "pg") }),
            $"jpg on ObjectCreated beside pg on ObjectRemoved read back as {Py.Repr(final)}");
    }

    private static QueueConfiguration Rule(string queueArn, string @event, string suffix, string ruleId) =>
        S3Fidelity.QueueRule(ruleId, queueArn, [@event], ("suffix", suffix));

    private static object?[] Shape(string @event, string suffix) => [new[] { @event }, new[] { suffix }];

    /// <summary><c>_stored(s3, bucket)</c>: rule id to (events, suffixes) as GetBucketNotificationConfiguration reads it back.</summary>
    private static async Task<Dictionary<string, object?>> Stored(IAmazonS3 s3, string bucket)
    {
        var output = new Dictionary<string, object?>();
        foreach (var rule in await S3Fidelity.StoredQueueRules(s3, bucket))
        {
            var suffixes = S3Fidelity.FilterRulesOf(rule).Where(f => f.Name.Equals("suffix", StringComparison.OrdinalIgnoreCase)).Select(f => f.Value).ToArray();
            output[rule.Id] = new object?[] { rule.Events.Select(e => (string)e).Order(StringComparer.Ordinal).ToArray(), suffixes };
        }

        return output;
    }
}
