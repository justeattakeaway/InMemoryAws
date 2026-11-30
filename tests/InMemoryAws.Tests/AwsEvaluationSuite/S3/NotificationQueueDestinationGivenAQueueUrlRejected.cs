// Translated from behavioral/s3/check_notification_queue_destination_given_a_queue_url_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.notification-queue-destination-given-a-queue-url-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class NotificationQueueDestinationGivenAQueueUrlRejected
{
    private const string Check = "notification-queue-destination-given-a-queue-url-rejected";
    private static readonly string[] Events = ["s3:ObjectCreated:Put"];
    private static readonly (string? Code, string? Message) Unparsed = ("InvalidArgument", "The ARN could not be parsed");

    /// <summary>
    /// A queue notification whose destination is the queue's URL rather than its ARN is refused
    /// and the bucket keeps its configuration; the same configuration naming the queue ARN installs.
    /// </summary>
    [Test]
    [DisplayName("s3.notification-queue-destination-given-a-queue-url-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-ntfurl-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        var (queueUrl, queueArn) = await S3Fidelity.GrantedEventQueue(
            ctx, "sim2real-ntfurl-q-", $"arn:aws:s3:::{bucket}", "ArnLike", new Dictionary<string, string> { ["sim2real"] = Check });

        var budget = Math.Max(20.0, ctx.TimeLeftSeconds - 60.0);
        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, Config(queueArn, "by-arn"), budget);
        var arns = await QueueArns(s3, bucket);
        Ensure(arns.SequenceEqual([queueArn]), $"control: the queue ARN destination should be installed; read back {arns.Count} queue(s)");

        var got = await S3Fidelity.ErrorPair(() => S3Fidelity.PutQueueRules(s3, bucket, Config(queueUrl, "by-url")), "the notification configuration was accepted");
        Ensure(got == Unparsed, $"a queue URL as the destination should be refused as {S3Fidelity.Repr(Unparsed)}; got {S3Fidelity.Repr(got)}");

        var ids = (await S3Fidelity.StoredQueueRules(s3, bucket)).Select(q => q.Id).ToList();
        Ensure(ids.SequenceEqual(["by-arn"]), $"the refused configuration replaced the installed one; rule ids now {Py.Repr(ids)}");

        await S3Fidelity.PutQueueRulesOnceValidated(s3, bucket, Config(queueArn, "by-arn-again"), budget);
        var again = (await S3Fidelity.StoredQueueRules(s3, bucket)).Select(q => q.Id).ToList();
        Ensure(again.SequenceEqual(["by-arn-again"]), $"the same configuration naming the ARN should install; ids {Py.Repr(again)}");
    }

    private static QueueConfiguration[] Config(string destination, string ruleId) => [S3Fidelity.QueueRule(ruleId, destination, Events)];

    private static async Task<List<string>> QueueArns(IAmazonS3 s3, string bucket) =>
        [.. (await S3Fidelity.StoredQueueRules(s3, bucket)).Select(q => q.Queue)];
}
