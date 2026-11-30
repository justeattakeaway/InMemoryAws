// Translated from behavioral/s3/check_s3_object_lock_default_retention_with_days_and_years_rejected_and_the_event_hold_default_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-object-lock-default-retention-with-days-and-years-rejected-and-the-event-hold-default-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3ObjectLockDefaultRetentionWithDaysAndYearsRejectedAndTheEventHoldDefaultKept
{
    private const string Check = "s3-object-lock-default-retention-with-days-and-years-rejected-and-the-event-hold-default-kept";

    /// <summary>
    /// A default retention naming both Days and Years is refused and leaves the bucket's event-hold
    /// default as GetObjectLockConfiguration last returned it; the same rule with Days alone is applied.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-object-lock-default-retention-with-days-and-years-rejected-and-the-event-hold-default-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        // No object is ever written, so the bucket deletes with nothing under retention.
        var bucket = await S3Fidelity.CreateObjectLockBucket(ctx, "sim2real-olock-");
        await S3Fidelity.TagBucket(s3, bucket, Check);

        await PutDefault(s3, bucket, new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Years = 1 });
        var fixedRetention = await DefaultRetentionOf(s3, bucket);
        Ensure(fixedRetention.Mode?.Value == "GOVERNANCE", $"Mode read back as {Repr(fixedRetention)}");
        Ensure(fixedRetention.Years == 1, $"Years read back as {Repr(fixedRetention)}");
        Ensure(fixedRetention.Days is null && fixedRetention.DefaultEventHold is null, $"unset periods read back: {Repr(fixedRetention)}");

        await PutDefault(s3, bucket, new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, DefaultEventHold = new EventHoldDuration { Days = 3 } });
        var held = await DefaultRetentionOf(s3, bucket);
        Ensure(held.Mode?.Value == "GOVERNANCE", $"Mode read back as {Repr(held)}");
        Ensure(held.DefaultEventHold is { Days: 3, Years: null }, $"DefaultEventHold read back as {Repr(held)}");
        Ensure(held.Years is null && held.Days is null, $"the fixed period outlived its replacement: {Repr(held)}");

        var got = await S3Fidelity.ErrorPair(
            () => PutDefault(s3, bucket, new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 1, Years = 1 }),
            "expected the request to be refused, but it succeeded");
        Ensure(
            got == ("MalformedXML", "The XML you provided was not well-formed or did not validate against our published schema"),
            $"a default retention with both Days and Years answered {S3Fidelity.Repr(got)}");
        var after = await DefaultRetentionOf(s3, bucket);
        Ensure(Repr(after) == Repr(held), $"the refused put changed the default retention from {Repr(held)} to {Repr(after)}");

        await PutDefault(s3, bucket, new DefaultRetention { Mode = ObjectLockRetentionMode.Governance, Days = 1 });
        var days = await DefaultRetentionOf(s3, bucket);
        Ensure(Repr(days) == "{'Mode': 'GOVERNANCE', 'Days': 1}", $"the Days-only default read back as {Repr(days)}");
    }

    /// <summary><c>_default_retention(s3, bucket)</c>.</summary>
    private static async Task<DefaultRetention> DefaultRetentionOf(IAmazonS3 s3, string bucket)
    {
        var cfg = (await s3.GetObjectLockConfigurationAsync(new GetObjectLockConfigurationRequest { BucketName = bucket })).ObjectLockConfiguration;
        Ensure(cfg.ObjectLockEnabled?.Value == "Enabled", $"ObjectLockEnabled read back as {Py.Repr(cfg.ObjectLockEnabled?.Value)}");
        return cfg.Rule.DefaultRetention;
    }

    /// <summary><c>_put_default(s3, bucket, retention)</c>.</summary>
    private static Task PutDefault(IAmazonS3 s3, string bucket, DefaultRetention retention) =>
        s3.PutObjectLockConfigurationAsync(new PutObjectLockConfigurationRequest
        {
            BucketName = bucket,
            ObjectLockConfiguration = new ObjectLockConfiguration
            {
                ObjectLockEnabled = ObjectLockEnabled.Enabled,
                Rule = new ObjectLockRule { DefaultRetention = retention },
            },
        });

    /// <summary>A default retention as boto3's dict: only the members S3 returned.</summary>
    private static string Repr(DefaultRetention? retention)
    {
        if (retention is null)
        {
            return "None";
        }

        var parts = new List<string>();
        if (retention.Mode is not null)
        {
            parts.Add($"'Mode': {Py.Repr(retention.Mode.Value)}");
        }

        if (retention.Days is { } d)
        {
            parts.Add($"'Days': {d}");
        }

        if (retention.Years is { } y)
        {
            parts.Add($"'Years': {y}");
        }

        if (retention.DefaultEventHold is { } hold)
        {
            var holdParts = new List<string>();
            if (hold.Days is { } hd)
            {
                holdParts.Add($"'Days': {hd}");
            }

            if (hold.Years is { } hy)
            {
                holdParts.Add($"'Years': {hy}");
            }

            parts.Add($"'DefaultEventHold': {{{string.Join(", ", holdParts)}}}");
        }

        return "{" + string.Join(", ", parts) + "}";
    }
}
