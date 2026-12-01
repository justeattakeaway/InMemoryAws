// Translated from behavioral/s3/check_global_namespace_name_owned_in_one_region_rejected_from_another.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.global-namespace-name-owned-in-one-region-rejected-from-another</summary>
[Category("AwsEvaluationSuite")]
public sealed class GlobalNamespaceNameOwnedInOneRegionRejectedFromAnother
{
    private const string Owned = "Your previous request to create the named bucket succeeded and you already own it.";

    /// <summary>
    /// A global-namespace bucket name is unique across Regions: creating it again through another
    /// Region's endpoint is refused BucketAlreadyOwnedByYou, and that endpoint lists the original Region.
    /// </summary>
    [Test]
    [DisplayName("s3.global-namespace-name-owned-in-one-region-rejected-from-another")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        // A second commercial Region: the claim is about a name crossing Regions.
        var other = ctx.Region != "us-east-2" ? "us-east-2" : "us-west-2";
        var home = ctx.S3;
        var away = ctx.S3Client(other);
        var bucket = FidelityContext.UniqueName("sim2real-gns-");
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(home, bucket));

        await home.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        await S3Fidelity.TagBucket(home, bucket, "global-namespace-name-owned-in-one-region-rejected-from-another");
        await home.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "marker.txt", ContentBody = "home region copy" });

        var (code, status, message) = await S3Fidelity.BotoError(
            () => away.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket, region: other)),
            "the call was expected to be refused");
        Ensure((code, message) == ("BucketAlreadyOwnedByYou", Owned), $"creating an owned name through {other} was answered {Py.Repr(code)}: {Py.Repr(message)}");
        Ensure(status == 409, $"the refusal carried HTTP status {Py.Repr(status)}");

        var seen = await Until(ctx, () => Listed(away, bucket), l => l.Count > 0, $"the bucket listing through {other}");
        Ensure(
            seen.SequenceEqual([(bucket, (string?)ctx.Region)]),
            $"listing through {other} shows {Py.Repr(seen)}; expected the bucket once, in {ctx.Region}");
        var where = await S3Fidelity.BucketLocation(home, bucket);
        // GetBucketLocation reports a us-east-1 bucket as a null constraint.
        var expected = ctx.Region == "us-east-1" ? null : ctx.Region;
        Ensure(where == expected, $"the refused create moved the bucket: location {Py.Repr(where)}");
        var body = await S3Fidelity.GetBytes(home, bucket, "marker.txt");
        Ensure(body.SequenceEqual("home region copy"u8.ToArray()), $"the bucket's object changed to {Py.Repr(body)}");

        await S3Fidelity.EmptyAndDelete(home, bucket);
        await Until(ctx, () => Listed(away, bucket), l => l.Count == 0, $"the deleted name leaving {other}'s list");
        var head = await S3Fidelity.BotoError(() => home.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }), "the call was expected to be refused");
        Ensure((head.Code, head.Status) == ("404", 404), $"HeadBucket of the deleted name gave {Py.Repr(head)}");
    }

    /// <summary><c>_listed(s3, bucket)</c>: (Name, BucketRegion) of the bucket in a prefix listing.</summary>
    private static async Task<List<(string, string?)>> Listed(IAmazonS3 s3, string bucket)
    {
        var listed = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = bucket, MaxBuckets = 10 });
        return [.. (listed.Buckets ?? []).Where(b => b.BucketName == bucket).Select(b => (b.BucketName, b.BucketRegion))];
    }

    /// <summary><c>_until(ctx, read, what)</c>: polls every 2 seconds until <paramref name="done"/> holds, for up to 120 seconds.</summary>
    private static async Task<T> Until<T>(FidelityContext ctx, Func<Task<T>> read, Func<T, bool> done, string what)
    {
        var clock = FidelityTime.StartNew();
        var deadline = Math.Max(20.0, Math.Min(120.0, ctx.TimeLeftSeconds - 30.0));
        while (true)
        {
            var got = await read();
            if (done(got))
            {
                return got;
            }

            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what} did not hold before the deadline");
            }

            await ctx.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
