// Translated from behavioral/s3/check_bucket_default_event_hold_places_new_objects_under_hold.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-default-event-hold-places-new-objects-under-hold</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketDefaultEventHoldPlacesNewObjectsUnderHold
{
    private const string Check = "bucket-default-event-hold-places-new-objects-under-hold";

    /// <summary>
    /// A bucket default retention with a DefaultEventHold puts every new object that names no lock
    /// settings under an event hold of that duration; an upload with its own retention gets no hold.
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-default-event-hold-places-new-objects-under-hold")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-dfhold-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = new ObjectLockRule
                {
                    DefaultRetention = new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 2, DefaultEventHold = new EventHoldDuration { Days = 1 } },
                },
            },
        });
        var rule = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration.Rule;
        var defaults = rule?.DefaultRetention;
        var ruleRepr = defaults is null
            ? "None"
            : $"{{'DefaultRetention': {{'Mode': {Py.Repr(defaults.Mode?.Value)}, 'Days': {Py.Repr(defaults.Days)}, 'DefaultEventHold': {{'Days': {Py.Repr(defaults.DefaultEventHold?.Days)}}}}}}}";
        Ensure(
            defaults is { Days: 2, Years: null, DefaultEventHold: { Days: 1, Years: null } } && defaults.Mode?.Value == "GOVERNANCE",
            $"the stored Object Lock rule is {ruleRepr}");

        var issuedAt = FidelityTime.UtcNow.UtcDateTime;
        var plain = await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "plain.txt", ContentBody = "default settings apply" });
        var answeredAt = FidelityTime.UtcNow.UtcDateTime;
        var head = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "plain.txt", VersionId = plain.VersionId });
        Ensure(head.ObjectLockMode?.Value == "GOVERNANCE", $"mode {Py.Repr(head.ObjectLockMode?.Value)}");
        Ensure(head.ObjectLockEventHold?.Value == "ON", $"an upload naming no lock settings has event hold {Py.Repr(head.ObjectLockEventHold?.Value)}");
        Ensure(head.ObjectLockEventHoldDurationDays == 1, $"event hold duration days {Py.Repr(head.ObjectLockEventHoldDurationDays)}");
        var retention = (await s3.GetObjectRetentionAsync(new GetObjectRetentionRequest { BucketName = bucket, Key = "plain.txt", VersionId = plain.VersionId })).Retention;
        Ensure(retention.EventHold?.Value == "ON", $"GetObjectRetention reports EventHold {Py.Repr(retention.EventHold?.Value)}");
        Ensure(
            retention.EventHoldDuration is { Days: 1, Years: null },
            $"GetObjectRetention reports EventHoldDuration Days {Py.Repr(retention.EventHoldDuration?.Days)}, Years {Py.Repr(retention.EventHoldDuration?.Years)}");

        // The 2-day default retention runs from the upload; a minute of slack covers clock skew.
        var earliest = issuedAt.AddDays(2).AddMinutes(-1);
        var latest = answeredAt.AddDays(2).AddMinutes(1);
        var plainUntil = head.ObjectLockRetainUntilDate?.ToUniversalTime();
        Ensure(
            plainUntil is { } u && earliest <= u && u <= latest,
            $"the default-retention upload's retain-until is {plainUntil:O}, expected between {earliest:O} and {latest:O}");
        Ensure(
            retention.RetainUntilDate?.ToUniversalTime() == plainUntil,
            $"GetObjectRetention retain-until {retention.RetainUntilDate?.ToUniversalTime():O} differs from HeadObject's {plainUntil:O}");

        var nowPlus = FidelityTime.UtcNow.UtcDateTime.AddDays(1).AddHours(1);
        var until = new DateTime(nowPlus.Ticks - (nowPlus.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
        var own = await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "own.txt",
            ContentBody = "explicit settings",
            ObjectLockMode = ObjectLockMode.Governance,
            ObjectLockRetainUntilDate = until,
        });
        var ownHead = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = "own.txt", VersionId = own.VersionId });
        Ensure(
            ownHead.ObjectLockEventHold is null && ownHead.ObjectLockEventHoldDurationDays is null,
            $"an upload with its own retention got hold {Py.Repr(ownHead.ObjectLockEventHold?.Value)}, duration {Py.Repr(ownHead.ObjectLockEventHoldDurationDays)}");
        var gotUntil = ownHead.ObjectLockRetainUntilDate?.ToUniversalTime();
        Ensure(
            gotUntil is { } g && Math.Abs((g - until).TotalSeconds) <= 1,
            $"the explicit retain-until date read back as {gotUntil:O}, sent {until:O}");
    }
}
