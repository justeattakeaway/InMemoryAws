// Translated from behavioral/s3/check_create_bucket_name_with_a_leading_or_trailing_period_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3;
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.create-bucket-name-with-a-leading-or-trailing-period-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreateBucketNameWithALeadingOrTrailingPeriodRejected
{
    private static readonly (string? Code, string? Message) NotValid = ("InvalidBucketName", "The specified bucket is not valid.");

    /// <summary>
    /// A general purpose bucket name must begin and end with a letter or number: a name opening or
    /// closing with a period is refused and never created, while a period inside the name is legal.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/bucketnamingrules.html
    /// </summary>
    [Test]
    [DisplayName("s3.create-bucket-name-with-a-leading-or-trailing-period-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var stem = FidelityContext.UniqueName("dotname-");
        var inner = $"{stem}.inner7";
        // Legal neighbour: the same characters, the period inside the name and a digit at its end.
        ctx.OnCleanup(() => S3Fidelity.DropBucketIfCreated(s3, inner));
        await s3.PutBucketAsync(S3Fidelity.CreateBucketRequest(ctx, inner));
        await s3.HeadBucketAsync(new HeadBucketRequest { BucketName = inner });

        var trailing = $"{stem}.inner.";
        ctx.OnCleanup(() => S3Fidelity.DropBucketIfCreated(s3, trailing));
        var got = await Refusal(ctx, trailing);
        Ensure(got == NotValid, $"a name ending in a period was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NotValid)}");

        var leading = $".{stem}.inner7";
        ctx.OnCleanup(() => S3Fidelity.DropBucketIfCreated(s3, leading));
        got = await Refusal(ctx, leading);
        Ensure(got == NotValid, $"a name starting with a period was answered {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(NotValid)}");

        var underStem = (await S3CoreFidelity.ListBucketNames(s3, stem)).Order(StringComparer.Ordinal).ToList();
        Ensure(underStem.SequenceEqual([inner]), $"buckets listed under the check's stem were {Py.Repr(underStem)}, expected only the legal neighbour");
        var underDot = await S3CoreFidelity.ListBucketNames(s3, $".{stem}");
        Ensure(underDot.Count == 0, $"a bucket starting with a period was listed: {Py.Repr(underDot)}");

        // The legal neighbour is usable for objects, so the refusals were about the name alone.
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = inner, Key = "probe.txt", InputStream = new MemoryStream("period-inside"u8.ToArray()) });
        var body = await S3Fidelity.GetBytes(s3, inner, "probe.txt");
        Ensure(body.AsSpan().SequenceEqual("period-inside"u8), $"the legal neighbour returned {Py.Repr(body)} for the object it stored");
    }

    /// <summary>
    /// <c>_refusal(lambda: s3.create_bucket(...))</c>. The .NET SDK won't address a bucket whose name
    /// starts or ends with a period, where boto3 sends it path style, so the same CreateBucket goes
    /// over raw HTTP (path style, as botocore sends a name that can't be a host label).
    /// </summary>
    private static async Task<(string? Code, string? Message)> Refusal(FidelityContext ctx, string name)
    {
        var location = ctx.Region == "us-east-1"
            ? null
            : $"<CreateBucketConfiguration xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><LocationConstraint>{ctx.Region}</LocationConstraint></CreateBucketConfiguration>";
        var error = await S3Fidelity.RawError(ctx, "PUT", Uri.EscapeDataString(name), "the call was accepted", location);
        return (error.Code, error.Message);
    }
}
