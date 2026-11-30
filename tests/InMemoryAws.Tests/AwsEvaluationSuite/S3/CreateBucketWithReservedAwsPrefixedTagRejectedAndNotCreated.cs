// Translated from behavioral/s3/check_create_bucket_with_reserved_aws_prefixed_tag_rejected_and_not_created.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-with-reserved-aws-prefixed-tag-rejected-and-not-created</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketWithReservedAwsPrefixedTagRejectedAndNotCreated
{
    private const string Check = "create-bucket-with-reserved-aws-prefixed-tag-rejected-and-not-created";

    private const string ReservedMessage =
        "User-defined tag keys can't start with \"aws:\". This prefix is reserved for system tags. "
        + "Remove \"aws:\" from your tag keys and try again.";

    private static readonly Dictionary<string, object?> Legal = new() { ["sim2real"] = Check, ["costcenter"] = "1234" };

    /// <summary>
    /// CreateBucket whose Tags hold an aws:-prefixed key is refused with InvalidTag and creates no
    /// bucket, while the same request with that key unprefixed creates the bucket carrying its tags.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_CreateBucket.html
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-with-reserved-aws-prefixed-tag-rejected-and-not-created")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var control = FidelityContext.UniqueName("sim2real-cbtag-ok-");
        List<Tag> legal = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "costcenter", Value = "1234" }];
        await Create(ctx, s3, control, legal);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, control));
        var seen = await TagsUntil(ctx, s3, control, Legal);
        Ensure(Py.Equal(seen, Legal), $"the control bucket should carry the tags it was created with; read {Py.Repr(seen)}");

        var refused = FidelityContext.UniqueName("sim2real-cbtag-no-");
        // Registered first so a wrongly accepted create is still deleted.
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDelete(s3, refused));
        List<Tag> reserved = [new Tag { Key = "sim2real", Value = Check }, new Tag { Key = "aws:costcenter", Value = "1234" }];
        var got = await S3Fidelity.ErrorPair(() => Create(ctx, s3, refused, reserved), "the call was expected to be refused but succeeded");
        Ensure(got == ("InvalidTag", ReservedMessage),
            $"CreateBucket with an aws:-prefixed tag key should be refused with ('InvalidTag', {Py.Repr(ReservedMessage)}); got {S3Fidelity.Repr(got)}");
        var head = await HeadCode(s3, refused);
        Ensure(head == "404", $"the refused create must leave no bucket; HeadBucket answered {Py.Repr(head)}");
        var names = await S3CoreFidelity.ListBucketNames(s3, refused);
        Ensure(!names.Contains(refused), $"ListBuckets lists the refused bucket among {Py.Repr(names)}");

        await Create(ctx, s3, refused, legal);
        var deadline = ctx.Time.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            head = await HeadCode(s3, refused);
            if (head == "200" || ctx.Time.GetUtcNow() > deadline)
            {
                break;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }

        Ensure(head == "200", $"the refused name, created again with only legal tags, should exist; HeadBucket {Py.Repr(head)}");
        var kept = await TagsUntil(ctx, s3, refused, Legal);
        Ensure(Py.Equal(kept, Legal), $"the refused name, created again, should carry its legal tags; read {Py.Repr(kept)}");
    }

    private static Task<PutBucketResponse> Create(FidelityContext ctx, IAmazonS3 s3, string bucket, List<Tag> tagSet)
    {
        var request = S3Fidelity.CreateBucketRequest(ctx, bucket); // us-east-1 is the one Region that takes no LocationConstraint.
        request.PutBucketConfiguration ??= new PutBucketConfiguration();
        request.PutBucketConfiguration.Tags = tagSet;
        return s3.PutBucketAsync(request);
    }

    /// <summary><c>_head_code</c>: "200" when HeadBucket answers, else the status code it is refused with.</summary>
    private static async Task<string> HeadCode(IAmazonS3 s3, string bucket)
    {
        var error = await FidelityContext.CaptureError(() => s3.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }));
        return error is null ? "200" : S3Fidelity.HeadError(error).Code;
    }

    /// <summary>The check's tag polls: GetBucketTagging (an error as <c>{"&lt;error&gt;": code}</c>) until it reads <paramref name="want"/>.</summary>
    private static async Task<Dictionary<string, object?>> TagsUntil(FidelityContext ctx, IAmazonS3 s3, string bucket, Dictionary<string, object?> want)
    {
        var deadline = ctx.Time.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(20.0, Math.Min(90.0, ctx.TimeLeftSeconds - 60.0)));
        while (true)
        {
            var (tags, error) = await FidelityContext.Capture(() => S3Fidelity.BucketTags(s3, bucket));
            var seen = error is null ? tags! : new Dictionary<string, object?> { ["<error>"] = error.Code };
            if (Py.Equal(seen, want) || ctx.Time.GetUtcNow() > deadline)
            {
                return seen;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(1));
        }
    }
}
