// Translated from behavioral/s3/check_bucket_tagging_reserved_aws_prefix_rejected_and_tag_set_kept.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.bucket-tagging-reserved-aws-prefix-rejected-and-tag-set-kept</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketTaggingReservedAwsPrefixRejectedAndTagSetKept
{
    private const string Check = "bucket-tagging-reserved-aws-prefix-rejected-and-tag-set-kept";

    /// <summary>
    /// A lowercase aws: key reads as an attempt on a system tag; any other casing of the prefix is
    /// refused as a user tag, with its own wording.
    /// </summary>
    private static readonly (string Key, string Message)[] Refused =
    [
        ("aws:owner", "System tags cannot be added/updated by requester"),
        ("AWS:owner", "Invalid Tag. Tags cannot start with \"aws:\"(case insensitive) unless they are System Tags that start with \"aws:\"(case sensitive)"),
    ];

    /// <summary>
    /// PutBucketTagging refuses a set holding an aws:-prefixed key, in either letter case, with
    /// InvalidTag, and leaves the bucket's stored tag set exactly as it was; an awsOwner key is legal.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/CostAllocTagging.html
    /// </summary>
    [Test]
    [DisplayName("s3.bucket-tagging-reserved-aws-prefix-rejected-and-tag-set-kept")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-btag-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket)); // us-east-1 is the one Region that takes no LocationConstraint.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var original = new Dictionary<string, object?> { ["sim2real"] = Check, ["team"] = "storage" };
        await Put(s3, bucket, original);
        var stored = await AwaitTagSet(ctx, s3, bucket, original);
        Ensure(Py.Equal(stored, original), $"the control tag set should read back {Py.Repr(original)}, got {Py.Repr(stored)}");

        foreach (var (reserved, message) in Refused)
        {
            var attempt = new Dictionary<string, object?> { ["sim2real"] = Check, [reserved] = "storage" };
            var got = await S3Fidelity.ErrorPair(() => Put(s3, bucket, attempt), "the call was expected to be refused but succeeded");
            Ensure(got == ("InvalidTag", message),
                $"a tag set with key {Py.Repr(reserved)} should be refused with ('InvalidTag', {Py.Repr(message)}); got {S3Fidelity.Repr(got)}");
            var after = await S3Fidelity.BucketTags(s3, bucket);
            Ensure(Py.Equal(after, original),
                $"the refused set with {Py.Repr(reserved)} must not replace the stored tags; expected {Py.Repr(original)}, read {Py.Repr(after)}");
        }

        var neighbour = new Dictionary<string, object?> { ["sim2real"] = Check, ["awsOwner"] = "storage" };
        await Put(s3, bucket, neighbour);
        var replaced = await AwaitTagSet(ctx, s3, bucket, neighbour);
        Ensure(Py.Equal(replaced, neighbour),
            $"the same set with the colon dropped from the key is legal and should replace the tags; expected {Py.Repr(neighbour)}, read {Py.Repr(replaced)}");
    }

    private static Task<PutBucketTaggingResponse> Put(IAmazonS3 s3, string bucket, Dictionary<string, object?> tags) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest { BucketName = bucket, TagSet = [.. tags.Select(t => new Tag { Key = t.Key, Value = (string?)t.Value })] });

    /// <summary><c>_await_tag_set</c>: polls GetBucketTagging (an error as <c>{"&lt;error&gt;": code}</c>) until it reads exactly <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> AwaitTagSet(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        var clock = FidelityTime.StartNew();
        var wait = TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            var (tags, error) = await FidelityContext.Capture(() => S3Fidelity.BucketTags(s3, bucket));
            var seen = error is null ? tags! : new Dictionary<string, object?> { ["<error>"] = error.Code };
            if (Py.Equal(seen, want) || clock.Elapsed > wait)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
