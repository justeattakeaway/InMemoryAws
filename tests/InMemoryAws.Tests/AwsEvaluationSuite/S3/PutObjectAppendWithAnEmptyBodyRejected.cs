// Translated from behavioral/s3/check_put_object_append_with_an_empty_body_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using Amazon.S3;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.put-object-append-with-an-empty-body-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class PutObjectAppendWithAnEmptyBodyRejected
{
    /// <summary>One documented S3 Express One Zone Availability Zone ID per Region.</summary>
    private static readonly Dictionary<string, string> ExpressZone = new()
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["ap-northeast-1"] = "apne1-az4",
        ["eu-west-1"] = "euw1-az1",
    };

    private static readonly (string? Code, string? Message) EmptyAppend = ("InvalidArgument", "Request body cannot be empty when 'write offset' is specified");

    /// <summary><c>_status</c>: HeadObject's ContentLength for the key, or the HTTP status of the refusal.</summary>
    private static async Task<long> Status(IAmazonS3 s3, string bucket, string key)
    {
        var (head, error) = await FidelityContext.Capture(() => s3.GetObjectMetadataAsync(bucket, key));
        return error is null ? head!.ContentLength : (int)error.StatusCode;
    }

    /// <summary>
    /// An append to a directory-bucket object with an empty body is refused and changes nothing,
    /// while a non-empty append at that offset grows it; an empty offset-0 write to a new key creates it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/API/API_PutObject.html
    /// </summary>
    [Test]
    [DisplayName("s3.put-object-append-with-an-empty-body-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-apnd", ExpressZone);

        const string key = "log/segment.txt";
        const string fresh = "log/never-written.txt";
        var head = "first line\n"u8.ToArray();
        await S3BucketCompare.Put(s3, bucket, key, head);

        var tail = "second line\n"u8.ToArray();
        await S3Fidelity.Append(s3, bucket, key, tail, head.Length);
        var grown = await S3Fidelity.GetBytes(s3, bucket, key);
        byte[] joined = [.. head, .. tail];
        Ensure(grown.SequenceEqual(joined), $"the append left the object as {Py.Repr(grown)}, expected {Py.Repr(joined)}");

        var got = await S3Fidelity.ClientError(() => S3Fidelity.Append(s3, bucket, key, [], grown.Length), "expected a refusal, but the call succeeded");
        Ensure(got == EmptyAppend, $"an empty append gave {S3Fidelity.Repr(got)}, expected {S3Fidelity.Repr(EmptyAppend)}");
        var after = await S3Fidelity.GetBytes(s3, bucket, key);
        Ensure(after.SequenceEqual(grown), $"the refused append changed the object to {Py.Repr(after)}, expected {Py.Repr(grown)}");

        // With no object under the key, an empty offset-0 write is a create, not an append.
        var status = await Status(s3, bucket, fresh);
        Ensure(status == 404, $"the unwritten key answered HeadObject with {status}, not 404");
        await S3Fidelity.Append(s3, bucket, fresh, [], 0);
        var size = await Status(s3, bucket, fresh);
        Ensure(size == 0, $"the empty offset-0 create left HeadObject answering {size}, not size 0");

        var last = "third line\n"u8.ToArray();
        await S3Fidelity.Append(s3, bucket, key, last, grown.Length);
        var final = await S3Fidelity.GetBytes(s3, bucket, key);
        joined = [.. grown, .. last];
        Ensure(final.SequenceEqual(joined), $"an append after the refusal left {Py.Repr(final)}, expected {Py.Repr(joined)}");
    }
}
