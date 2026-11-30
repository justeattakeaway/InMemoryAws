// Translated from behavioral/s3/check_s3_lifecycle_tag_expiration_date_off_midnight_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.S3LctFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-tag-expiration-date-off-midnight-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleTagExpirationDateOffMidnightRejected
{
    /// <summary>
    /// <c>_MIDNIGHT</c>: an aware datetime, not a string: the Date read back is compared
    /// instant-for-instant.
    /// </summary>
    private static readonly DateTime Midnight = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// An Expiration.Date off midnight UTC is refused InvalidArgument, and the refusal is atomic: a
    /// document pairing it with a second, otherwise-valid tag rule lands neither.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-tag-expiration-date-off-midnight-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await NewBucket(ctx);

        // Positive control first, so the refusal below is judged against a bucket that demonstrably
        // accepts the neighbouring valid document — and so "effect absent" has a state to compare to.
        var before = await PutControl(s3, bucket, Dated("midnight", Midnight));

        // Break exactly one rule, but pair it with a NEW valid one, so a merge-on-partial-success
        // emulator would show "also-midnight" landing where real AWS shows nothing new landing.
        var mixed = new[] { Dated("midnight", Midnight), Dated("also-midnight", Midnight), Dated("five-am", Midnight.AddHours(5)) };
        var (code, message) = await Error(() => PutRules(s3, bucket, mixed), "the call succeeded; real AWS rejects it, so there is no error");
        Ensure(
            (code, message) == ("InvalidArgument", "'Date' must be at midnight GMT"),
            $"expected (InvalidArgument, \"'Date' must be at midnight GMT\"), got {S3Fidelity.Repr((code, message))}");
        await AssertUntouched(
            s3,
            bucket,
            before,
            "the refused mixed put must leave the stored configuration untouched -- neither its broken "
            + "rule nor its otherwise-valid new rule may land; it was {before} and is now {after}");
    }

    /// <summary><c>{"ID": id, "Status": "Enabled", "Filter": {"Tag": _TAG}, "Expiration": {"Date": date}}</c>.</summary>
    private static LifecycleRule Dated(string id, DateTime date) => new()
    {
        Id = id,
        Status = LifecycleRuleStatus.Enabled,
        Filter = TagFilter(ShouldDelete()),
        Expiration = new LifecycleRuleExpiration { Date = date },
    };
}
