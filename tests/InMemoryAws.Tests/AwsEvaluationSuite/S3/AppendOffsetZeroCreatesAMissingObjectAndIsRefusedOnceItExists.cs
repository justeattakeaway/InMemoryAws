// Translated from behavioral/s3/check_append_offset_zero_creates_a_missing_object_and_is_refused_once_it_exists.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.append-offset-zero-creates-a-missing-object-and-is-refused-once-it-exists</summary>
[Category("AwsEvaluationSuite")]
public sealed class AppendOffsetZeroCreatesAMissingObjectAndIsRefusedOnceItExists
{
    /// <summary>A directory bucket is created in one named Availability Zone ID that offers S3 Express One Zone.</summary>
    private static readonly Dictionary<string, string> ExpressZone = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az1",
        ["us-west-2"] = "usw2-az1",
        ["eu-west-1"] = "euw1-az1",
        ["ap-northeast-1"] = "apne1-az1",
    };

    /// <summary><c>_refusal(fn)</c>: (code, message) of the error the call raises; a success is itself a failure.</summary>
    private static Task<(string? Code, string? Message)> Refusal(Func<Task> call) =>
        S3Fidelity.ErrorPair(call, "the request was expected to be refused but succeeded");

    /// <summary>
    /// An append at offset 0 creates a key that does not exist, a non-zero offset on a missing key
    /// creates nothing, and offset 0 on the now-existing object is refused without overwriting it.
    /// Reference: https://docs.aws.amazon.com/AmazonS3/latest/userguide/directory-buckets-objects-append.html
    /// </summary>
    [Test]
    [DisplayName("s3.append-offset-zero-creates-a-missing-object-and-is-refused-once-it-exists")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        Ensure(ExpressZone.ContainsKey(ctx.Region), $"no S3 Express One Zone Availability Zone ID is listed for {Py.Repr(ctx.Region)}");
        var s3 = ctx.S3;
        var bucket = await S3Fidelity.ZonalDirectoryBucket(ctx, "sim2real-azc-", ExpressZone);

        const string key = "streams/segment.log";
        var answer = await Refusal(() => S3Fidelity.Append(s3, bucket, key, "orphan"u8.ToArray(), 6));
        Ensure(
            answer == ("NoSuchKey", "The specified key does not exist."),
            $"an append at offset 6 to a missing key answered {S3Fidelity.Repr(answer)}");
        var missing = (await Refusal(() => s3.GetObjectAsync(bucket, key))).Code;
        Ensure(missing == "NoSuchKey", $"after the refused append, reading the key gave {Py.Repr(missing)}");

        var first = "opening-line\n"u8.ToArray();
        await S3Fidelity.Append(s3, bucket, key, first, 0);
        Ensure((await S3Fidelity.GetBytes(s3, bucket, key)).AsSpan().SequenceEqual(first), "an append at offset 0 did not create the object");

        answer = await Refusal(() => S3Fidelity.Append(s3, bucket, key, "replacement"u8.ToArray(), 0));
        Ensure(
            answer == ("InvalidWriteOffset", "The write offset value that you specified does not match the current object size."),
            $"offset 0 on an existing {first.Length}-byte object answered {S3Fidelity.Repr(answer)}");
        Ensure((await S3Fidelity.GetBytes(s3, bucket, key)).AsSpan().SequenceEqual(first), "the refused offset-0 append changed the object");

        var second = "second-line\n"u8.ToArray();
        await S3Fidelity.Append(s3, bucket, key, second, first.Length);
        var whole = await S3Fidelity.GetBytes(s3, bucket, key);
        byte[] both = [.. first, .. second];
        Ensure(whole.AsSpan().SequenceEqual(both), $"after appending at the object's size it reads {Py.Repr(whole)}");
        var listed = (await S3BucketCompare.ListAll(s3, bucket)).Select(o => (o.Key, o.Size, o.StorageClass?.Value)).ToList();
        Ensure(
            listed.SequenceEqual([(key, both.Length, "EXPRESS_ONEZONE")]),
            $"the bucket lists {Py.Repr(listed)}, expected only {Py.Repr(key)} at {both.Length} bytes");
    }
}
