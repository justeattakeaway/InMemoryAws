// Translated from behavioral/s3/check_put_bucket_tagging_rejected_under_abac_while_get_bucket_tagging_still_lists_tags.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-bucket-tagging-rejected-under-abac-while-get-bucket-tagging-still-lists-tags</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutBucketTaggingRejectedUnderAbacWhileGetBucketTaggingStillListsTags
{
    private const string Check = "put-bucket-tagging-rejected-under-abac-while-get-bucket-tagging-still-lists-tags";

    /// <summary>
    /// With ABAC enabled a bucket refuses PutBucketTagging yet GetBucketTagging keeps listing the
    /// tags set before; disabling ABAC makes the identical PutBucketTagging succeed again.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/buckets-tagging-enable-abac.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-bucket-tagging-rejected-under-abac-while-get-bucket-tagging-still-lists-tags")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = FidelityContext.UniqueName("sim2real-abac-tags-");
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, bucket));
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, bucket));

        var before = Tags(("sim2real", Check), ("team", "ledger"));
        await PutTags(s3, bucket, before);
        await Await(() => TagMap(s3, bucket), before, "tags written before ABAC", ctx);

        await PutAbac(s3, bucket, "Enabled");
        await Await(() => AbacStatus(s3, bucket), "Enabled", "ABAC status after enabling it", ctx);

        var listed = await TagMap(s3, bucket);
        Ensure(Py.Equal(listed, before), $"GetBucketTagging under ABAC listed {Py.Repr(listed)}, expected {Py.Repr(before)}");

        var after = Tags(("sim2real", Check), ("team", "payroll"));
        var got = await S3Fidelity.ErrorPair(() => PutTags(s3, bucket, after), "the call was expected to be refused but succeeded");
        Ensure(
            got == (
                "BadRequest",
                "This S3 general purpose bucket has attribute-based access control (ABAC) enabled. To add "
                + "tags to this bucket, initiate a TagResource request. To delete tags from this bucket, "
                + "initiate an UntagResource request."),
            $"PutBucketTagging on an ABAC-enabled bucket answered {S3Fidelity.Repr(got)}");
        var unchanged = await TagMap(s3, bucket);
        Ensure(Py.Equal(unchanged, before), $"a refused PutBucketTagging still changed the tags to {Py.Repr(unchanged)}; expected {Py.Repr(before)}");

        await PutAbac(s3, bucket, "Disabled");
        await Await(() => AbacStatus(s3, bucket), "Disabled", "ABAC status after disabling it", ctx);
        await PutTags(s3, bucket, after);
        await Await(() => TagMap(s3, bucket), after, "tags written once ABAC is disabled", ctx);
    }

    private static Dictionary<string, object?> Tags(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal);

    private static Task PutTags(IAmazonS3 s3, string bucket, Dictionary<string, object?> mapping) =>
        s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = bucket,
            TagSet = [.. mapping.Select(p => new Tag { Key = p.Key, Value = (string?)p.Value })],
        });

    private static Task PutAbac(IAmazonS3 s3, string bucket, string status) =>
        s3.PutBucketAbacAsync(new PutBucketAbacRequest { BucketName = bucket, AbacStatus = new AbacStatus { Status = status } });

    private static async Task<object?> AbacStatus(IAmazonS3 s3, string bucket) =>
        (await s3.GetBucketAbacAsync(new GetBucketAbacRequest { BucketName = bucket })).AbacStatus.Status?.Value;

    /// <summary><c>_tag_map(s3, bucket)</c>.</summary>
    private static async Task<object?> TagMap(IAmazonS3 s3, string bucket) => await S3Fidelity.BucketTags(s3, bucket);

    /// <summary><c>_await(read, want, what, ctx)</c>: polls <paramref name="read"/> until it equals <paramref name="want"/>.</summary>
    private static async Task<object?> Await(Func<Task<object?>> read, object? want, string what, FidelityContext ctx)
    {
        var deadline = Math.Max(10.0, Math.Min(90.0, ctx.TimeLeftSeconds - 30.0));
        var clock = FidelityTime.StartNew();
        var got = await read();
        while (!Py.Equal(got, want))
        {
            if (clock.Elapsed.TotalSeconds > deadline)
            {
                throw Fail($"{what}: expected {Py.Repr(want)}, last read {Py.Repr(got)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
            got = await read();
        }

        return got;
    }
}
