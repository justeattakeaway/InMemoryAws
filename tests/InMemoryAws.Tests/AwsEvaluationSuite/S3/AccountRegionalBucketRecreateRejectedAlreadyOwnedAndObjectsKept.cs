// Translated from behavioral/s3/check_account_regional_bucket_recreate_rejected_already_owned_and_objects_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.RegularExpressions;
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.account-regional-bucket-recreate-rejected-already-owned-and-objects-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class AccountRegionalBucketRecreateRejectedAlreadyOwnedAndObjectsKept
{
    /// <summary><c>listing()</c>: (Name, BucketRegion) of every bucket ListBuckets lists under <paramref name="prefix"/>, every page.</summary>
    private static async Task<List<(string Name, string? Region)>> Listing(IAmazonS3 s3, string prefix)
    {
        var found = new List<(string Name, string? Region)>();
        string? token = null;
        do
        {
            var page = await s3.ListBucketsAsync(new ListBucketsRequest { Prefix = prefix, ContinuationToken = token });
            found.AddRange((page.Buckets ?? []).Select(b => (b.BucketName, (string?)b.BucketRegion)));
            token = page.ContinuationToken;
        }
        while (!string.IsNullOrEmpty(token));
        return found;
    }

    /// <summary>
    /// Creating an account-regional namespace bucket the caller already owns is refused with
    /// BucketAlreadyOwnedByYou, and the bucket keeps serving the object written before the retry.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/gpbucketnamespaces.html
    /// </summary>
    [Test]
    [DisplayName("s3.account-regional-bucket-recreate-rejected-already-owned-and-objects-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var suffix = $"-{ctx.Account}-{ctx.Region}-an";
        var bucket = FidelityContext.UniqueName("sim2real-nsown-") + suffix;

        var made = await s3.PutBucketAsync(S3AccountRegionalBuckets.CreateRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));
        var arn = made.BucketArn;
        Ensure(
            S3VersionedBatchDeletes.FullMatch($"arn:[^:]+:s3:::{Regex.Escape(bucket)}", arn),
            $"the first create returned BucketArn {Py.Repr(arn)}, expected the ARN of {Py.Repr(bucket)}");

        var payload = "written before the second create"u8.ToArray();
        await S3BucketCompare.Put(s3, bucket, "kept.txt", payload);

        var got = await S3AccountRegionalBuckets.Refused(s3, S3AccountRegionalBuckets.CreateRequest(ctx, bucket));
        var (code, message) = got;
        Ensure(code == "BucketAlreadyOwnedByYou", $"re-creating an owned account-regional bucket answered {S3Fidelity.Repr(got)}");
        Ensure(
            message == "Your previous request to create the named bucket succeeded and you already own it.",
            $"re-creating an owned account-regional bucket answered the message {Py.Repr(message)}");

        var body = await S3Fidelity.GetBytes(s3, bucket, "kept.txt");
        Ensure(body.AsSpan().SequenceEqual(payload), $"after the refused create the object reads {Py.Repr(body)}, expected {Py.Repr(payload)}");

        var listed = await S3AccountRegionalBuckets.Poll(ctx, () => Listing(s3, bucket), v => v.Count > 0, $"ListBuckets showing {bucket}");
        Ensure(
            listed.SequenceEqual([(bucket, ctx.Region)]),
            $"ListBuckets with the bucket's name as prefix returned {Py.Repr(listed)}, expected one entry in {Py.Repr(ctx.Region)}");
    }
}
