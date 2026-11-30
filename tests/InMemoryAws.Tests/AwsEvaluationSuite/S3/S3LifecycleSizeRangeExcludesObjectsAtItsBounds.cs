// Translated from behavioral/s3/check_s3_lifecycle_size_range_excludes_objects_at_its_bounds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using System.Globalization;
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.s3-lifecycle-size-range-excludes-objects-at-its-bounds</summary>
[Category("AwsEvaluationSuite")]
public sealed class S3LifecycleSizeRangeExcludesObjectsAtItsBounds
{
    /// <summary>
    /// Upper bound on the wait for a new lifecycle rule to reach the object view (HeadObject); that
    /// view converges separately from GetBucketLifecycleConfiguration and can take minutes.
    /// </summary>
    private const double StampCapS = 600.0;

    private const int Floor = 100;
    private const int Ceiling = 300;
    private const int Days = 3;
    private const string RuleId = "mid-sized";

    private static readonly Regex ExpiryForm = new("^expiry-date=\"([^\"]+)\", rule-id=\"([^\"]+)\"$", RegexOptions.CultureInvariant);

    /// <summary>
    /// ObjectSizeGreaterThan and ObjectSizeLessThan are exclusive: objects one byte inside the range
    /// get the rule's x-amz-expiration, while objects exactly at either bound get none.
    /// </summary>
    [Test]
    [DisplayName("s3.s3-lifecycle-size-range-excludes-objects-at-its-bounds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.CreateBucket(ctx, "sim2real-lcbd-");
        await S3Fidelity.PutLifecycle(s3, bucket, new LifecycleRule
        {
            Id = RuleId,
            Status = LifecycleRuleStatus.Enabled,
            Filter = new LifecycleFilter { And = new LifecycleRuleAndOperator { Prefix = "sized/", ObjectSizeGreaterThan = Floor, ObjectSizeLessThan = Ceiling } },
            Expiration = new LifecycleRuleExpiration { Days = Days },
        });

        // The rule reaches HeadObject on its own schedule: wait until a mid-range object shows it.
        await Put(s3, bucket, "sized/probe", 'p', 200);
        var (got, head) = await UntilStamped(ctx, s3, bucket, "sized/probe");
        Ensure(got == (Due(head.LastModified), RuleId), $"the 200-byte probe was stamped {Repr(got)}");

        (string Key, int Size)[] sizes =
        [
            ("sized/at-floor", Floor),
            ("sized/at-ceiling", Ceiling),
            ("sized/above-floor", Floor + 1),
            ("sized/below-ceiling", Ceiling - 1),
        ];
        foreach (var (key, size) in sizes)
        {
            await Put(s3, bucket, key, 'b', size);
        }

        var bySize = sizes.ToDictionary(s => s.Key, s => s.Size, StringComparer.Ordinal);
        foreach (var key in new[] { "sized/above-floor", "sized/below-ceiling" })
        {
            (got, head) = await UntilStamped(ctx, s3, bucket, key);
            Ensure(head.ContentLength == bySize[key], $"{Py.Repr(key)} is {head.ContentLength} bytes");
            Ensure(got == (Due(head.LastModified), RuleId), $"{Py.Repr(key)} ({bySize[key]} bytes, inside the range) was stamped {Repr(got)}");
        }

        foreach (var key in new[] { "sized/at-floor", "sized/at-ceiling" })
        {
            for (var i = 0; i < 3; i++)
            {
                (got, head) = await Stamp(s3, bucket, key);
                Ensure(head.ContentLength == bySize[key], $"{Py.Repr(key)} is {head.ContentLength} bytes");
                Ensure(
                    got is null,
                    $"{Py.Repr(key)} ({bySize[key]} bytes, exactly at a bound) was stamped {Repr(got)}; "
                    + "the bounds exclude their own value");
            }
        }
    }

    private static Task<PutObjectResponse> Put(IAmazonS3 s3, string bucket, string key, char fill, int size) =>
        s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, InputStream = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(new string(fill, size))) });

    /// <summary><c>_stamp</c>: (expiry date, rule id) from HeadObject's x-amz-expiration, or null; plus the head.</summary>
    private static async Task<((string Date, string Rule)? Stamp, (DateTime LastModified, long ContentLength) Head)> Stamp(AmazonS3Client s3, string bucket, string key)
    {
        var (lastModified, raw, length) = await S3Fidelity.HeadWithExpiration(s3, bucket, key);
        if (raw is null)
        {
            return (null, (lastModified, length));
        }

        var m = ExpiryForm.Match(raw);
        Ensure(m.Success, $"x-amz-expiration on {Py.Repr(key)} has an unexpected form: {Py.Repr(raw)}");
        return ((m.Groups[1].Value, m.Groups[2].Value), (lastModified, length));
    }

    /// <summary><c>_due</c>: creation day plus the rule's days, rounded up to the next midnight UTC, in HTTP-date form.</summary>
    private static string Due(DateTime lastModified) =>
        S3Fidelity.NextMidnightAfter(lastModified, Days).ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture);

    private static async Task<((string Date, string Rule)? Stamp, (DateTime LastModified, long ContentLength) Head)> UntilStamped(FidelityContext ctx, AmazonS3Client s3, string bucket, string key)
    {
        var budget = Math.Min(StampCapS, Math.Max(10.0, ctx.TimeLeftSeconds - 60.0));
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (got, head) = await Stamp(s3, bucket, key);
            if (got is not null)
            {
                return (got, head);
            }

            if (clock.Elapsed.TotalSeconds > budget)
            {
                throw Fail($"{Py.Repr(key)} carried no x-amz-expiration within {budget.ToString("0", CultureInfo.InvariantCulture)}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static string Repr((string Date, string Rule)? stamp) =>
        stamp is { } s ? $"({Py.Repr(s.Date)}, {Py.Repr(s.Rule)})" : "None";
}
