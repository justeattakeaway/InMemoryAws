// Translated from behavioral/sns/check_beginning_archive_time_marks_the_moment_archiving_was_enabled.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit f50b34c).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.SnsFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sns;

/// <summary>sns.beginning-archive-time-marks-the-moment-archiving-was-enabled</summary>
[Category("AwsEvaluationSuite")]
public sealed class BeginningArchiveTimeMarksTheMomentArchivingWasEnabled
{
    private const string Check = "beginning-archive-time-marks-the-moment-archiving-was-enabled";

    // Allowance for the difference between this runner's clock and the service's clock.
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(120);

    /// <summary>
    /// A FIFO topic reports BeginningArchiveTime only while archiving: it is the instant the policy
    /// was enabled, survives a retention change, goes with the cleared policy, and moves on re-enabling.
    /// </summary>
    [Test]
    [DisplayName("sns.beginning-archive-time-marks-the-moment-archiving-was-enabled")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var sns = ctx.Sns;
        var name = FidelityContext.UniqueName("sim2real-behav-sns-archstart-") + ".fifo";
        var arn = (await sns.CreateTopicAsync(new CreateTopicRequest
        {
            Name = name, Attributes = new() { ["FifoTopic"] = "true" }, Tags = [new() { Key = "sim2real", Value = Check }],
        })).TopicArn;

        ctx.OnCleanup(async () =>
        {
            // A topic whose archive policy is active refuses DeleteTopic, so the policy goes first.
            await Teardown(() => sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
            {
                TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = "{}",
            }), "NotFound")();
            await Teardown(() => sns.DeleteTopicAsync(new DeleteTopicRequest { TopicArn = arn }), "NotFound")();
        });

        Ensure(await ArchiveView(sns, arn) is (null, null),
            $"a FIFO topic created without an archive policy reports {Py.Repr(await ArchiveView(sns, arn))}");

        var (before, after) = await Enable(sns, arn, "1");
        var first = await AwaitBeginning(sns, arn);
        var started = Instant(first);
        Ensure(before - ClockSlack <= started && started <= after + ClockSlack,
            $"BeginningArchiveTime {Py.Repr(first)} is not the moment archiving was enabled " +
            $"(the enabling call ran between {IsoFormat(before)} and {IsoFormat(after)})");
        Ensure(await ArchiveView(sns, arn) == (Retention("1"), first),
            $"a second read changed the archive view to {Py.Repr(await ArchiveView(sns, arn))}");

        await Enable(sns, arn, "3");
        Ensure(await ArchiveView(sns, arn) == (Retention("3"), first),
            $"changing the retention period gave {Py.Repr(await ArchiveView(sns, arn))}; the archive start " +
            $"must stay {Py.Repr(first)}");

        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest { TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = "{}" });
        Ensure(await ArchiveView(sns, arn) is (null, null),
            $"clearing the archive policy with {{}} left {Py.Repr(await ArchiveView(sns, arn))}");

        await Enable(sns, arn, "1");
        var second = await AwaitBeginning(sns, arn);
        Ensure(Instant(second) > started,
            $"re-enabling a cleared archive must start a new archive after {Py.Repr(first)}, got {Py.Repr(second)}");
    }

    /// <summary><c>json.dumps({"MessageRetentionPeriod": days})</c>.</summary>
    private static string Retention(string days) => $$"""{"MessageRetentionPeriod": "{{days}}"}""";

    /// <summary>The topic's (ArchivePolicy, BeginningArchiveTime) as GetTopicAttributes reports them.</summary>
    private static async Task<(string?, string?)> ArchiveView(AmazonSimpleNotificationServiceClient sns, string arn)
    {
        var attrs = (await sns.GetTopicAttributesAsync(new GetTopicAttributesRequest { TopicArn = arn })).Attributes ?? [];
        return (attrs.GetValueOrDefault("ArchivePolicy"), attrs.GetValueOrDefault("BeginningArchiveTime"));
    }

    /// <summary>Poll until the topic reports a BeginningArchiveTime; raise when it never does.</summary>
    private static async Task<string> AwaitBeginning(AmazonSimpleNotificationServiceClient sns, string arn, double budgetS = 60.0)
    {
        var deadline = FidelityTime.StartNew();
        while (true)
        {
            var (_, beginning) = await ArchiveView(sns, arn);
            if (!string.IsNullOrEmpty(beginning))
            {
                return beginning;
            }

            if (deadline.Elapsed > TimeSpan.FromSeconds(budgetS))
            {
                throw Fail($"no BeginningArchiveTime within {budgetS}s of enabling the archive");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Parse an ISO 8601 UTC timestamp such as 2024-01-01T00:00:00.000Z.</summary>
    private static DateTimeOffset Instant(string stamp)
    {
        var withZone = stamp.Replace("Z", "+00:00", StringComparison.Ordinal);
        Ensure(Regex.IsMatch(withZone, @"[+-]\d{2}:\d{2}$"), $"BeginningArchiveTime {Py.Repr(stamp)} carries no time zone");
        return DateTimeOffset.Parse(withZone, CultureInfo.InvariantCulture);
    }

    /// <summary>Set the archive retention to <paramref name="days"/> and return the clock just before and after the call.</summary>
    private static async Task<(DateTimeOffset, DateTimeOffset)> Enable(AmazonSimpleNotificationServiceClient sns, string arn, string days)
    {
        var before = FidelityTime.UtcNow;
        await sns.SetTopicAttributesAsync(new SetTopicAttributesRequest
        {
            TopicArn = arn, AttributeName = "ArchivePolicy", AttributeValue = Retention(days),
        });
        return (before, FidelityTime.UtcNow);
    }

    /// <summary>Python's <c>datetime.isoformat()</c> of a UTC instant.</summary>
    private static string IsoFormat(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'", CultureInfo.InvariantCulture);
}
