// Translated from behavioral/s3/check_directory_bucket_delete_objects_with_a_wrong_size_rejected_for_that_key_only.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 5861b92).
using Amazon.S3.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;

namespace InMemoryAws.Tests.AwsEvaluationSuite.S3;

/// <summary>s3.directory-bucket-delete-objects-with-a-wrong-size-rejected-for-that-key-only</summary>
[Category("AwsEvaluationSuite")]
public sealed class DirectoryBucketDeleteObjectsWithAWrongSizeRejectedForThatKeyOnly
{
    private static readonly Dictionary<string, string> DirectoryAz = new(StringComparer.Ordinal)
    {
        ["us-east-1"] = "use1-az4",
        ["us-east-2"] = "use2-az2",
        ["us-west-2"] = "usw2-az1",
    };

    private const string Precondition = "At least one of the pre-conditions you specified did not hold";

    /// <summary>
    /// In a directory-bucket DeleteObjects, an identifier whose Size differs from its object gets a
    /// 412 Precondition Failed entry for that key alone; matching Size and LastModifiedTime ones delete.
    /// </summary>
    [Test]
    [DisplayName("s3.directory-bucket-delete-objects-with-a-wrong-size-rejected-for-that-key-only")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        if (!DirectoryAz.TryGetValue(ctx.Region, out var zone))
        {
            throw Fail($"this check lists no directory-bucket AZ ID for region {Py.Repr(ctx.Region)}");
        }

        var control = ctx.S3Control;
        var data = ctx.S3;
        var bucket = $"{FidelityContext.UniqueName("sim2real-bkdel-")}--{zone}--x-s3";
        await S3Fidelity.CreateDirectoryBucketRaw(control, bucket, zone);
        ctx.OnCleanup(() => S3Fidelity.EmptyAndDeleteDirectoryBucket(control, bucket));

        var bodies = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["batch/alpha.csv"] = "a,1\n"u8.ToArray(),
            ["batch/bravo.csv"] = "b,22\nb,23\n"u8.ToArray(),
            ["batch/charlie.csv"] = "c,333\n"u8.ToArray(),
        };
        foreach (var (name, body) in bodies)
        {
            await data.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = name, InputStream = new MemoryStream(body) });
        }

        var charlieModified = (await data.GetObjectMetadataAsync(bucket, "batch/charlie.csv")).LastModified!.Value;

        DeleteObjectsResponse result;
        try
        {
            result = await data.DeleteObjectsAsync(new DeleteObjectsRequest
            {
                BucketName = bucket,
                Objects =
                [
                    new KeyVersion { Key = "batch/alpha.csv", Size = bodies["batch/alpha.csv"].Length },
                    new KeyVersion { Key = "batch/bravo.csv", Size = bodies["batch/bravo.csv"].Length - 1 },
                    new KeyVersion { Key = "batch/charlie.csv", LastModifiedTime = charlieModified },
                ],
                Quiet = false,
            });
        }
        catch (Amazon.S3.DeleteObjectsException ex)
        {
            // The .NET SDK raises DeleteObjectsException for a response with Errors; botocore returns it.
            result = ex.Response;
        }

        var deleted = S3Fidelity.DeletedKeys(result);
        Ensure(
            deleted.SequenceEqual(["batch/alpha.csv", "batch/charlie.csv"]),
            $"DeleteObjects reported {Py.Repr(deleted)} deleted, expected the two matching identifiers only");
        var errors = S3Fidelity.DeleteErrors(result);
        Ensure(
            errors.SequenceEqual([("batch/bravo.csv", "412 Precondition Failed", Precondition)]),
            $"DeleteObjects reported errors {Py.Repr(errors.Select(e => new object?[] { e.Key, e.Code, e.Message }).ToList())}, expected one 412 Precondition Failed entry for the " +
            "identifier whose Size was one byte short");

        var remaining = await S3Fidelity.SortedKeys(data, bucket);
        Ensure(remaining.SequenceEqual(["batch/bravo.csv"]), $"after the batch the bucket lists {Py.Repr(remaining)}");
        var bravo = await S3Fidelity.GetBytes(data, bucket, "batch/bravo.csv");
        Ensure(bravo.SequenceEqual(bodies["batch/bravo.csv"]), $"the refused object now reads {Py.Repr(bravo)}");

        var retry = await S3Fidelity.DeleteObjectsAnswer(data, bucket, new KeyVersion { Key = "batch/bravo.csv", Size = bodies["batch/bravo.csv"].Length });
        var retried = (retry.DeletedObjects ?? []).Select(d => d.Key).ToList();
        Ensure(
            retried.SequenceEqual(["batch/bravo.csv"]) && (retry.DeleteErrors ?? []).Count == 0,
            $"the batch with bravo's true Size deleted {Py.Repr(retried)} with errors {Py.Repr(S3Fidelity.DeleteErrors(retry).Select(e => e.Code).ToList())}");
        var final = await S3Fidelity.SortedKeys(data, bucket);
        Ensure(final.Count == 0, $"the bucket still lists {Py.Repr(final)} after every identifier matched");
    }
}
